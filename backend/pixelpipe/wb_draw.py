"""Drawing specs, image generation and assembly of motion rows."""
from __future__ import annotations

import shutil
import time
import uuid
from pathlib import Path

from PIL import Image

from . import codex, fakegen, generation
from .config import Project, mirror_source, motion_directions
from .flow_image_options import FlowImageOptions
from .imaging.sheetcheck import split_views
from .prompts import (
    DRAWN_VIEW_ORDER,
    VIEW_ORDER,
    compile_candidate_edit_prompt,
    compile_prompt,
    rework_hints,
)
from .wb_flow_image import ENGINE as FLOW_IMAGE_ENGINE
from .wb_jobs import (
    _stitch_lock,
)


class DrawMixin:
    # --- specs -------------------------------------------------------------------------
    def create_spec(self, character_id: str, clip: str, direction: str) -> dict:
        ch = self.character(character_id)
        aset = ch["bible"].get("animation_set")
        cdef = self.p.clip_def(aset, clip)
        if direction not in motion_directions(cdef):
            raise ValueError(f"{clip!r} is not generated for direction {direction!r} ({cdef['directions']})")
        sid = self.db.insert("specs", character_id=character_id, animation_set=aset, clip=clip, direction=direction)
        return self.spec(sid)

    def spec(self, sid: int, no_guide: bool = False, row: int | None = None, project: Project | None = None) -> dict:
        s = self.db.one("SELECT * FROM specs WHERE id = ?", sid)
        if not s:
            raise KeyError(f"unknown spec {sid}")
        s["clip_def"] = self._clip_def(s)
        guide = self._guide_for(s["clip_def"], s["direction"])   # its file version goes into the image URL: a redrawn guide is never shown from cache
        s["pose_guide_rev"] = int(guide.stat().st_mtime) if guide else None
        reasons = [r for row in self.db.all("SELECT reject_reasons FROM candidates WHERE spec_id = ? AND status = 'rejected'", sid)
                   for r in (row["reject_reasons"] or [])]
        s["rework_hints"] = rework_hints(reasons)
        s["prompt"] = compile_prompt(**self._prompt_args(s, no_guide, row, project))
        return s

    def _prompt_args(self, s: dict, no_guide: bool = False, row: int | None = None, project: Project | None = None) -> dict:
        """What the prompt of one spec is built from: the draw and the prompt book (§136) use the same arguments."""
        ch = self.character(s["character_id"])
        cls = self.p.cls(ch["asset_class"])
        guide = str(s["clip_def"].get("pose_guide") or "")
        return dict(project=project or self._draw_project(ch), character=ch, clip=s["clip_def"], direction=s["direction"], avoid=s["rework_hints"],
                    reference=self._sheet_ref(s["character_id"]) is not None,
                    static=bool(cls.get("static")), block_px=cls.get("block_hint_px", 6), view=cls.get("view"),
                    pose_guide=bool(guide) and not no_guide, pose_legs=guide.endswith("_legs"), pose_sides=guide.endswith(("_limbs", "_body")),
                    pose_steps=None if no_guide or row is not None else self._pose_steps(s["clip_def"]),
                    row=None if row is None else (row, 0))

    def list_specs(self) -> list[dict]:
        rows = self.db.all("SELECT * FROM specs ORDER BY id")
        for r in rows:
            r["counts"] = {x["status"]: x["n"] for x in self.db.all(
                "SELECT status, COUNT(*) n FROM candidates WHERE spec_id = ? GROUP BY status", r["id"])}
        return rows

    # --- gacha -------------------------------------------------------------------------
    @staticmethod
    def _assert_source_direction(spec: dict) -> None:
        if mirror_source(spec["direction"]):
            raise ValueError("向右素材由向左素材镜像，请操作向左格")

    def draw(self, spec_id: int, n: int, engine: str = "codex", no_guide: bool = False,
             flow_image_options: FlowImageOptions | None = None, confirmed_cooldown_until: float | None = None, *,
             only_views: set[str] | None = None) -> list[int]:
        s = self.spec(spec_id)
        self._assert_source_direction(s)
        if engine == FLOW_IMAGE_ENGINE:
            return self.draw_flow_image(s, n, flow_image_options, confirmed_cooldown_until)
        codex.preflight(engine)
        ch = self.character(s["character_id"])
        draw_meta = {"chroma_key": self._draw_project(ch).gen["chroma_key"], **({"no_guide": True} if no_guide else {})}
        if (s["clip_def"].get("view") or s["clip_def"].get("pose_still") or self.p.cls(ch["asset_class"]).get("static")) and not ch["sheet_id"]:
            raise ValueError("请先采用设计稿：四面图、战斗姿势和道具都以设计稿为参考")
        if engine not in generation.ENGINES:
            raise ValueError(f"unknown engine {engine}")
        if s["clip_def"].get("view") or s["clip_def"].get("pose_still"):
            specs = self._view_specs(ch["id"], s["clip"])
            spec_id = specs.get(DRAWN_VIEW_ORDER[0], s)["id"]
            if s["clip_def"].get("pose_still"):
                draw_meta["pose_specs"] = {d: specs[d]["id"] for d in DRAWN_VIEW_ORDER if d in specs}
            if only_views is not None:
                draw_meta["only_views"] = sorted(only_views)
        rows = self.p.sheet_layout(s["clip_def"]["frames"])[1]
        if s["clip_def"].get("by_row") and rows > 1 and not s["clip_def"].get("view"):   # §101: one draw per row, stitched when all are in
            ids = []
            for _ in range(n):
                group = uuid.uuid4().hex[:8]
                ids += [self.db.insert("generations", spec_id=spec_id, status="queued", engine=engine,
                                       meta={**draw_meta, "group": group, "row": r, "rows": rows}) for r in range(rows)]
        else:
            ids = [self.db.insert("generations", spec_id=spec_id, status="queued", engine=engine, meta=draw_meta)
                   for _ in range(n)]
        self._enqueue_jobs("gen", ids)
        return ids

    def draw_candidate_edits(self, candidate_id: int, change: str, n: int, engine: str = "codex") -> list[int]:
        """Queue n edits of one picture (a view cut or a motion sheet): that picture is the reference, plus one change sentence."""
        if not (change or "").strip():
            raise ValueError("say what to change")
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        self._assert_source_direction(spec)
        project = self._draw_project(self.character(spec["character_id"]))
        if spec["clip_def"].get("view"):   # the cut, enlarged on the chroma background so the model sees the pixel blocks
            ref = self._view_cut_ref(cand, project)
        else:
            ref = Path(cand["raw_path"])
        if not ref or not ref.is_file():
            raise ValueError("that picture has no image")
        codex.preflight(engine)
        original = self.db.one("SELECT meta FROM generations WHERE id = ?", cand["generation_id"])
        layout = ((original or {}).get("meta") or {}).get("sheet_layout")
        ids = [self.db.insert("generations", spec_id=spec["id"], status="queued", engine=engine,
                              meta={"edit_change": change.strip(), "edit_raw": str(ref), "edit_of": candidate_id,
                                    "chroma_key": project.gen["chroma_key"], **({"sheet_layout": layout} if layout else {})}) for _ in range(n)]
        self._enqueue_jobs("gen", ids)
        return ids

    def run_generation(self, gen_id: int) -> None:
        g = self.db.one("SELECT * FROM generations WHERE id = ?", gen_id)
        slot = self.db.one("SELECT clip, direction FROM specs WHERE id = ?", g["spec_id"])
        if slot and mirror_source(slot["direction"]):
            self.db.update("generations", gen_id, status="dismissed")
            return
        if (g["meta"] or {}).get("kind") == "video":
            return self.run_video(gen_id)
        if g["engine"] == FLOW_IMAGE_ENGINE:
            return self.run_flow_image(gen_id, g)
        project = self.p.with_chroma((g["meta"] or {}).get("chroma_key"))
        row = (g["meta"] or {}).get("row")   # one row of a motion sheet (§101)
        spec = self.spec(g["spec_id"], row=row, project=project)
        run_dir = self.p.runs_dir / f"gen_{gen_id:05d}"
        salvaged = generation.salvage(run_dir, (g["meta"] or {}).get("started_at")) if (g["meta"] or {}).get("resume") else None   # cut off by a restart (recover_jobs)
        edit = (g["meta"] or {}).get("edit_raw")   # one change to one picture (a view cut or a motion sheet)
        view_set = bool(spec["clip_def"].get("view"))
        pose_set = bool((g["meta"] or {}).get("pose_specs")) and not edit
        grouped = view_set or pose_set
        draw_meta = {**(g["meta"] or {}), "started_at": time.time()}
        if grouped and not edit:
            # A recovered image predating this metadata was drawn as a four-pose row.
            draw_meta["view_order"] = draw_meta.get("view_order", VIEW_ORDER) if salvaged else DRAWN_VIEW_ORDER
        self.db.update("generations", gen_id, status="running", run_dir=str(run_dir), meta=draw_meta)
        no_guide = bool((g["meta"] or {}).get("no_guide"))   # a simple motion drawn without the pose guide image and prompt line
        if no_guide:
            spec = self.spec(g["spec_id"], no_guide=True, row=row, project=project)
        try:
            if salvaged:
                meta = salvaged
            else:
                prompt, refs = spec["prompt"], ([] if fakegen.enabled() else self._refs(spec, no_guide, row, project))
                if edit and not fakegen.enabled():   # the picture first; a view also gets the design sheet as the truth for what the change touches
                    prompt = compile_candidate_edit_prompt(project, g["meta"]["edit_change"],
                                                           spec["direction"] if view_set or spec["clip_def"].get("pose_still") else None)
                    refs = [Path(edit), *([self._sheet_ref(spec["character_id"])] if view_set else [])]
                    refs = [r for r in refs if r]
                band = self.p.cls(self.character(spec["character_id"])["asset_class"]).get("native_height_px")
                meta = codex.draw("image.frame_edit" if edit else "image.frame", prompt, refs, run_dir, self.p.gen["timeout_s"],
                                  g["engine"] or "codex", fake="sheet" if grouped else "frame",
                                  sheet_figures=1 if edit and view_set else len(DRAWN_VIEW_ORDER),
                                  native_height=sum(band) // 2 if band else 66)
        except generation.QuotaExceeded as e:  # leaves the cell open for a later fill
            self.db.update("generations", gen_id, status="skipped", error=str(e))
            self._row_done(gen_id)
            return
        except Exception as e:
            self.db.update("generations", gen_id, status="failed", error=str(e))
            self._row_done(gen_id)
            return
        for k_ in ("edit_change", "edit_raw", "edit_of", "no_guide", "group", "row", "rows", "replace_of", "sheet_layout", "only_views", "pose_specs"):
            if (g["meta"] or {}).get(k_) is not None:
                meta[k_] = g["meta"][k_]
        meta["chroma_key"] = project.gen["chroma_key"]
        if grouped and not edit:
            meta["view_order"] = draw_meta["view_order"]
        self.db.update("generations", gen_id, status=meta["status"], meta=meta)
        if row is not None:
            self._row_done(gen_id)
            return
        for k, raw in enumerate(meta["images"], 1):
            if view_set and edit:   # a single redrawn view: cropped to its figure, kept in its own folder (its own "set")
                out = run_dir / f"set_{k}"
                out.mkdir(parents=True, exist_ok=True)
                cut = split_views(Image.open(raw), project.chroma_rgb(), 1)[0]
                cut.save(out / f"view_{spec['direction']}.png")
                self._add_candidate(gen_id, spec["id"], out / f"view_{spec['direction']}.png")
            elif grouped:
                self._add_view_set(gen_id, spec["character_id"], Path(raw), run_dir / f"set_{k}", project, meta["view_order"],
                                   only_views=meta.get("only_views"), clip=spec["clip"])
            else:
                self._add_candidate(gen_id, spec["id"], Path(raw))

    # --- a motion drawn row by row (§101) ----------------------------------------------------------------------------------
    def _row_done(self, gen_id: int) -> None:
        """One row of a row-by-row draw is finished (or failed). When every row of its draw is in, stitch them into one sheet and make the
        candidate; a row that failed stays empty, and its tile offers to redraw just that row."""
        g = self.db.one("SELECT spec_id, meta FROM generations WHERE id = ?", gen_id)
        m = g["meta"] or {}
        if m.get("group") is None:
            return
        with _stitch_lock:
            sibs = self.db.all("SELECT id, status, meta, run_dir FROM generations WHERE json_extract(meta, '$.group') = ? ORDER BY id", m["group"])
            if any(s["status"] in ("queued", "running") for s in sibs) or any((s["meta"] or {}).get("stitched") for s in sibs):
                return
            for s in sibs:
                self.db.update("generations", s["id"], meta={**(s["meta"] or {}), "stitched": True})
        strips = {}
        for s in sibs:
            sm = s["meta"] or {}
            if s["status"] == "done" and sm.get("images"):
                strips[sm["row"]] = (s, Image.open(sm["images"][0]).convert("RGB"))
        if not strips:
            return
        rows = m["rows"]
        base = Image.open(self.candidate(m["replace_of"])["raw_path"]).convert("RGB") if m.get("replace_of") else None
        W, rh = (base.width, base.height // rows) if base else next(iter(strips.values()))[1].size
        sheet = Image.new("RGB", (W, rh * rows), self.p.with_chroma(m.get("chroma_key")).chroma_rgb())
        if base:
            sheet.paste(base.crop((0, 0, W, rh * rows)), (0, 0))
        for r, (_, im) in strips.items():
            sheet.paste(im if im.size == (W, rh) else im.resize((W, rh), Image.NEAREST), (0, r * rh))   # nearest: the pixel blocks stay hard
        owner = next(iter(strips.values()))[0]
        out = Path(owner["run_dir"]) / "stitched.png"
        sheet.save(out)
        missing = [] if base else [r for r in range(rows) if r not in strips]
        self.db.update("generations", owner["id"], meta={**(self.db.one("SELECT meta FROM generations WHERE id = ?", owner["id"])["meta"] or {}),
                                                         "rows_total": rows, "missing_rows": missing})
        self._add_candidate(owner["id"], g["spec_id"], out)

    def redraw_row(self, candidate_id: int, row: int, n: int = 1, engine: str = "codex") -> list[int]:
        """Draw one row of a row-by-row motion again; the rest of the sheet is kept and the result is a new candidate."""
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        self._assert_source_direction(spec)
        cd = spec["clip_def"]
        rows = self.p.sheet_layout(cd["frames"])[1]
        if not cd.get("by_row") or not 0 <= row < rows:
            raise ValueError("this motion is not drawn row by row, or the row does not exist")
        codex.preflight(engine)
        gen = self.db.one("SELECT meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
        key = (gen.get("meta") or {}).get("chroma_key") or self.p.gen["chroma_key"]
        ids = [self.db.insert("generations", spec_id=cand["spec_id"], status="queued", engine=engine,
                              meta={"group": uuid.uuid4().hex[:8], "row": row, "rows": rows, "replace_of": candidate_id, "chroma_key": key}) for _ in range(n)]
        self._enqueue_jobs("gen", ids)
        return ids

    def import_raw(self, spec_id: int, raw: Path) -> int:
        """Register an existing sheet as a candidate (no generation cost). For tests and
        for sheets made outside the tool."""
        self._assert_source_direction(self.spec(spec_id))
        gid = self.db.insert("generations", spec_id=spec_id, status="imported")
        run_dir = self.p.runs_dir / f"gen_{gid:05d}"
        run_dir.mkdir(parents=True, exist_ok=True)
        dst = run_dir / "raw_1.png"
        shutil.copy(raw, dst)
        self.db.update("generations", gid, run_dir=str(run_dir), meta={"source": str(raw), "images": [str(dst)]})
        return self._add_candidate(gid, spec_id, dst)

    def _add_candidate(self, gen_id: int, spec_id: int, raw: Path) -> int:
        cid = self.db.insert("candidates", generation_id=gen_id, spec_id=spec_id, raw_path=str(raw))
        try:
            self.process_candidate(cid)
        except Exception as e:
            self.db.update("candidates", cid, status="error", report={"error": str(e)})
        return cid
