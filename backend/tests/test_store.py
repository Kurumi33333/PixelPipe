import sqlite3

from pixelpipe import config
from pixelpipe.store import SCHEMA_VERSION, Store

OLD_SCHEMA = """
CREATE TABLE characters (id TEXT PRIMARY KEY, name TEXT NOT NULL, asset_class TEXT NOT NULL, bible TEXT NOT NULL, created_at TEXT NOT NULL);
CREATE TABLE roster (id TEXT PRIMARY KEY, name TEXT NOT NULL, template TEXT NOT NULL, idea TEXT NOT NULL DEFAULT '',
                     source TEXT NOT NULL DEFAULT '', spec TEXT, character_id TEXT, created_at TEXT NOT NULL);
"""


def test_old_database_is_migrated_with_a_backup(tmp_projects):
    root = tmp_projects / "t_migrate"
    (root / "local").mkdir(parents=True)
    (root / "project.json").write_text('{"id": "t_migrate"}', encoding="utf-8")
    db = root / "local" / "pixelpipe.db"
    with sqlite3.connect(db) as c:
        c.executescript(OLD_SCHEMA)
        c.execute("INSERT INTO roster (id, name, template, created_at) VALUES ('a', 'A', 't', 'x')")
    assert sqlite3.connect(db).execute("PRAGMA user_version").fetchone()[0] == 0

    store = Store(config.Project("t_migrate", root, {}))

    cols = {r["name"] for r in store.conn().execute("PRAGMA table_info(roster)")}
    assert {"category", "race"} <= cols
    assert store.conn().execute("PRAGMA user_version").fetchone()[0] == SCHEMA_VERSION
    assert store.one("SELECT name FROM roster WHERE id = 'a'")["name"] == "A"          # data survives
    backups = list((root / "backups" / "db").glob("*_v0.sqlite"))
    assert len(backups) == 1                                                         # the pre-migration copy
    assert "category" not in {r[1] for r in sqlite3.connect(backups[0]).execute("PRAGMA table_info(roster)")}

    Store(config.Project("t_migrate", root, {}))                                       # already current: no second backup
    assert len(list((root / "backups" / "db").glob("*.sqlite"))) == 1
