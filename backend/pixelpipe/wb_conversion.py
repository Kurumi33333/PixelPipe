"""Candidate conversion, gates, and writing converted frames."""
from __future__ import annotations

import json
import shutil
import threading
import time
from math import ceil
from pathlib import Path

import numpy as np
from PIL import Image

from .imaging.convert import Conversion, convert_sheet, convert_video_sheet, mirror_half, preview_gif, sheet_image
from .imaging.finish import outline_frames
from .imaging.gates import LOCOMOTION, LOOP, gate_profile, run_all, run_static
from .imaging.stabilize import redraw_share, stabilize
from .wb_flow_image import ENGINE as FLOW_IMAGE_ENGINE
from .wb_jobs import _conversion_guard
from .wb_video import video_cut_data
from .wb_views import _look_id


def _finish_candidate_frames(
    conv: Conversion, *, mirror: bool, outline: bool, stabilize_loop: bool,
) -> None:
    if mirror and len(conv.frames) % 2 == 0:
        conv.frames = mirror_half(conv.frames)
        conv.notes.append("second half mirrored from the first")
    if stabilize_loop and len(conv.frames) >= 3:
        conv.frames, share = stabilize(conv.frames)
        conv.redraw = redraw_share(conv.frames)
        conv.notes.append(f"colour shimmer smoothed across frames ({share:.0%} of pixels)")
    if outline:
        conv.frames = outline_frames(conv.frames, conv.palette)
        conv.notes.append("outline: edge pixels set to the palette's darkest colour")


