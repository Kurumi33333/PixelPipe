"""Asset restart, deletion and recycle-bin registration."""
from __future__ import annotations

import re
from pathlib import Path

from .wb_errors import CharacterBusy
from .wb_jobs import (
    _active_character_jobs,
    _job_guard,
)
from .wb_video import video_cut_path


class AssetLifecycleMixin:
    def _assert_character_idle(self, cid: str, sheets: bool = True) -> None:
        """Refuse while a draw works on this character's rows. `sheets=False`: design-sheet draws in flight do not count (they touch
        no views or motions, so adopting or discarding a finished sheet next to them is safe)."""
        active = {k: v for k, v in _active_character_jobs.get((self.p.id, cid), {}).items() if v and (sheets or k != "sheet")}
        busy_sheets = self.db.one("SELECT COUNT(*) n FROM sheets WHERE character_id = ? AND status IN ('queued','running')", cid)["n"] if sheets else 0
        busy_generations = self.db.one(
            "SELECT COUNT(*) n FROM generations g JOIN specs s ON s.id = g.spec_id "
            "WHERE s.character_id = ? AND g.status IN ('queued','running')", cid)["n"]
        if active or busy_sheets or busy_generations:
            raise CharacterBusy("这个变体还有生成任务在排队或处理中，完成后再继续")

    def _clear_character_downstream(self, cid: str, *, keep_design_sheet: bool) -> dict[str, int]:
        """Remove this variant's generated work while keeping its design-sheet history."""
        self.character(cid)
        generations = self.db.all(
            "SELECT g.id, g.run_dir FROM generations g JOIN specs s ON s.id = g.spec_id WHERE s.character_id = ?", cid)
        candidates = self.db.all(
            "SELECT c.id, c.raw_path, c.conv_dir FROM candidates c JOIN specs s ON s.id = c.spec_id WHERE s.character_id = ?", cid)
        assets = self.db.one("SELECT COUNT(*) n FROM assets a JOIN specs s ON s.id = a.spec_id WHERE s.character_id = ?", cid)["n"]

        doomed: list[Path] = []   # everything the recycle bin takes, in one item
        for candidate in candidates:
            conv_path = Path(candidate["conv_dir"]) if candidate.get("conv_dir") else None
            conv = self._inside(conv_path) if conv_path and not conv_path.is_symlink() else None
            if conv and conv.is_dir():
                doomed.append(conv)
            raw_path = Path(candidate["raw_path"]) if candidate.get("raw_path") else None
            if raw_path and not raw_path.is_symlink():
                raw = self._inside(raw_path)
                shared = self.db.one("SELECT COUNT(*) n FROM candidates WHERE raw_path = ? AND id != ?", candidate["raw_path"], candidate["id"])["n"]
                if raw and raw.is_file() and not shared:
                    doomed.append(raw)

        runs = self.p.runs_dir.resolve()
        other_raws = [Path(row["raw_path"]).resolve() for row in self.db.all(
            "SELECT c.raw_path FROM candidates c JOIN specs s ON s.id = c.spec_id "
            "WHERE s.character_id != ? AND c.raw_path IS NOT NULL", cid)]
        for generation_row in generations:
            raw = Path(generation_row["run_dir"]) if generation_row.get("run_dir") else runs / f"gen_{generation_row['id']:05d}"
            if raw.is_symlink():
                continue
            target = self._inside(raw)
            shared = target and any(target == path or target in path.parents for path in other_raws)
            if target and target.is_dir() and target.parent == runs and not shared:
                doomed.append(target)

        approved_raw = self.p.approved_dir / cid
        if approved_raw.is_symlink():
            raise ValueError("角色资源目录是符号链接，无法安全清理")
        approved = approved_raw.resolve()
        approved_root = self.p.approved_dir.resolve()
        root = self.p.root.resolve()
        if approved.exists() and root in approved.parents and approved_root in approved.parents and approved.is_dir():
            for child in list(approved.iterdir()):
                if keep_design_sheet and child.name == "design_sheet.png" and child.is_file() and not child.is_symlink():
                    continue
                if child.is_symlink():
                    self.trash.scrap(child, "a link out of the character's folder: only the link goes, never what it points at")
                elif child.is_file() or child.is_dir():
                    doomed.append(child)

        spec_ids = "SELECT id FROM specs WHERE character_id = ?"
        self.trash.discard("character_work", f"角色 {cid} 的生成结果", paths=doomed, meta={"character": cid, "keep_design_sheet": keep_design_sheet},
                           tables=[("assets", f"spec_id IN ({spec_ids})", (cid,)),
                                   ("candidates", f"spec_id IN ({spec_ids})", (cid,)),
                                   ("generations", f"spec_id IN ({spec_ids})", (cid,))])
        with self.db.conn() as conn:
            conn.execute("UPDATE specs SET status = 'open' WHERE character_id = ?", (cid,))
            conn.execute("UPDATE characters SET anchor_candidate_id = NULL WHERE id = ?", (cid,))
        return {"generations": len(generations), "candidates": len(candidates), "assets": assets}

    # --- deleting what was rejected (permanent: the rows and the files only they own) ---------------
    def _inside(self, path: str | Path | None) -> Path | None:
        """The path when it lies inside the project folder (nothing else is ever deleted), else None."""
        if not path:
            return None
        p, root = Path(path).resolve(), self.p.root.resolve()
        return p if root in p.parents else None

    def _drop_candidate(self, cand: dict) -> None:
        paths = []
        conv = self._inside(cand.get("conv_dir"))
        if conv and conv.is_dir():
            paths.append(conv)
        raw = self._inside(cand.get("raw_path"))
        shared = self.db.one("SELECT count(*) AS n FROM candidates WHERE raw_path = ? AND id != ?", cand["raw_path"], cand["id"])["n"]
        if raw and raw.is_file() and not shared:   # the cut image goes only when no other candidate was made from the same file
            paths.append(raw)
            cut_data = self._inside(video_cut_path(raw))
            if cut_data and cut_data.is_file():
                paths.append(cut_data)
        self.trash.discard("candidate", f"候选 #{cand['id']}", paths=paths, meta={"candidate": cand["id"], "spec": cand.get("spec_id")},
                           tables=[("assets", "candidate_id = ?", (cand["id"],)), ("candidates", "id = ?", (cand["id"],))])

    def delete_candidate(self, cid: int) -> dict:
        cand = self.candidate(cid)
        if cand["status"] != "rejected":
            raise ValueError("only a rejected candidate can be deleted")
        self._drop_candidate(cand)
        return {"deleted": [cid]}

    def _drop_sheet(self, sheet: dict) -> None:
        run = self._inside(sheet.get("run_dir"))
        self.trash.discard("sheet", f"设计稿 #{sheet['id']}", paths=[run] if run and run.is_dir() else [],
                           meta={"sheet": sheet["id"], "character": sheet.get("character_id")},
                           tables=[("sheets", "id = ?", (sheet["id"],))])

    def delete_sheet(self, cid: str, sid: int) -> dict:
        s = self.sheet(sid)
        if s["character_id"] != cid or s["pick"] != "rejected":
            raise ValueError("only a rejected design sheet of this character can be deleted")
        self._drop_sheet(s)
        return {"deleted": [sid]}

    def purge_rejected(self, cid: str, scope: str) -> dict:
        """Delete everything rejected in one step of a character: scope is sheets / views / motions."""
        if scope == "sheets":
            gone = self.db.all("SELECT * FROM sheets WHERE character_id = ? AND pick = 'rejected'", cid)
            for s in gone:
                self._drop_sheet(s)
            return {"deleted": [s["id"] for s in gone]}
        if scope not in ("views", "motions"):
            raise ValueError(f"unknown scope {scope}")
        clip = {"views": "s.clip = 'view'", "motions": "s.clip != 'view'"}[scope]
        gone = self.db.all(f"SELECT c.* FROM candidates c JOIN specs s ON s.id = c.spec_id WHERE s.character_id = ? AND c.status = 'rejected' AND {clip}", cid)
        for c in gone:
            self._drop_candidate(c)
        return {"deleted": [c["id"] for c in gone]}

    def restart_character_design(self, cid: str) -> dict:
        """Clear this variant's later work and return to its existing design sheets."""
        if not re.fullmatch(r"[a-z0-9_]+", cid):
            raise ValueError("角色 ID 格式不正确，无法安全重置")

        with _job_guard:
            ch = self.character(cid)
            self._assert_unlocked(cid)
            self._assert_character_idle(cid)
            removed = self._clear_character_downstream(cid, keep_design_sheet=bool(ch["sheet_id"]))
        return {"removed": removed}
