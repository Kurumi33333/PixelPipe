"""The one place where user-facing deletes happen: the project's recycle bin (handbook §576).

THE RULE: nothing in `pixelpipe/` deletes a file or a database row of the user's work by itself. Not `shutil.rmtree`, not
`Path.unlink`, not `DELETE FROM`. Everything goes through this module:

* `Trash.discard(...)`  a delete the user can undo: the files and rows are zipped into `<project>/trash/` first, then removed.
                        Use this for anything the user made or chose: characters, sheets, candidates, approved assets,
                        effects, library items.
* `Trash.scrap(...)`    an irreversible delete of something regenerable or disposable: temp files, caches, staging folders,
                        half-written outputs. You must say why. Never use it for the user's work.
* `Trash.restore(id)`, `list()`, `purge(id)`, `empty()` are what the recycle-bin page and API call.

`tests/test_no_raw_delete.py` fails the build when new code deletes behind this module's back, and tells the author to come here.
A new place that creates assets needs no new delete code: its delete calls `discard` with the paths and rows it owns.
"""
from __future__ import annotations

import json
import shutil
import sqlite3
import time
import zipfile
from datetime import datetime, timezone
from pathlib import Path

TRASH_DIR = "trash"
MANIFEST = "trash.json"
DEFAULT_KEEP_DAYS = 30


class TrashError(ValueError):
    """A restore or purge that cannot proceed; the message is shown to the user."""


def _now() -> str:
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S+00:00")


def _slug(text: str) -> str:
    out = "".join(ch if ch.isalnum() or ch in "-_" else "_" for ch in text)[:40]
    return out.strip("_") or "item"


