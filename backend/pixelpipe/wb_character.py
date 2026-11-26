"""The character card's own operations (§436, module P3): height in metres, rows per character, archive / restore, and the
permanent delete that keeps a backup of the character's files and rows.

Mixed into Workbench, which supplies the height table and the conversion constants.
A character without a height keeps `imaging.convert.CHARACTER_ROWS`.
"""
from __future__ import annotations

import json
from pathlib import Path

from .imaging.convert import CHARACTER_ROWS

HEIGHT_RANGE = (0.5, 3.0)   # metres: below 0.5 a character cannot be drawn at 20 rows/m, above 3 it stops being this world's cast


class CharacterMixin:
    # --- the height table (§277, §436 E) -------------------------------------------------
    def _height_rows(self) -> list[dict]:
        f = self._heights_file()
        if not f.is_file():
            return []
        return [r for r in json.loads(f.read_text(encoding="utf-8")) if isinstance(r, dict) and r.get("id")]

    def _write_heights(self, rows: list[dict]) -> None:
        """Write the table back the way the game's script reads it: one entry per line, every other entry untouched (§436)."""
        f = self._heights_file()
        lines = ",\n".join("  " + json.dumps(r, ensure_ascii=False) for r in rows)
        data = ("[\n" + lines + "\n]\n" if rows else "[]\n").encode("utf-8")
        writer = getattr(self, "_write_project_file", None)
        if writer:
            writer(f, data)
        else:
            f.parent.mkdir(parents=True, exist_ok=True)
            f.write_bytes(data)

    def character_height(self, cid: str) -> float | None:
        """The character's height in metres, or None when the game's table has no row for it yet."""
        self.character(cid)   # unknown character -> KeyError (404)
        for row in self._height_rows():
            h = row.get("height")
            if row["id"] == cid and isinstance(h, (int, float)):
                return float(h)
        return None

    def set_character_height(self, cid: str, metres: float) -> dict:
        """Write one character's height into the game's table: this is what rows and the Unity world height come from."""
        self.character(cid)
        try:
            m = float(metres)
        except (TypeError, ValueError):
            raise ValueError(f"身高必须是数字（米），收到 {metres!r}")
        lo, hi = HEIGHT_RANGE
        if not lo <= m <= hi:
            raise ValueError(f"身高必须在 {lo:g}–{hi:g} 米之间（收到 {m:g}）")
        rows = self._height_rows()
        row = next((r for r in rows if r["id"] == cid), None)
        if row is None:
            rows.append({"id": cid, "height": round(m, 2)})
        else:
            row["height"] = round(m, 2)
        self._write_heights(rows)
        return self.character_height_info(cid)

    def character_height_info(self, cid: str) -> dict:
        return {"id": cid, "height_m": self.character_height(cid), "rows": self.rows_for(cid)}

    def rows_for(self, cid: str) -> int:
        """How many pixel rows this character is drawn in: height × 20, at least the minimum; a character without a height
        keeps the pixel-grid default (imaging.convert.CHARACTER_ROWS)."""
        h = self.character_height(cid)
        return CHARACTER_ROWS if h is None else max(self.MIN_ROWS, int(round(h * self.ROWS_PER_M)))

    def _delete_heights(self, ids: list[str]) -> None:
        """Take the character's rows out of the game's height table: only those rows, every other entry and the file's layout
        untouched (§436 E). A height that belongs to a character that is gone is what the game would draw next."""
        gone = set(ids)
        rows = self._height_rows()
        if any(r["id"] in gone for r in rows):
            self._write_heights([r for r in rows if r["id"] not in gone])

    # --- archive (§436 B) ------------------------------------------------------------------
    def archive_character(self, cid: str) -> dict:
        """Hide a character from the lists, the overview and the pack; its drawings and rows stay as they are."""
        self.character(cid)
        self.db.update("characters", cid, archived=1)
        return {"id": cid, "archived": True}

    def restore_character(self, cid: str) -> dict:
        self.character(cid)
        self.db.update("characters", cid, archived=0)
        return {"id": cid, "archived": False}

    # --- permanent delete (§436 B) ---------------------------------------------------------
    def _family_ids(self, cid: str, ch: dict) -> list[str]:
        """A character and, when it heads a family, its variants: they are one production line (§59.62), so they go together.
        Deleting a single variant takes only that variant."""
        head = ch.get("family_id") or cid
        if head != cid:
            return [cid]
        return [cid] + [r["id"] for r in self.db.all("SELECT id FROM characters WHERE family_id = ? AND id != ? ORDER BY id", cid, cid)]

    def _character_rows(self, ids: list[str]) -> dict:
        """Every database row the delete takes, read before anything is gone (they go into the backup); the height table's rows
        for these characters are read with them."""
        q = ", ".join("?" for _ in ids)
        gone = set(ids)
        out = {"characters": self.db.all(f"SELECT * FROM characters WHERE id IN ({q})", *ids),
               "specs": self.db.all(f"SELECT * FROM specs WHERE character_id IN ({q})", *ids),
               "sheets": self.db.all(f"SELECT * FROM sheets WHERE character_id IN ({q})", *ids),
               "generations": self.db.all(f"SELECT g.* FROM generations g JOIN specs s ON s.id = g.spec_id WHERE s.character_id IN ({q})", *ids),
               "candidates": self.db.all(f"SELECT c.* FROM candidates c JOIN specs s ON s.id = c.spec_id WHERE s.character_id IN ({q})", *ids),
               "assets": self.db.all(f"SELECT a.* FROM assets a JOIN specs s ON s.id = a.spec_id WHERE s.character_id IN ({q})", *ids),
               "heights": [r for r in self._height_rows() if r["id"] in gone]}
        names = {r["id"] for r in out["characters"]}
        out["roster"] = [r for r in self.db.all("SELECT id, character_id FROM roster WHERE character_id IS NOT NULL")
                         if r["character_id"] in names]
        return out

    def _character_files(self, ids: list[str], rows: dict) -> list[Path]:
        """The files the delete takes: the character files, its approved assets and the runs of its sheets and draws. Only paths
        inside the project folder, each one once."""
        roots: list[Path] = [self.p.approved_dir / cid for cid in ids] + [self.p.characters_dir / f"{cid}.json" for cid in ids]
        roots += [Path(r["run_dir"]) for r in rows["sheets"] + rows["generations"] if r.get("run_dir")]
        roots += [Path(r["conv_dir"]) for r in rows["candidates"] if r.get("conv_dir")]
        roots += [Path(r["raw_path"]) for r in rows["candidates"] if r.get("raw_path")]
        out, seen = [], set()
        for f in roots:
            real = self._inside(f) if not f.is_symlink() else None   # never follow a link out of the project
            if real and real.exists() and real not in seen:
                seen.add(real)
                out.append(real)
        # a run directory already covers the candidate files inside it: keep the outermost paths only
        return [f for f in out if not any(other != f and other in f.parents for other in out)]

    def delete_character(self, cid: str, drop_roster: bool = False) -> dict:
        """Zip the character's files and rows into backups/characters/, then delete them (§436 B): a refused delete leaves
        everything as it was. Its height row goes with it. Its roster entry stays, back to "listed, not built", unless
        `drop_roster`: a delete that came from the character's own delete plan takes the entry with it."""
        file_batch_getter = getattr(self, "_current_file_batch", None)
        transaction = getattr(self, "_roster_file_transaction", None)
        if file_batch_getter and transaction and not file_batch_getter():
            with transaction():
                return self.delete_character(cid, drop_roster)
        ch = self.character(cid)
        self._assert_character_idle(cid)   # a queued or running draw works on these rows: refuse (409)
        ids = self._family_ids(cid, ch)
        rows = self._character_rows(ids)
        files = self._character_files(ids, rows)
        file_batch = file_batch_getter() if file_batch_getter else None
        q = ", ".join("?" for _ in ids)
        self._delete_heights(ids)   # the height row is a file, not a database row: kept in the item's meta
        with self.db.transaction() as c:
            c.execute(f"DELETE FROM batch_production WHERE id IN ({q})", ids)
            if drop_roster:
                c.execute(f"DELETE FROM roster WHERE character_id IN ({q})", ids)
            else:
                c.execute(f"UPDATE roster SET character_id = NULL WHERE character_id IN ({q})", ids)
        # one recycle-bin item: files, and every row from the children up (generations, candidates, assets, specs, sheets, characters)
        spec = f"SELECT id FROM specs WHERE character_id IN ({q})"
        item = self.trash.discard(
            "character", f"角色 {ch.get('name') or cid}", paths=files,
            meta={"character": cid, "characters": ids, "heights": rows["heights"], "roster": rows["roster"]},
            tables=[("assets", f"spec_id IN ({spec})", ids), ("candidates", f"spec_id IN ({spec})", ids),
                    ("generations", f"spec_id IN ({spec})", ids), ("specs", f"character_id IN ({q})", ids),
                    ("sheets", f"character_id IN ({q})", ids), ("characters", f"id IN ({q})", ids)],
            register_created=file_batch.register_created if file_batch else None,
            remove_path=(lambda p: file_batch.remove_path(p)) if file_batch else None)
        return {"trash_id": item.get("id"), "backup": str(self.trash.dir / f"{item.get('id')}.zip"),
                "removed": {**{k: len(v) for k, v in rows.items()}, "files": item.get("file_count", 0)}}
