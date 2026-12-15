"""Per-project SQLite store (one database file per project for hard isolation, §18.6)."""
from __future__ import annotations

import json
import shutil
import sqlite3
import threading
from contextlib import contextmanager
from datetime import datetime, timezone

from .config import Project

SCHEMA = """
CREATE TABLE IF NOT EXISTS characters (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    asset_class TEXT NOT NULL,
    bible TEXT NOT NULL,            -- JSON: style + key look + forbidden
    created_at TEXT NOT NULL,
    family_id TEXT,
    variant_name TEXT NOT NULL DEFAULT '默认',
    reference_character_id TEXT,
    reference_images TEXT NOT NULL DEFAULT '[]'
);
CREATE TABLE IF NOT EXISTS specs (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    character_id TEXT NOT NULL REFERENCES characters(id),
    animation_set TEXT NOT NULL,
    clip TEXT NOT NULL,
    direction TEXT NOT NULL,
    status TEXT NOT NULL DEFAULT 'open',   -- open / approved
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS generations (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    spec_id INTEGER NOT NULL REFERENCES specs(id),
    status TEXT NOT NULL,                  -- queued / running / done / failed / timeout
    run_dir TEXT,
    meta TEXT,                             -- JSON from the generation adapter
    error TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS candidates (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    generation_id INTEGER NOT NULL REFERENCES generations(id),
    spec_id INTEGER NOT NULL REFERENCES specs(id),
    raw_path TEXT NOT NULL,
    conv_dir TEXT,
    report TEXT,                           -- JSON: gates, suggested order, cycle
    status TEXT NOT NULL DEFAULT 'pending',-- pending / rejected / approved / error
    reject_reasons TEXT,                   -- JSON list of tags
    play_order TEXT,                       -- JSON list, 1-based frame numbers
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS sheets (             -- character design sheets (handbook §23): one image per draw
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    character_id TEXT NOT NULL REFERENCES characters(id),
    status TEXT NOT NULL,                  -- queued / running / done / failed / timeout
    pick TEXT NOT NULL DEFAULT 'pending',  -- pending / approved / rejected
    run_dir TEXT,
    raw_path TEXT,
    meta TEXT,
    error TEXT,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS roster (             -- asset roster (handbook §25): one entry per asset in the setting document
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    template TEXT NOT NULL,
    idea TEXT NOT NULL DEFAULT '',
    source TEXT NOT NULL DEFAULT '',       -- the passage of the document this entry came from
    spec TEXT,                             -- JSON: proposed design (proportions, outfit, accessories, palette ...)
    character_id TEXT,                     -- set once the entry is built into a character
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS roster_proposals (   -- agent-planned roster changes, written only after the user approves the diff
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL,                    -- analyze / add / remove
    request TEXT NOT NULL DEFAULT '',
    status TEXT NOT NULL,                  -- pending / applied / rejected / rolled_back
    summary TEXT NOT NULL DEFAULT '',
    changes TEXT,                          -- JSON: add / remove / update / world_before / world_after / base, plus `applied` once written
    backup_path TEXT,
    created_at TEXT NOT NULL,
    decided_at TEXT
);
CREATE TABLE IF NOT EXISTS library_clear_ops (
    id TEXT PRIMARY KEY,
    staging_path TEXT NOT NULL,
    backup_path TEXT NOT NULL,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS roster_apply_ops (
    id TEXT PRIMARY KEY,
    staging_path TEXT NOT NULL,
    created_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS assets (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    candidate_id INTEGER NOT NULL REFERENCES candidates(id),
    spec_id INTEGER NOT NULL REFERENCES specs(id),
    path TEXT NOT NULL,
    approved_at TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS batch_production (
    id TEXT PRIMARY KEY,
    roster_id TEXT,
    state TEXT NOT NULL DEFAULT 'queued',
    sheet_id INTEGER,
    task TEXT,
    attempts INTEGER NOT NULL DEFAULT 0,
    recovery_id INTEGER,
    error TEXT
);
"""

JSON_COLS = {"busy", "bible", "spec", "meta", "report", "reject_reasons", "play_order", "play_ms", "edits", "changes", "reference_images"}

# Versioned migrations, applied in order on open; the version lives in `PRAGMA user_version`. To change the schema, append a step
# (never edit an old one). Steps must be idempotent for databases that predate versioning (user_version 0).
def _add_columns(c: sqlite3.Connection, cols: list[tuple[str, str, str]]) -> None:
    for table, col, decl in cols:
        have = {r["name"] for r in c.execute(f"PRAGMA table_info({table})")}
        if col not in have:
            c.execute(f"ALTER TABLE {table} ADD COLUMN {col} {decl}")


def _m1_columns_since_first_release(c: sqlite3.Connection) -> None:
    _add_columns(c, [
        ("characters", "template", "TEXT"),
        ("characters", "bible_status", "TEXT NOT NULL DEFAULT 'draft'"),   # draft / confirmed
        ("characters", "anchor_candidate_id", "INTEGER"),
        ("characters", "sheet_id", "INTEGER"),   # the approved design sheet (§23)
        ("specs", "from_template", "INTEGER NOT NULL DEFAULT 0"),
        ("candidates", "play_ms", "TEXT"),   # JSON: per-frame ms aligned with play_order, null = clip default
        ("candidates", "edits", "TEXT"),     # JSON: {frame: {flip, dx, dy, erase}} manual touch-ups
        ("roster", "category", "TEXT"),   # library shelf (character / creature / building ...)
        ("roster", "race", "TEXT"),       # race / species / faction
        ("generations", "engine", "TEXT NOT NULL DEFAULT 'codex'"),   # codex / flow / flow_image (which image backend drew it)
    ])