class ConversionMixin:
    def start_conversion(self, cand_id: int, kind: str, loop: tuple[float | None, float | None] | None = None) -> dict:
        """Re-cut / re-convert a candidate in the background. The state lives in the database (`candidates.busy`), so a reloaded page
        still sees it and a second click is refused while it runs. `loop` is a hand-picked cycle (start, period; both None = automatic)."""
        if loop is not None:
            self.loop_info(cand_id)   # refuse a candidate without a video before anything is marked busy
        with _conversion_guard:
            cand = self.candidate(cand_id)
            if cand.get("busy"):
                raise ValueError("这张正在转换中，等它完成")
            self.db.update("candidates", cand_id, busy={"kind": kind, "since": time.time()})

        def run() -> None:
            try:
                if loop is not None:
                    self.set_loop(cand_id, *loop)
                else:
                    self.rebuild_video_candidate(cand_id)
                self.process_candidate(cand_id)
            except Exception as e:   # noqa: BLE001 - the card must show why, and never stay busy
                self.db.update("candidates", cand_id, status="error", report={"error": str(e)})
            finally:
                self.db.update("candidates", cand_id, busy=None)

        threading.Thread(target=run, name=f"pixelpipe-convert-{cand_id}", daemon=True).start()
        return self.candidate(cand_id)

    def process_candidate(self, cid: int) -> dict:
        cand = self.candidate(cid)
        prev_edits = cand.get("edits")
        spec = self.spec(cand["spec_id"])
        ch = self.character(spec["character_id"])
        cls = self.p.cls(ch["asset_class"])
        cdef = spec["clip_def"]
        pose_height = self._pose_height(ch["id"], spec, cid) if cdef.get("pose_still") else None
        sheet = Image.open(cand["raw_path"])
        # a view or a pose still (§156) is one still figure: converted and gated like a prop
        static = bool(cls.get("static")) or bool(cdef.get("view")) or bool(cdef.get("pose_still"))
        # the anchor clip is the character's identity: its colours become the locked palette and G7's yardstick
        anchor = self._anchor(ch["id"])
        identity = self._identity(ch["id"]) if anchor and anchor["id"] != cid and not static else None
        lock = identity["palette"] if identity is not None and self.p.art.get("lock_palette", True) else None
        native, square_x, cls_min_nh = self._view_grid_flags(ch)
        look = None
        if cdef.get("view"):
            override = self._look_override.get(cid)
            if native:
                look = self._view_look(cand)
                if override is not None:
                    look = {**look, "palette": override["palette"]}
            else:
                look = override or self._view_look(cand)
            if look.get("native_grid") and cand["status"] == "approved":
                self._assert_unlocked(ch["id"])
            lock = np.array(look["palette"], int)
        elif (not static or cdef.get("pose_still")) and self.p.art.get("lock_palette", True) and (cp := self.character_palette(ch["id"])):
            lock = np.array(cp, int)   # the colours the four views were converted to, so a motion cannot drift from them
        gen = self.db.one("SELECT engine, meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
        meta = gen.get("meta") or {}
        sheet_layout = meta.get("sheet_layout")
        layout = tuple(sheet_layout) if sheet_layout else self.p.sheet_layout(cdef["frames"])
        frames = layout[0] * layout[1] if sheet_layout else cdef["frames"]
        project = self.p.with_chroma(meta.get("chroma_key"))
        key = project.chroma_rgb()
        video = meta.get("kind") == "video" and not static
        flow_image = gen.get("engine") == FLOW_IMAGE_ENGINE
        if video:   # real pixels already registered by video_to_frames: no re-alignment
            conv = convert_video_sheet(sheet, key, layout, cls.get("palette_colors") or self.p.art["palette_colors"], palette=lock)
        else:
            cell_size = (look or {}).get("cell") or cls.get("cell")
            if pose_height:
                # Stances can be wider than the standing view. Let the sampled figure
                # determine its canvas instead of shrinking it into the old class cell.
                cell_size = None
            # Flow draws its own sheet at a different pixel scale from the class guide.
            view_height = self._view_height(ch["id"], spec["direction"]) if not static else None
            min_native_height = cls_min_nh
            if flow_image and view_height:
                # A native-grid view may be taller than the class cell. Leave the
                # same two pixels of clearance that convert_sheet reserves.
                if cell_size:
                    cell_size = (cell_size[0], max(cell_size[1], ceil(view_height) + 2))
                # Reject grids that would leave considerably fewer rows than the target can display.
                min_native_height = view_height * 0.6
            conv = convert_sheet(sheet, key, frames, cls.get("palette_colors") or self.p.art["palette_colors"],
                                 tuple(cell_size) if cell_size else None, single=static, palette=lock,
                                 equalize=gate_profile(cdef) == LOCOMOTION, fit_height=look["height"] if look and not look.get("native_grid") else None,
                                 rows=self.rows_for(ch["id"]),   # the coarse grid follows the character's height (§436 E)
                                 min_block=None if flow_image else cls.get("min_block_px"),
                                 max_block=None if flow_image else cls.get("max_block_px"),
                                 target_height=self._own_height(ch["id"], cid) if gate_profile(cdef) == LOCOMOTION else None,
                                 motion_layout=layout if sheet_layout and not static else None,
                                 scale_to=(look["height"] if look and look.get("regrid") else pose_height) if static else view_height,
                                 min_native_height=min_native_height,
                                 square_x=square_x)
        small_loop = not static and gate_profile(cdef) == LOOP
        _finish_candidate_frames(
            conv,
            mirror=bool(cdef.get("mirror_half")) and spec["direction"] in ("s", "n"),
            outline=video or bool(cdef.get("view")),
            stabilize_loop=small_loop and not video,
        )
        if video and small_loop and len(conv.frames) >= 3:
            conv.redraw = redraw_share(conv.frames)
        report = run_static(sheet, conv, project, cls, size_band=not (cdef.get("view") or cdef.get("pose_still")), own_height=pose_height) if static else run_all(
            sheet, conv, project, cls, layout, frames, front_view=spec["direction"] in ("s", "n"), profile=gate_profile(cdef),
            # Flow image sheets have their own guide and frame count, separate from the mocap pose sequence.
            identity=identity, pose=None if flow_image else self._pose_expected(cdef, spec["direction"]),
            own_height=self._start_height(ch["id"], spec) or self._own_height(ch["id"], cid),
            timed=meta.get("kind") == "video", ordered=bool(sheet_layout))
        vinfo = video_cut_data(cand, meta)["info"] if meta.get("kind") == "video" else {}
        if vinfo.get("loop_guess") and not static:   # no clear cycle was found: a person decides whether the guessed loop is usable
            report["gates"]["G12_loop"] = {"verdict": "warn", "closure": vinfo.get("closure"), "seam_ratio": vinfo.get("seam_ratio"), "period": vinfo.get("period")}
            if report["overall"] == "pass":
                report["overall"] = "warn"
        if vinfo.get("edge_clipped") and not static:   # the video cut the figure off at the frame edge: shown, not hidden — a person decides
            report["gates"]["G13_edge"] = {"verdict": "warn", "note": "人物碰到视频边缘，可能缺一块"}
            if report["overall"] == "pass":
                report["overall"] = "warn"
        report["conversion"] = {"cell": conv.cell, "block_px": conv.block_px, "native_sizes": conv.native_sizes, "notes": conv.notes}
        if look:
            report["conversion"]["look"] = _look_id(look)
            if look.get("native_grid"):
                report["conversion"]["notes"].append("retained the detected pixel grid")
            Path(cand["raw_path"]).parent.joinpath(f"cand_{cid:05d}").mkdir(parents=True, exist_ok=True)
            (Path(cand["raw_path"]).parent / f"cand_{cid:05d}" / "look.json").write_text(json.dumps(look), encoding="utf-8")

        out = Path(cand["raw_path"]).parent / f"cand_{cid:05d}"
        (out / "frames").mkdir(parents=True, exist_ok=True)
        for i, f in enumerate(conv.frames, 1):
            Image.fromarray(f, "RGBA").save(out / "frames" / f"{i:02d}.png")
        order = report["order"]["order"]
        self._render(out, conv.frames, order, cdef["ms"])
        status = "pending" if cand["status"] == "error" else cand["status"]
        shutil.rmtree(out / "frames_orig", ignore_errors=True)  # a fresh conversion drops manual touch-ups
        self.db.update("candidates", cid, conv_dir=str(out), report=report, play_order=order, play_ms=None, edits=None, status=status)
        if prev_edits and static:   # a still keeps what was painted on it
            try:
                self._replay_edits(cid, prev_edits, np.array(look["palette"], int) if look else None)
            except ValueError as e:
                report["conversion"]["notes"].append(f"hand edits dropped: {e}")
                self.db.update("candidates", cid, report=report)
        result = self.candidate(cid)
        if look and look.get("native_grid") and result["status"] == "approved" and not result.get("edits"):
            self._resync_approved(result, spec)
        return result

    def _render(self, out: Path, frames, order, ms) -> None:
        sheet_image(frames, order).save(out / "sheet.png")
        preview_gif(frames, order, ms, out / "preview.gif")

    def _frames(self, cand: dict):
        import numpy as np

        return [np.asarray(Image.open(p).convert("RGBA")) for p in sorted(Path(cand["conv_dir"], "frames").glob("*.png"))]
