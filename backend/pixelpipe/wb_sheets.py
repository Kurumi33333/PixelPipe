"""Design-sheet prompt, job execution and adoption."""
from __future__ import annotations

import random
import shutil
import time
from pathlib import Path

from PIL import Image

from . import codex, style_anchor
from .config import Project
from .imaging.sheetcheck import check_sheet
from .prompts import (
    CHROMA_NAMES,
    DRAWN_VIEW_ORDER,
    LOOK_KEYS,
    compile_sheet_edit_prompt,
    compile_sheet_prompt,
    creature_look_config,
    creature_variation,
    is_creature,
    pinned_looks,
    roll_variation,
    variation_text,
)
from .wb_cast import VARIANT_AGES
from .wb_jobs import (
    _job_guard,
)


def _roster_description(src: dict) -> str:
    """Combine roster visual brief (`idea`) and world excerpt (`source`) without letting lore-only source hide costume cues in idea."""
    idea = (src.get("idea") or "").strip()
    source = (src.get("source") or "").strip()
    if idea and source:
        if idea == source or source in idea:
            return idea
        if idea in source:
            return source
        return f"{idea} {source}"
    return idea or source


class SheetMixin:
    def _draw_project(self, ch: dict) -> Project:
        key = ch["bible"].get("chroma_key")
        if not key and (life := self._creature_life_stage(ch)):
            previous = life["previous"]
            if previous and previous["sheet_id"]:
                key = (self.sheet(previous["sheet_id"])["meta"] or {}).get("chroma_key")
        return self.p.with_chroma(key)

    def _roster_source(self, cid: str) -> dict:
        ch = self.character(cid)
        family_id = ch.get("family_id") or cid
        return self.db.one("SELECT idea, source FROM roster WHERE character_id = ? OR character_id = ? "
                           "ORDER BY CASE WHEN character_id = ? THEN 0 ELSE 1 END LIMIT 1", cid, family_id, cid) or {}

    def _look_skip(self, ch: dict, src: dict) -> set[str] | None:
        """Humanoid parameters omitted because the world text already specifies them."""
        if not str(ch["asset_class"]).startswith("humanoid"):
            return None
        skip = pinned_looks(f"{src.get('idea') or ''} {src.get('source') or ''}")
        if ch.get("variant_name") in VARIANT_AGES:
            skip.add("age")
        return skip

    def _sheet_look(self, ch: dict, src: dict, look: dict, skip: set[str] | None,
                    history: list[dict] | None = None, *, preview: bool = False) -> dict:
        if (ch["bible"].get("sheet_prompt") or "").strip():
            return {}
        if is_creature(ch):
            return creature_variation(ch, src.get("source") or src.get("idea") or "", look)
        if skip is None:
            return {}
        parts = roll_variation(random.Random(), history, look, skip)
        return {key: value for key, value in parts.items() if key in look} if preview else parts

    def _sheet_engine(self, engine: str) -> str:
        return codex.preflight(engine)

    def preview_sheet_prompt(self, cid: str, reference_indices: list[int] | None = None) -> dict:
        """The text a fresh design-sheet draw would send now: only the look parameters the user locked are in it; the rest are
        rolled at draw time, so the preview leaves them out (`random` counts them)."""
        ch = self.character(cid)
        look = ch["bible"].get("look") or {}
        typed = (ch["bible"].get("sheet_prompt") or "").strip()
        src = self._roster_source(cid)
        source = _roster_description(src)
        skip = self._look_skip(ch, src)
        parts = self._sheet_look(ch, src, look, skip, preview=True)
        references = self._character_reference_images(cid)
        selected = set(reference_indices or [])
        labels = [ref["label"] for ref in references if ref.get("required") or ref["index"] in selected]
        project = self._draw_project(ch)
        prompt = compile_sheet_prompt(project, ch, source, variation_text(parts), labels)
        return {"prompt": prompt, "random": 0 if typed or skip is None else len([k for k in LOOK_KEYS if k not in look and k not in skip]),
                "chroma_key": project.gen["chroma_key"],
                "chroma_options": {key: name for key, name in CHROMA_NAMES.items() if name in ("magenta", "green") or key == project.gen["chroma_key"]},
                **({"creature_look": creature_look_config(ch, source)} if is_creature(ch) else {}),
                "references": [{"index": ref["index"], "label": ref["label"], "required": bool(ref.get("required"))} for ref in references]}

    def draw_sheets(self, cid: str, n: int, engine: str = "codex", reference_indices: list[int] | None = None) -> list[int]:
        """Queue n design-sheet draws for the character (one image each; pick the best, it becomes the reference)."""
        engine = self._sheet_engine(engine)
        ch = self.character(cid)
        self._snapshot_legacy_variant_references(cid, reference_indices)
        # The look is rolled here, one draw after the other, so a batch avoids repeats within itself: the draws run in parallel
        # and none of them has saved its result yet when the next one starts.
        look = ch["bible"].get("look") or {}
        src = self._roster_source(cid)
        skip = self._look_skip(ch, src)
        reference_images = self._selected_character_reference_images(cid, reference_indices)
        chroma_key = self._draw_project(ch).gen["chroma_key"]
        history = [(r["meta"] or {}).get("variation_parts") or {} for r in self.db.all(
            "SELECT meta FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        ids = []
        for _ in range(n):
            parts = self._sheet_look(ch, src, look, skip, history)
            history.append(parts)
            ids.append(self.db.insert("sheets", character_id=cid, status="queued", meta={
                "variation_parts": parts, "variation_locked": [k for k in parts if k in look], "engine": engine,
                "reference_images": reference_images, "chroma_key": chroma_key}))
        self._enqueue_jobs("sheet", ids)
        return ids

    def draw_sheet_variants(self, cid: str, sid: int, n: int, reroll: list[str] | None = None, engine: str = "codex",
                            reference_indices: list[int] | None = None) -> list[int]:
        """Queue n text-only draws that keep the look of sheet `sid` (every parameter it used is locked) except the `reroll` ones.
        Nothing of the old picture is attached: each draw is a fresh session, so there is no repaint and no context carried over."""
        engine = self._sheet_engine(engine)
        s = self.sheet(sid)
        if s["character_id"] != cid:
            raise ValueError("sheet belongs to another character")
        self._snapshot_legacy_variant_references(cid, reference_indices)
        reference_images = self._selected_character_reference_images(cid, reference_indices)
        parts = (s["meta"] or {}).get("variation_parts") or {}
        locked = {k: v for k, v in parts.items() if k not in (reroll or [])}
        ch = self.character(cid)
        chroma_key = self._draw_project(ch).gen["chroma_key"]
        src = self._roster_source(cid)
        skip = self._look_skip(ch, src)
        history = [(r["meta"] or {}).get("variation_parts") or {} for r in self.db.all("SELECT meta FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        ids = []
        for _ in range(n):
            new = self._sheet_look(ch, src, locked, skip, history) if parts else {}
            history.append(new)
            ids.append(self.db.insert("sheets", character_id=cid, status="queued", meta={
                "variation_parts": new, "variation_locked": list(locked), "variant_of": sid, "engine": engine,
                "reference_images": reference_images, "chroma_key": chroma_key}))
        self._enqueue_jobs("sheet", ids)
        return ids

    def draw_sheet_edits(self, cid: str, sid: int, change: str, n: int, engine: str = "codex") -> list[int]:
        """Queue n edits of sheet `sid`: a fresh session gets the picture as its only reference plus one change sentence."""
        engine = self._sheet_engine(engine)
        s = self.sheet(sid)
        if s["character_id"] != cid:
            raise ValueError("sheet belongs to another character")
        if not (change or "").strip():
            raise ValueError("say what to change")
        if not s["raw_path"] or not Path(s["raw_path"]).is_file():
            raise ValueError("that sheet has no image")
        chroma_key = self._draw_project(self.character(cid)).gen["chroma_key"]
        ids = [self.db.insert("sheets", character_id=cid, status="queued", meta={
            "edit_of": sid, "edit_change": change.strip(), "variation_parts": (s["meta"] or {}).get("variation_parts") or {},
            "engine": engine, "chroma_key": chroma_key}) for _ in range(n)]
        self._enqueue_jobs("sheet", ids)
        return ids

    def run_sheet(self, sid: int) -> None:
        row = self.db.one("SELECT * FROM sheets WHERE id = ?", sid)
        ch = self.character(row["character_id"])
        project = self.p.with_chroma((row["meta"] or {}).get("chroma_key"))
        run_dir = self.p.runs_dir / f"sheet_{sid:05d}"
        self.db.update("sheets", sid, status="running", run_dir=str(run_dir), meta={**(row["meta"] or {}), "started_at": time.time()})
        try:
            src = self._roster_source(ch["id"])
            parts = (row["meta"] or {}).get("variation_parts") or {}   # rolled when the draw was queued
            variation = variation_text(parts)
            rmeta = row["meta"] or {}
            refs: list[Path] = []
            if rmeta.get("edit_of"):   # one change to an approved picture, drawn in a fresh session
                parent = self.sheet(rmeta["edit_of"])["raw_path"]
                refs = [Path(parent)]
                variation = ""
                prompt = compile_sheet_edit_prompt(project, rmeta["edit_change"], ch)
            else:
                reference_images = self._character_reference_images(ch["id"], rmeta.get("reference_images") or [])
                refs = [ref["path"] for ref in reference_images]
                labels = [ref["label"] for ref in reference_images]
                prompt = compile_sheet_prompt(project, ch, _roster_description(src), variation, labels)
                if style_anchor.path():   # §339: the target-quality lineup rides along as the last image
                    refs.append(style_anchor.path())
            meta = codex.draw("image.sheet_edit" if rmeta.get("edit_of") else "image.sheet", prompt, refs, run_dir,
                              self.p.gen["timeout_s"], rmeta.get("engine") or "codex", fake="sheet", sheet_figures=len(DRAWN_VIEW_ORDER))
        except Exception as e:
            self.db.update("sheets", sid, status="failed", error=str(e))
            return
        meta["variation"], meta["variation_parts"] = variation, parts
        meta["chroma_key"] = project.gen["chroma_key"]
        meta["variation_locked"] = (row["meta"] or {}).get("variation_locked") or []
        for k in ("edit_of", "edit_change", "variant_of"):
            if (row["meta"] or {}).get(k) is not None:
                meta[k] = row["meta"][k]
        if rmeta.get("reference_images"):
            meta["reference_images"] = rmeta["reference_images"]
        raw = (meta["images"] or [None])[0]
        if meta["status"] == "done" and raw:
            try:
                report, norm = check_sheet(Image.open(raw), project.chroma_rgb(), views=len(DRAWN_VIEW_ORDER))
                meta["check"] = report
                if norm is not None:
                    dst = Path(raw).with_name("sheet_norm.png")
                    norm.save(dst)
                    meta["raw_image"], raw = raw, str(dst)
                    meta["view_order"] = DRAWN_VIEW_ORDER
            except Exception as e:   # a failed measurement never loses the drawing
                meta["check"] = {"verdict": "warn", "note": f"尺寸检查失败：{e}"}
        self.db.update("sheets", sid, status=meta["status"], meta=meta, raw_path=raw)

    def import_sheet(self, cid: str, src: Path, approve: bool = True) -> dict:
        """Use an existing picture (a concept board crop, hand-drawn art ...) as the design sheet: no quota."""
        self.character(cid)
        src = Path(src)
        if not src.is_file():
            raise ValueError(f"not a file: {src}")
        sid = self.db.insert("sheets", character_id=cid, status="done")
        run_dir = self.p.runs_dir / f"sheet_{sid:05d}"
        run_dir.mkdir(parents=True, exist_ok=True)
        dst = run_dir / "raw_1.png"
        Image.open(src).convert("RGB").save(dst)
        self.db.update("sheets", sid, run_dir=str(run_dir), raw_path=str(dst), meta={"status": "done", "images": [str(dst)], "imported_from": str(src)})
        return self.approve_sheet(cid, sid) if approve else self.character_detail(cid)

    def sheet(self, sid: int) -> dict:
        s = self.db.one("SELECT * FROM sheets WHERE id = ?", sid)
        if not s:
            raise KeyError(f"unknown sheet {sid}")
        return s

    def approve_sheet(self, cid: str, sid: int) -> dict:
        """Use one saved design sheet; changing it clears only this variant's later work."""
        with _job_guard:
            self._assert_character_idle(cid, sheets=False)
            ch = self.character(cid)
            s = self.sheet(sid)
            if s["character_id"] != cid or not s["raw_path"]:
                raise ValueError("sheet has no image or belongs to another character")
            if ch["sheet_id"] != sid:
                self._clear_character_downstream(cid, keep_design_sheet=False)
            self.db.update("sheets", sid, pick="approved")
            for other in self.db.all("SELECT id FROM sheets WHERE character_id = ? AND pick = 'approved' AND id != ?", cid, sid):
                self.db.update("sheets", other["id"], pick="pending")
            dst = self.p.approved_dir / cid / "design_sheet.png"
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(s["raw_path"], dst)
            self.db.update("characters", cid, sheet_id=sid)
            return self.character_detail(cid)

    def reject_sheet(self, cid: str, sid: int) -> dict:
        with _job_guard:
            self._assert_character_idle(cid, sheets=False)
            sheet = self.sheet(sid)
            if sheet["character_id"] != cid:
                raise ValueError("design sheet belongs to another character")
            if self.character(cid)["sheet_id"] == sid:
                self._clear_character_downstream(cid, keep_design_sheet=False)
                self.db.update("characters", cid, sheet_id=None)
            self.db.update("sheets", sid, pick="rejected")
            return self.character_detail(cid)