def _m2_character_variants(c: sqlite3.Connection) -> None:
    _add_columns(c, [
        ("characters", "family_id", "TEXT"),
        ("characters", "variant_name", "TEXT NOT NULL DEFAULT '默认'"),
    ])
    c.execute("UPDATE characters SET family_id = id WHERE family_id IS NULL")
    c.execute("CREATE UNIQUE INDEX IF NOT EXISTS character_family_variant_uq ON characters(family_id, variant_name)")


def _m3_variant_reference_images(c: sqlite3.Connection) -> None:
    _add_columns(c, [
        ("characters", "reference_character_id", "TEXT"),
        ("characters", "reference_images", "TEXT NOT NULL DEFAULT '[]'"),
    ])


def _m4_character_archive(c: sqlite3.Connection) -> None:
    _add_columns(c, [
        ("characters", "archived", "INTEGER NOT NULL DEFAULT 0"),   # hidden from the lists, the pack and the sidebar; assets kept (§436)
    ])


def _m5_candidate_busy(c: sqlite3.Connection) -> None:
    _add_columns(c, [
        ("candidates", "busy", "TEXT"),   # JSON {kind, since} while a conversion of this candidate runs in the background; survives a page reload
    ])


MIGRATIONS = [(1, _m1_columns_since_first_release), (2, _m2_character_variants), (3, _m3_variant_reference_images),
              (4, _m4_character_archive), (5, _m5_candidate_busy)]
SCHEMA_VERSION = MIGRATIONS[-1][0]


def now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


class Store:
    """Thin wrapper; one connection per thread (background jobs write too)."""

    def __init__(self, project: Project):
        self.project = project
        self._local = threading.local()
        self._migrate(self.project.db_path.exists() and self.project.db_path.stat().st_size > 0)

    def _migrate(self, existed: bool) -> None:
        c = self.conn()
        c.executescript(SCHEMA)
        have = c.execute("PRAGMA user_version").fetchone()[0]
        if have >= SCHEMA_VERSION:
            return
        if existed:
            # an existing database is about to change shape: keep a copy first
            c.execute("PRAGMA wal_checkpoint(TRUNCATE)")
            bdir = self.project.root / "backups" / "db"
            bdir.mkdir(parents=True, exist_ok=True)
            shutil.copy2(self.project.db_path, bdir / f"{now().replace(':', '')}_v{have}.sqlite")
        for ver, step in MIGRATIONS:
            if ver > have:
                with c:
                    step(c)
                    c.execute(f"PRAGMA user_version = {ver}")

    def conn(self) -> sqlite3.Connection:
        c = getattr(self._local, "c", None)
        if c is None:
            c = sqlite3.connect(self.project.db_path, timeout=30)
            c.row_factory = sqlite3.Row
            c.text_factory = lambda b: b.decode("utf-8", "replace")   # one badly encoded text must not break a whole list
            c.execute("PRAGMA foreign_keys = ON")
            c.execute("PRAGMA journal_mode = WAL")
            self._local.c = c
        return c

    @contextmanager
    def transaction(self):
        """A re-entrant write transaction; nested callers use savepoints and never commit their parent."""
        c = self.conn()
        depth = getattr(self._local, "transaction_depth", 0)
        if depth:
            savepoint = f"store_sp_{depth}"
            c.execute(f"SAVEPOINT {savepoint}")
        else:
            if c.in_transaction:
                raise RuntimeError("the store connection already has an unmanaged transaction")
            c.execute("BEGIN IMMEDIATE")
            savepoint = ""
        self._local.transaction_depth = depth + 1
        try:
            yield c
        except BaseException:
            if depth:
                c.execute(f"ROLLBACK TO {savepoint}")
                c.execute(f"RELEASE {savepoint}")
            else:
                c.rollback()
            raise
        else:
            try:
                if depth:
                    c.execute(f"RELEASE {savepoint}")
                else:
                    c.commit()
            except BaseException:
                if depth:
                    if c.in_transaction:
                        c.execute(f"ROLLBACK TO {savepoint}")
                        c.execute(f"RELEASE {savepoint}")
                elif c.in_transaction:
                    c.rollback()
                raise
        finally:
            self._local.transaction_depth = depth

    @contextmanager
    def _write_scope(self):
        c = self.conn()
        if getattr(self._local, "transaction_depth", 0):
            yield c
        else:
            with c:
                yield c

    # --- helpers --------------------------------------------------------------
    @staticmethod
    def _row(r: sqlite3.Row | None) -> dict | None:
        if r is None:
            return None
        d = dict(r)
        for k in JSON_COLS & d.keys():
            if d[k] is not None:
                d[k] = json.loads(d[k])
        return d

    def one(self, sql: str, *args) -> dict | None:
        return self._row(self.conn().execute(sql, args).fetchone())

    def all(self, sql: str, *args) -> list[dict]:
        return [self._row(r) for r in self.conn().execute(sql, args).fetchall()]

    def insert(self, table: str, **values) -> int:
        values = {k: json.dumps(v, ensure_ascii=False) if k in JSON_COLS and v is not None else v for k, v in values.items()}
        if table != "assets":
            values.setdefault("created_at", now())
        cols = ", ".join(values)
        ph = ", ".join("?" for _ in values)
        with self._write_scope() as c:
            cur = c.execute(f"INSERT INTO {table} ({cols}) VALUES ({ph})", tuple(values.values()))
            return cur.lastrowid

    def update(self, table: str, row_id, **values) -> None:
        values = {k: json.dumps(v, ensure_ascii=False) if k in JSON_COLS and v is not None else v for k, v in values.items()}
        sets = ", ".join(f"{k} = ?" for k in values)
        with self._write_scope() as c:
            c.execute(f"UPDATE {table} SET {sets} WHERE id = ?", (*values.values(), row_id))