class Trash:
    """The recycle bin of one project. `root` is the project folder; `db` is its `Db` (store.py)."""

    def __init__(self, root: Path, db) -> None:
        self.root = Path(root).resolve()
        self.db = db
        self.dir = self.root / TRASH_DIR

    # --- safety --------------------------------------------------------------------------------------------------
    def inside(self, path: str | Path | None) -> Path | None:
        """The resolved path when it lies strictly inside the project folder and is not a link; anything else is never touched."""
        if not path:
            return None
        p = Path(path)
        if p.is_symlink():
            return None
        real = p.resolve()
        if self.root not in real.parents or self.dir in real.parents or real == self.dir:
            return None   # the bin itself is not a thing to put into the bin
        return real

    # --- deleting ------------------------------------------------------------------------------------------------
    def discard(self, kind: str, label: str, *, paths=(), tables=(), meta: dict | None = None,
                register_created=None, remove_path=None) -> dict:
        """Move work to the recycle bin, then remove it from its place. Returns the item (see `list`).

        kind    short machine word for the filter ("character", "candidate", "sheet", "effect", ...)
        label   what the user sees ("角色 玲薇图", "设计稿 #12")
        paths   files and folders to take; only those inside the project folder are accepted
        tables  [(table, where_sql, args), ...] rows to take; deleted in the order given, so list children before parents
        meta    anything the restore or the page needs to know (shown, never trusted blindly)
        register_created / remove_path
                optional hooks for callers that run inside a FileMutationBatch (roster transactions): the first is called with each
                file the bin creates (so a rollback removes it), the second replaces the plain removal of a taken path

        All or nothing: the zip is complete before the first row or file goes, and a failed delete keeps the zip.
        """
        files: list[Path] = []
        seen: set[Path] = set()
        for p in paths:
            real = self.inside(p)
            if real and real.exists() and real not in seen:
                seen.add(real)
                files.append(real)
        files = [f for f in files if not any(o != f and o in f.parents for o in files)]   # keep the outermost paths only
        rows: dict[str, list[dict]] = {}
        for table, where, args in tables:
            rows.setdefault(table, [])
            rows[table] += [dict(r) for r in self.db.conn().execute(f"SELECT * FROM {table} WHERE {where}", tuple(args)).fetchall()]
        if not files and not any(rows.values()):
            return {}
        stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S")
        item_id = f"{stamp}_{_slug(kind)}_{_slug(label)}"
        n = 1
        while (self.dir / f"{item_id}.zip").exists():
            n += 1
            item_id = f"{stamp}_{_slug(kind)}_{_slug(label)}_{n}"
        manifest = {"id": item_id, "kind": kind, "label": label, "deleted_at": _now(), "meta": meta or {},
                    "files": [f.relative_to(self.root).as_posix() for f in files],
                    "order": [t for t, _, _ in tables], "rows": rows}
        self.dir.mkdir(parents=True, exist_ok=True)
        zpath = self.dir / f"{item_id}.zip"
        if register_created:
            register_created(zpath)
            register_created(self.dir / f"{item_id}.json")
        count, size = 0, 0
        try:
            with zipfile.ZipFile(zpath, "w", zipfile.ZIP_STORED) as z:   # mostly PNGs: compressing buys little
                for f in files:
                    for child in ([f] if f.is_file() else sorted(c for c in f.rglob("*") if c.is_file() and not c.is_symlink())):
                        z.write(child, child.relative_to(self.root).as_posix())
                        count += 1
                        size += child.stat().st_size
                manifest["file_count"], manifest["bytes"] = count, size
                z.writestr(MANIFEST, json.dumps(manifest, ensure_ascii=False, default=str))
            sidecar = {k: v for k, v in manifest.items() if k != "rows"}
            sidecar["row_counts"] = {t: len(r) for t, r in rows.items() if r}
            (self.dir / f"{item_id}.json").write_text(json.dumps(sidecar, ensure_ascii=False), encoding="utf-8")
        except BaseException:
            zpath.unlink(missing_ok=True)
            (self.dir / f"{item_id}.json").unlink(missing_ok=True)
            raise
        if tables:
            with self.db.transaction() as c:
                for table, where, args in tables:
                    c.execute(f"DELETE FROM {table} WHERE {where}", tuple(args))
        for f in sorted(files, key=lambda p: -len(p.parts)):
            if remove_path:
                remove_path(f)
            elif f.is_dir():
                shutil.rmtree(f)
            else:
                f.unlink(missing_ok=True)
        return {**sidecar, "id": item_id}

    def scrap(self, path: str | Path, why: str, *, missing_ok: bool = True) -> bool:
        """Irreversibly delete something disposable (temp file, cache, staging folder, half-written output).

        `why` is required so a reader can see this is not the user's work. If the user could be upset to lose it, use `discard`.
        """
        if not why or not why.strip():
            raise TypeError("scrap() needs a reason: say why this is disposable, or use discard() for the user's work")
        p = Path(path)
        if not (p.exists() or p.is_symlink()):
            if missing_ok:
                return False
            raise FileNotFoundError(p)
        if p.is_symlink() or p.is_file():
            p.unlink(missing_ok=True)
        elif p.is_dir():
            shutil.rmtree(p)
        return True

    # --- the recycle bin -----------------------------------------------------------------------------------------
    def list(self) -> list[dict]:
        """Newest first. Each: id, kind, label, deleted_at, bytes, file_count, row_counts, meta."""
        out = []
        if self.dir.is_dir():
            for j in self.dir.glob("*.json"):
                try:
                    d = json.loads(j.read_text(encoding="utf-8"))
                except (OSError, ValueError):
                    continue
                if (self.dir / f"{d.get('id')}.zip").exists():
                    out.append(d)
        return sorted(out, key=lambda d: d.get("deleted_at", ""), reverse=True)

    def _zip(self, item_id: str) -> Path:
        if not item_id or "/" in item_id or "\\" in item_id or ".." in item_id:
            raise TrashError("bad recycle-bin id")
        z = self.dir / f"{item_id}.zip"
        if not z.is_file():
            raise TrashError(f"not in the recycle bin: {item_id}")
        return z

    def restore(self, item_id: str) -> dict:
        """Put an item back exactly where it came from. Refuses (and changes nothing) when something already sits at a path or
        a row id it would take, so a restore never overwrites newer work."""
        z = self._zip(item_id)
        with zipfile.ZipFile(z) as zf:
            manifest = json.loads(zf.read(MANIFEST).decode("utf-8"))
            names = [n for n in zf.namelist() if n != MANIFEST]
            taken = []
            for n in names:
                target = (self.root / n).resolve()
                if self.root not in target.parents:
                    raise TrashError(f"the item holds a path outside the project: {n}")
                if target.exists():
                    taken.append(n)
            if taken:
                raise TrashError(f"这些位置已经有同名文件，先处理它们再恢复：{', '.join(taken[:5])}" + (" …" if len(taken) > 5 else ""))
            order = list(manifest.get("order") or [])
            for table in order:
                for row in manifest["rows"].get(table, []):
                    if "id" in row and self.db.conn().execute(f"SELECT 1 FROM {table} WHERE id = ?", (row["id"],)).fetchone():
                        raise TrashError(f"数据库里已经有 {table} #{row['id']}，不能恢复（会覆盖较新的内容）")
            for n in names:
                zf.extract(n, self.root)
            try:
                with self.db.transaction() as c:
                    for table in reversed(order):   # parents first
                        for row in manifest["rows"].get(table, []):
                            cols = ", ".join(row)
                            c.execute(f"INSERT INTO {table} ({cols}) VALUES ({', '.join('?' for _ in row)})", tuple(row.values()))
            except sqlite3.Error as e:
                for n in names:   # undo the extraction: the bin still holds everything
                    (self.root / n).unlink(missing_ok=True)
                raise TrashError(f"恢复数据库记录失败：{e}") from e
        self.purge(item_id)
        return {"restored": item_id, "kind": manifest["kind"], "label": manifest["label"], "files": len(names)}

    def purge(self, item_id: str) -> dict:
        """Delete one item for good. This is the only place the user's deleted work really goes."""
        z = self._zip(item_id)
        size = z.stat().st_size
        z.unlink()
        (self.dir / f"{item_id}.json").unlink(missing_ok=True)
        return {"purged": item_id, "bytes": size}

    # --- backups made before the bin existed (and by machinery that still writes them) -----------------------------
    def legacy(self) -> list[dict]:
        """Files under `<project>/backups/`: the older, per-feature backups. Listed so the user can see what is still on disk and
        remove it here; they cannot be restored from the page."""
        base = self.root / "backups"
        out = []
        if base.is_dir():
            for f in base.rglob("*"):
                if f.is_file() and not f.is_symlink():
                    st = f.stat()
                    out.append({"path": f.relative_to(self.root).as_posix(), "group": f.relative_to(base).parts[0],
                                "bytes": st.st_size, "modified": datetime.fromtimestamp(st.st_mtime, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S+00:00")})
        return sorted(out, key=lambda d: d["modified"], reverse=True)

    def purge_legacy(self, rel: str) -> dict:
        """Delete one file listed by `legacy()`; anything else is refused."""
        target = (self.root / rel).resolve()
        base = (self.root / "backups").resolve()
        if base not in target.parents or not target.is_file() or target.is_symlink():
            raise TrashError(f"not a backup file: {rel}")
        size = target.stat().st_size
        target.unlink()
        return {"purged": rel, "bytes": size}

    def purge_all_legacy(self) -> dict:
        """Delete every file `legacy()` lists (one click on the page)."""
        n, size = 0, 0
        for b in self.legacy():
            size += self.purge_legacy(b["path"])["bytes"]
            n += 1
        return {"purged": n, "bytes": size}

    def empty(self, older_than_days: float | None = None) -> dict:
        """Purge everything, or only what is older than N days."""
        cutoff = None if older_than_days is None else time.time() - older_than_days * 86400
        n, size = 0, 0
        for item in self.list():
            z = self.dir / f"{item['id']}.zip"
            if cutoff is not None and z.stat().st_mtime > cutoff:
                continue
            size += self.purge(item["id"])["bytes"]
            n += 1
        return {"purged": n, "bytes": size}
