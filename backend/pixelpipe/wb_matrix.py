"""Asset matrix progress and generation status for each stage."""
from __future__ import annotations

import hashlib
import json
from pathlib import Path

from .config import mirror_source
from .prompts import CREATURE_LIFE_STAGES
from .wb_cast import HUMAN_AGE_STAGES
from .wb_flow_image import flow_image_guide_info
from .wb_jobs import (
    DRAW_FAILURES,
    _active_character_jobs,
)
from .wb_roster import asset_category


class MatrixMixin:
    def _cell(self, spec: dict, anchor_id: int | None, jobs: list[dict]) -> dict:
        sid = spec["id"]
        cands = self.db.all("SELECT id, generation_id, status, report, play_order, play_ms, edits, conv_dir FROM candidates WHERE spec_id = ? ORDER BY id", sid)
        last = jobs[0] if jobs else None
        gens = sum(job["status"] in ("queued", "running") for job in jobs)
        drawing = bool(gens) or any(c["report"] is None for c in cands)
        latest_draw = max([last["id"] if last else 0, *(c["generation_id"] for c in cands)])
        failed = bool(last and last["id"] == latest_draw and last["status"] in DRAW_FAILURES) or any(
            c["generation_id"] == latest_draw and c["status"] == "error" for c in cands)
        approved = next((c for c in cands if c["status"] == "approved"), None)
        # once a cell has its pick, the other pending draws are spares (still listed on the spec page), not review work
        reviewable = [] if approved else [c for c in cands if c["status"] == "pending" and c["report"] and "overall" in c["report"]]
        rank = {"pass": 0, "warn": 1, "fail": 2}
        reviewable.sort(key=lambda c: (rank.get(c["report"]["overall"], 3), c["report"]["order"]["mean_step"]))
        if approved:
            status = "approved"
        elif drawing:
            status = "drawing"
        elif reviewable:
            status = "review"
        elif any(c["status"] in ("rejected", "error") for c in cands):
            status = "rework"
        else:
            status = "empty"
            # nothing came out and the newest draw failed: say so on the tile instead of looking like nothing was ever drawn
            if last and last["status"] in DRAW_FAILURES:
                status = "failed"
        show = approved or (reviewable[0] if reviewable else None)
        cd = self._clip_def(spec)
        return {
            "spec_id": sid, "clip": spec["clip"], "direction": spec["direction"], "status": status,
            "start": cd.get("start", "view"), "still": bool(cd.get("pose_still")),   # what it is drawn from; a still is drawn, never a video (§156)
            "flow_image_guide": flow_image_guide_info(spec["clip"], spec["direction"]),
            "pending_draws": gens, "to_review": len(reviewable), "review_ids": [c["id"] for c in reviewable],
            "draw_state": "drawing" if drawing else "failed" if failed else None,
            "rejected": sum(c["status"] == "rejected" for c in cands), "candidates": len(cands),
            # its timing too (the clip's frame time, or the durations set by hand), so the tile plays at the candidate's speed
            "show_candidate": show and {"id": show["id"], "rev": self._rev(show), "play_order": show["play_order"], "play_ms": show["play_ms"],
                                        "ms": cd["ms"],
                                        "frames": len((show["report"] or {}).get("conversion", {}).get("native_sizes", []))},
            "is_anchor": bool(approved and anchor_id and approved["id"] == anchor_id),
        }

    @staticmethod
    def _rev(cand: dict) -> str:
        """A short token that changes when a candidate's pictures are re-edited or re-ordered: the browser's cache-buster, so a tile
        showing the same URL reloads its frames after a hand edit (§178)."""
        try:   # the pictures themselves: re-rendered by an edit, a body change (§181) or a re-conversion even when the settings above look alike
            stamp = Path(cand["conv_dir"], "frames", "01.png").stat().st_mtime_ns
        except (KeyError, TypeError, OSError):
            stamp = None
        return hashlib.md5(json.dumps([cand.get("edits"), cand.get("play_order"), cand.get("play_ms"), stamp], sort_keys=True).encode()).hexdigest()[:8]

    def character_detail(self, cid: str) -> dict:
        ch = self.character(cid)
        active_steps = _active_character_jobs.get((self.p.id, cid), {}).copy()
        specs = self.db.all("SELECT * FROM specs WHERE character_id = ? ORDER BY id", cid)
        aset = ch["bible"].get("animation_set")
        grips = self._grips(ch)
        labels = {s["clip"]: s["label"] for s in self._slots(aset, grips)}
        rank = {k: i for i, k in enumerate(labels)}   # the animation set's order: a clip added later (the stance, §156) sits where the set puts it
        # the cells of a grip class taken off the character stay in the store (their draws are kept) but are not shown (§165)
        specs = [s for s in specs if s["clip"] in rank and not mirror_source(s["direction"])]
        jobs_by_spec = {s["id"]: [] for s in specs}
        active_draws = 0
        for job in self.db.all(
            "SELECT g.id, g.status, g.spec_id, g.meta FROM generations g JOIN specs s ON s.id = g.spec_id "
            "WHERE s.character_id = ? ORDER BY g.id DESC", cid,
        ):
            targets = (job["meta"] or {}).get("video_specs") or (job["meta"] or {}).get("pose_specs")
            ids = [sid for sid in (targets.values() if targets else (job["spec_id"],)) if sid in jobs_by_spec]
            for sid in ids:
                jobs_by_spec[sid].append(job)
            active_draws += bool(ids) and job["status"] in ("queued", "running")
        cells = [self._cell(s, ch["anchor_candidate_id"], jobs_by_spec[s["id"]]) for s in sorted(specs, key=lambda s: rank[s["clip"]])]
        per_grip = [c["clip"] for c in self.p.cfg["animation_sets"].get(aset, []) if c.get("per_grip")]
        for c in cells:   # which grip class a cell belongs to: the plain per-grip clips are the primary's
            base, _, g = c["clip"].partition("@")
            c["grip"] = g or (grips[0] if grips and base in per_grip else None)
        t = self.p.cfg.get("asset_templates", {}).get(ch["template"] or "", {})
        anchor = t.get("identity_anchor")
        typical = self._typical_s("sheets")
        sheets = [{**{k: s[k] for k in ("id", "status", "pick", "error", "created_at")}, "origin": self._origin(s["run_dir"], s["meta"], None, s["id"], "sheets"),
                   "chroma_key": (s["meta"] or {}).get("chroma_key") or self.p.gen["chroma_key"],
                   "progress": self._progress(s, typical)}
                  for s in self.db.all("SELECT * FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        src = self._roster_source(cid) or None
        for c in cells:
            c["ready"] = self.cell_ready({**ch, "cells": cells}, c)
        # One draw supplies all editable views, sharing the in-flight count.
        views = [c for c in cells if c["clip"] == "view"]
        motions = [c for c in cells if c["clip"] != "view"]
        view_draws = sum(c["pending_draws"] for c in views)
        for c in views:
            c["pending_draws"] = view_draws
            if view_draws and c["status"] != "approved":
                c["status"] = "drawing"
        family_id = ch.get("family_id") or cid
        family = self.db.one("SELECT name FROM characters WHERE id = ?", family_id) or ch
        variants = self.db.all("SELECT id, variant_name, sheet_id, archived FROM characters WHERE family_id = ? ORDER BY created_at, id", family_id)
        life_stage = self._creature_life_stage(ch, [v for v in variants if not v["archived"]])
        if life_stage:
            order = list(CREATURE_LIFE_STAGES)
            variants.sort(key=lambda v: order.index(v["variant_name"]) if v["variant_name"] in order else len(order))
        public_character = {k: v for k, v in ch.items() if k not in ("reference_character_id", "reference_images")}
        latest_sheet = next((s for s in reversed(sheets) if s["pick"] != "rejected"), None)
        sheet_state = (
            "drawing" if "sheet" in active_steps or any(s["status"] in ("queued", "running") for s in sheets)
            else "failed" if latest_sheet and latest_sheet["status"] in DRAW_FAILURES
            else "done" if ch["sheet_id"]
            else "doing" if latest_sheet
            else "todo"
        )
        return {
            **public_character, "family_id": family_id, "family_name": family["name"], "variant_name": ch.get("variant_name") or "默认",
            "variants": [{"id": v["id"], "variant_name": v["variant_name"]} for v in variants], "life_stage": life_stage,
            "sheets": sheets, "roster_source": src, "cells": cells, "clip_labels": labels, "template_label": t.get("label"),
            "grips": grips, "per_grip": per_grip,
            "grip_classes": [{"id": k, "label": v.get("label", k), "clips": self.p.grip_clips(aset, k)} for k, v in self.p.grip_classes.items()],
            "draws_per_cell": t.get("draws_per_cell", 4), "anchor_slot": anchor,
            "review_sheets": [s["id"] for s in sheets if not ch["sheet_id"] and s["pick"] == "pending" and s["status"] == "done"],
            "playtest_locked": self.locked(cid),
            "pack_clips": 0 if ch.get("archived") else sum(1 for _ in self._motion_assets(self.p, cid)),
            "step_states": {
                "sheet": sheet_state,
                "views": self._cell_step_state(views, "views" in active_steps),
                "motions": self._cell_step_state(motions, "motions" in active_steps),
            },
            "progress": {"approved": sum(c["status"] == "approved" for c in cells), "total": len(cells),
                         "review": sum(c["to_review"] for c in cells),
                         "drawing": active_draws},
        }

    @staticmethod
    def _cell_step_state(cells: list[dict], active: bool) -> str:
        if active or any(c["draw_state"] == "drawing" for c in cells):
            return "drawing"
        if any(c["draw_state"] == "failed" for c in cells):
            return "failed"
        if cells and all(c["status"] == "approved" for c in cells):
            return "done"
        return "doing" if any(c["status"] != "empty" for c in cells) else "todo"

    def list_characters(self, include_archived: bool = False) -> list[dict]:
        """The overview tiles; archived characters are hidden unless `include_archived` is set (§436 B)."""
        out = []
        for ch in self.db.all("SELECT id FROM characters" + ("" if include_archived else " WHERE archived = 0") + " ORDER BY created_at, id"):
            d = self.character_detail(ch["id"])
            # overview thumbnail: the anchor clip, else the first approved cell, else the first cell with a draw to review
            shown = [c for c in d["cells"] if c["show_candidate"]]
            pick = next((c for c in shown if c["status"] == "approved"), shown[0] if shown else None)
            thumb = d["anchor_candidate_id"] or (pick and pick["show_candidate"]["id"])
            thumb_rev = self._rev(self.candidate(thumb)) if thumb else None
            stage_order = (list(CREATURE_LIFE_STAGES).index(d["variant_name"]) if d["life_stage"]
                           else HUMAN_AGE_STAGES.index(d["variant_name"]) if str(d["asset_class"]).startswith("humanoid") and d["variant_name"] in HUMAN_AGE_STAGES
                           else None)
            out.append({**{k: d[k] for k in ("id", "name", "template", "template_label", "asset_class", "bible_status", "progress", "pack_clips", "step_states", "anchor_candidate_id", "sheet_id", "family_id", "variant_name", "archived")},
                        # Use the actual editable matrix, including current grip and multi-direction jobs.
                        "search_cells": [{"spec_id": c["spec_id"], "clip": c["clip"], "direction": c["direction"],
                                          "label": d["clip_labels"].get(c["clip"], c["clip"]),
                                          "review": c["to_review"], "failed": c["draw_state"] == "failed"}
                                         for c in d["cells"]],
                        "search_sheets": [{"id": s["id"], "failed": s["status"] in DRAW_FAILURES}
                                          for s in d["sheets"] if s["pick"] == "pending" and
                                          (s["status"] in DRAW_FAILURES or s["id"] in d["review_sheets"])],
                        "life_stage_order": stage_order,
                        "variant_count": len(d["variants"]),
                        "thumb_candidate_id": thumb, "thumb_rev": thumb_rev, "category": asset_category(d["asset_class"], d["bible"])})
        return out

    def cell_ready(self, d: dict, cell: dict) -> bool:
        """Views, combat stances and props need the design sheet; motions need their adopted directional start."""
        if cell["clip"] == "view" or cell.get("still") or self.p.cls(d["asset_class"]).get("static"):
            return d["sheet_id"] is not None
        # a motion needs the picture it is drawn from: the adopted flat view of its direction (§77: HD-2D sprites are drawn eye-level),
        # or for a battle clip the adopted stance of its direction (§156)
        views = [c for c in d["cells"] if c["clip"] == cell.get("start", "view")]
        if cell.get("start", "view") != "view":
            return all(any(c["direction"] == direction and c["status"] == "approved" for c in views)
                       for direction in ("s", "w", "n"))
        return not views or any(c["direction"] == cell["direction"] and c["status"] == "approved" for c in views)
