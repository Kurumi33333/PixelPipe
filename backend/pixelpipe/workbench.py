"""Workbench service: specs -> gacha draws -> candidates -> approve/reject -> promote -> export.

One Workbench per project (isolated store and folders). Image generation goes through
one global serial queue because all projects share one Codex account and quota.
"""
from __future__ import annotations

import hashlib
import json
import os
import queue
import random
import re
import shutil
import time
import sqlite3
import threading
import traceback
import uuid
from pathlib import Path

import numpy as np
from PIL import Image

from . import agent, fakegen, flowpoints, generation, videojob
from .config import REPO_ROOT, Project, load_project
from .imaging.sheetcheck import check_sheet, split_views
from .imaging.videoframes import VideoError, video_to_frames
from .imaging.convert import convert_sheet, convert_video_sheet, mirror_half, preview_gif, shared_look, sheet_image
from .imaging.edit import apply_edit, clean_edits
from .imaging.gates import LOCOMOTION, LOOP, gate_profile, identity_from_frames, run_all, run_static
from .prompts import LOOK_KEYS, VIEW_ORDER, compile_prompt, compile_video_prompt, compile_sheet_prompt, compile_sheet_edit_prompt, compile_candidate_edit_prompt, pinned_looks, rework_hints, roll_variation, variation_text
from .store import Store, now
from .wb_roster import RosterMixin, asset_category
from .wb_workflow import WorkflowMixin

BIBLE_FIELDS = ("name", "description", "key_features", "forbidden", "idea", "proportions", "outfit", "accessories", "palette", "category", "sheet_prompt", "sheet_negative", "look", "grips")
REJECT_TAGS = ["不顺", "像踏步", "半步/单侧", "换人了", "比例不对", "画大了", "道具错", "有残留", "其他"]


# --- global generation queue ----------------------------------------------------------
_jobs: "queue.Queue[tuple[str, str, int]]" = queue.Queue()  # (project, "gen" | "sheet", row id)
# Flow videos have their own line and worker (§154): Flow and Codex never wait for each other, and the Flow browser takes one video at a time
_video_jobs: "queue.Queue[tuple[str, str, int]]" = queue.Queue()
_workers: list[threading.Thread] = []
_benches: dict[str, "Workbench"] = {}
_lock = threading.Lock()
_stitch_lock = threading.Lock()   # the rows of one draw finish on different workers; only one of them stitches
def _look_id(look: dict) -> str:
    return hashlib.md5(json.dumps([look["palette"], round(look["height"], 1)]).encode()).hexdigest()[:10]


_identity_cache: dict[str, tuple] = {}  # character -> ((anchor id, conv dir), identity from its frames)


def get_workbench(project_id: str) -> "Workbench":
    with _lock:
        if project_id not in _benches:
            _benches[project_id] = Workbench(load_project(project_id))
        return _benches[project_id]


WORKERS = 4   # generations run four at a time; fixed, not user-adjustable


_running = 0   # draws a worker is busy with right now; qsize() only counts the ones still waiting


def _worker_loop(jobs: "queue.Queue[tuple[str, str, int]]") -> None:
    global _running
    while True:
        project_id, kind, row_id = jobs.get()
        with _lock:
            _running += 1
        try:
            wb = get_workbench(project_id)
            wb.run_sheet(row_id) if kind == "sheet" else wb.run_generation(row_id)
        except Exception:  # keep the worker alive; the error is stored on the generation
            traceback.print_exc()
        finally:
            with _lock:
                _running -= 1
            jobs.task_done()


def _ensure_worker() -> None:
    _workers[:] = [w for w in _workers if w.is_alive()]
    names = {w.name for w in _workers}
    for i in range(WORKERS):
        if f"pixelpipe-gen-{i}" not in names:
            w = threading.Thread(target=_worker_loop, args=(_jobs,), name=f"pixelpipe-gen-{i}", daemon=True)
            w.start(); _workers.append(w)
    for i in range(len(videojob.slot_projects())):   # one video worker per Flow slot (§168)
        if f"pixelpipe-video-{i}" not in names:
            w = threading.Thread(target=_worker_loop, args=(_video_jobs,), name=f"pixelpipe-video-{i}", daemon=True)
            w.start(); _workers.append(w)


def queue_size() -> int:
    return _jobs.qsize() + _video_jobs.qsize()


def running_size() -> int:
    return _running


class Workbench(RosterMixin, WorkflowMixin):
    def __init__(self, project: Project):
        self.p = project
        self.db = Store(project)
        self._look_override: dict[int, dict] = {}   # candidates being converted to another look (see approve)
        for c in self.db.all("SELECT id FROM characters WHERE template IS NOT NULL"):   # cells added to a template later (e.g. the four views) appear on old characters
            self._instantiate(c["id"])
        self._recover_jobs()

    def _recover_jobs(self) -> None:
        """Draws cut off by a backend restart go back on the queue; a running one first tries to pick up the pictures Codex finished on its own."""
        for table, kind in (("generations", "gen"), ("sheets", "sheet")):
            for r in self.db.all(f"SELECT id, status, meta FROM {table} WHERE status IN ('queued','running') ORDER BY id"):
                if r["status"] == "running" and (r["meta"] or {}).get("kind") == "video":   # the video is made by Flow and paid for: keep it if it came in, else do not buy it twice
                    if not Path(self.p.runs_dir / f"gen_{r['id']:05d}" / "video.mp4").is_file():
                        self.db.update(table, r["id"], status="failed", error="INTERRUPTED: the backend restarted while the video was being made")
                        continue
                if r["status"] == "running":
                    self.db.update(table, r["id"], status="queued", meta={**(r["meta"] or {}), "resume": True})
                (_video_jobs if (r["meta"] or {}).get("kind") == "video" else _jobs).put((self.p.id, kind, r["id"]))
                _ensure_worker()

    # --- characters ------------------------------------------------------------------
    def _origin(self, run_dir: str | None, meta: dict | None, engine: str | None = None) -> dict:
        """Where a picture came from: the prompt we compiled, what the image tool really received, how long it took."""
        meta = meta or {}
        f = Path(run_dir) / "prompt.md" if run_dir else None
        sent = meta.get("sent_prompts") or []
        return {"prompt": f.read_text(encoding="utf-8") if f and f.is_file() else None, "sent_prompt": sent[-1] if sent else None,
                "verbatim": meta.get("prompt_verbatim"), "elapsed_s": meta.get("elapsed_s"), "engine": engine or meta.get("engine"),
                "images": len(meta.get("images") or []), "variation": meta.get("variation") or None,
                "look": meta.get("variation_parts") or None, "look_locked": meta.get("variation_locked") or [],
                "edit_of": meta.get("edit_of"), "edit_change": meta.get("edit_change"), "variant_of": meta.get("variant_of"),
                "rows_total": meta.get("rows_total"), "missing_rows": meta.get("missing_rows") or []}

    def _typical_s(self, table: str) -> float:
        """How long a draw usually takes here: the median of the last finished ones (90 s until there are enough to say)."""
        ts = sorted(t for r in self.db.all(f"SELECT meta FROM {table} WHERE status = 'done' AND {'engine != ' + repr('video') if table == 'generations' else '1'} ORDER BY id DESC LIMIT 20")
                    if isinstance(t := (r["meta"] or {}).get("elapsed_s"), (int, float)) and t > 5)
        return round(ts[len(ts) // 2], 1) if len(ts) >= 3 else 90.0

    def _progress(self, row: dict, typical: float) -> dict:
        """What the UI needs for an estimated progress bar: Codex reports no real percentage, only when the draw started."""
        m = row.get("meta") or {}
        out = {"started_at": m.get("started_at"), "typical_s": typical}
        if m.get("kind") == "video":   # a video job reports the real step it is on, not an estimate
            out["stages"] = [{"key": k, "label": lb} for k, lb in videojob.STAGES]
            out["stage"], out["stage_pct"], out["stage_log"] = m.get("stage"), m.get("stage_pct"), m.get("stage_log") or []
        return out

    def generations_list(self) -> list[dict]:
        typical = self._typical_s("generations")
        rows = self.db.all("SELECT id, spec_id, status, error, created_at, engine, meta FROM generations ORDER BY id DESC LIMIT 100")
        return [{**{k: r[k] for k in ("id", "spec_id", "status", "error", "created_at", "engine")}, "progress": self._progress(r, typical),
                 "has_video": bool((r["meta"] or {}).get("video")),
                 "edit_of": (r["meta"] or {}).get("edit_of"), "row": (r["meta"] or {}).get("row"), "group": (r["meta"] or {}).get("group")} for r in rows]

    def generation_video(self, gen_id: int) -> Path:
        """The video a video job downloaded from Flow (kept next to the frames made from it)."""
        g = self.db.one("SELECT run_dir, meta FROM generations WHERE id = ?", gen_id)
        f = Path((g or {}).get("run_dir") or "", "video.mp4")
        if not g or not f.is_file() or self._inside(f) is None:
            raise KeyError(f"generation {gen_id} has no video")
        return f

    def _gen_origin(self, gen_id: int, cache: dict | None = None) -> dict:
        if cache is not None and gen_id in cache:
            return cache[gen_id]
        g = self.db.one("SELECT run_dir, meta, engine FROM generations WHERE id = ?", gen_id) or {}
        out = self._origin(g.get("run_dir"), g.get("meta"), g.get("engine"))
        if cache is not None:
            cache[gen_id] = out
        return out

    def sync_characters(self) -> list[dict]:
        """Load characters/<id>.json files of the project into the store."""
        for f in sorted(self.p.characters_dir.glob("*.json")):
            c = json.loads(f.read_text(encoding="utf-8"))
            self.upsert_character(c)
        return self.db.all("SELECT * FROM characters ORDER BY id")

    def upsert_character(self, c: dict) -> None:
        self.p.cls(c["asset_class"])  # validate
        if self.db.one("SELECT id FROM characters WHERE id = ?", c["id"]):
            self.db.update("characters", c["id"], name=c["name"], asset_class=c["asset_class"], bible=c, template=c.get("template"))
        else:
            self.db.insert("characters", id=c["id"], name=c["name"], asset_class=c["asset_class"], bible=c, template=c.get("template"))
        if c.get("template"):
            self._instantiate(c["id"])

    # --- asset templates & matrix (§21) ---------------------------------------------------
    def templates(self) -> dict:
        out = {}
        for tid, t in self.p.cfg.get("asset_templates", {}).items():
            out[tid] = {**t, "slots": self._slots(t["animation_set"])}
        return out

    def _slots(self, animation_set: str, grips: list[str] | tuple = ()) -> list[dict]:
        """One slot per (clip, direction). The first grip class owns the plain per-grip clips; every further one adds its own
        'clip@grip' cells (§165)."""
        clips = list(self.p.cfg["animation_sets"].get(animation_set, []))
        clips += [self.p.clip_def(animation_set, f"{k}@{g}") for g in grips[1:] for k in self.p.grip_clips(animation_set, g)]
        return [{"clip": c["clip"], "label": c.get("label", c["clip"]), "direction": d} for c in clips for d in c["directions"]]

    def _grips(self, ch: dict) -> list[str]:
        """The character's grip classes (§165), primary first; [] for a character without them (the plain clips only)."""
        return [g for g in (ch["bible"].get("grips") or []) if g in self.p.grip_classes]

    def _clip_def(self, spec: dict) -> dict:
        return self.p.clip_def(spec["animation_set"], spec["clip"], next(iter(self._grips(self.character(spec["character_id"]))), None))

    def _instantiate(self, cid: str) -> None:
        """Expand the character's template into one spec per (clip, direction) cell."""
        ch = self.character(cid)
        aset = ch["bible"].get("animation_set")
        have = {(s["clip"], s["direction"]) for s in self.db.all("SELECT clip, direction FROM specs WHERE character_id = ?", cid)}
        for slot in self._slots(aset, self._grips(ch)):
            if (slot["clip"], slot["direction"]) not in have:
                self.db.insert("specs", character_id=cid, animation_set=aset, clip=slot["clip"], direction=slot["direction"], from_template=1)

    def _write_character_file(self, cid: str) -> None:
        ch = self.character(cid)
        self.p.characters_dir.mkdir(parents=True, exist_ok=True)
        (self.p.characters_dir / f"{cid}.json").write_text(json.dumps(ch["bible"], indent=2, ensure_ascii=False), encoding="utf-8")

    def create_character(self, cid: str, name: str, template: str, idea: str = "") -> dict:
        import re

        if not re.fullmatch(r"[a-z0-9_]+", cid):
            raise ValueError("character id must be lowercase letters, digits or underscores")
        if self.db.one("SELECT id FROM characters WHERE id = ?", cid):
            raise ValueError(f"character {cid!r} already exists")
        t = self.p.cfg.get("asset_templates", {}).get(template)
        if not t:
            raise ValueError(f"unknown asset template {template!r}")
        bible = {"id": cid, "name": name, "template": template, "asset_class": t["asset_class"],
                 "animation_set": t["animation_set"], "idea": idea, "description": "", "key_features": [], "forbidden": []}
        self.upsert_character(bible)
        self._write_character_file(cid)
        return self.character_detail(cid)

    def split_roster(self, text: str) -> list[dict]:
        """Agent splits a whole setting document into per-character proposals (nothing is created yet)."""
        import re

        if not text.strip():
            raise ValueError("the document is empty")
        templates = self.p.cfg.get("asset_templates", {})
        taken = {r["id"] for r in self.db.all("SELECT id FROM characters UNION SELECT id FROM roster")}
        out = []
        for c in agent.split_roster(self.p, text.strip(), templates, world=self._world()):
            base = re.sub(r"[^a-z0-9_]+", "_", (c.get("id") or "").lower()).strip("_") or f"char_{len(out) + 1}"
            cid, n = base, 2
            while cid in taken:
                cid, n = f"{base}_{n}", n + 1
            taken.add(cid)
            out.append({**c, "id": cid, "template": c["template"] if c.get("template") in templates else next(iter(templates))})
        return out

    def create_characters(self, items: list[dict], confirm: bool = False) -> dict:
        """Create roster entries as characters with their full design spec (draft unless `confirm`)."""
        created, errors = [], []
        for it in items:
            try:
                self.reserved(it["id"])  # only what the roster has reserved can be built
                self.create_character(it["id"], it["name"], it["template"], it.get("idea", ""))
                self.db.update("roster", it["id"], character_id=it["id"])
                self.update_bible(it["id"], {k: v for k, v in it.items() if k in BIBLE_FIELDS and k not in ("name", "idea")}, confirm)
                created.append(it["id"])
            except (ValueError, KeyError) as e:
                errors.append({"id": it.get("id"), "error": str(e)})
        return {"created": created, "errors": errors}

    def update_bible(self, cid: str, fields: dict, confirm: bool = False) -> dict:
        ch = self.character(cid)
        bible = {**ch["bible"], **{k: v for k, v in fields.items() if k in BIBLE_FIELDS}}
        bad = [g for g in bible.get("grips") or [] if g not in self.p.grip_classes]
        if bad:
            raise ValueError(f"unknown grip class {', '.join(bad)} (known: {', '.join(self.p.grip_classes)})")
        self.db.update("characters", cid, bible=bible, name=bible["name"],
                       bible_status="confirmed" if confirm else ch["bible_status"])
        self._write_character_file(cid)
        if "grips" in fields:   # a grip class added: its cells; one taken away keeps its drawn cells, only hidden (§165)
            self._instantiate(cid)
        return self.character_detail(cid)

    def _cell(self, spec: dict, anchor_id: int | None) -> dict:
        sid = spec["id"]
        cands = self.db.all("SELECT id, status, report, play_order, play_ms FROM candidates WHERE spec_id = ? ORDER BY id", sid)
        gens = self.db.one("SELECT COUNT(*) n FROM generations WHERE spec_id = ? AND status IN ('queued','running')", sid)["n"]
        approved = next((c for c in cands if c["status"] == "approved"), None)
        # once a cell has its pick, the other pending draws are spares (still listed on the spec page), not review work
        reviewable = [] if approved else [c for c in cands if c["status"] == "pending" and c["report"] and "overall" in c["report"]]
        rank = {"pass": 0, "warn": 1, "fail": 2}
        reviewable.sort(key=lambda c: (rank.get(c["report"]["overall"], 3), c["report"]["order"]["mean_step"]))
        if approved:
            status = "approved"
        elif gens or any(c["report"] is None for c in cands):
            status = "drawing"
        elif reviewable:
            status = "review"
        elif any(c["status"] in ("rejected", "error") for c in cands):
            status = "rework"
        else:
            status = "empty"
        show = approved or (reviewable[0] if reviewable else None)
        cd = self._clip_def(spec)
        return {
            "spec_id": sid, "clip": spec["clip"], "direction": spec["direction"], "status": status,
            "start": cd.get("start", "view"), "still": bool(cd.get("pose_still")),   # what it is drawn from; a still is drawn, never a video (§156)
            "pending_draws": gens, "to_review": len(reviewable),
            "rejected": sum(c["status"] == "rejected" for c in cands), "candidates": len(cands),
            # its timing too (the clip's frame time, or the durations set by hand), so the tile plays at the candidate's speed
            "show_candidate": show and {"id": show["id"], "play_order": show["play_order"], "play_ms": show["play_ms"],
                                        "ms": cd["ms"],
                                        "frames": len((show["report"] or {}).get("conversion", {}).get("native_sizes", []))},
            "is_anchor": bool(approved and anchor_id and approved["id"] == anchor_id),
        }

    def character_detail(self, cid: str) -> dict:
        ch = self.character(cid)
        specs = self.db.all("SELECT * FROM specs WHERE character_id = ? ORDER BY id", cid)
        aset = ch["bible"].get("animation_set")
        grips = self._grips(ch)
        labels = {s["clip"]: s["label"] for s in self._slots(aset, grips)}
        rank = {k: i for i, k in enumerate(labels)}   # the animation set's order: a clip added later (the stance, §156) sits where the set puts it
        # the cells of a grip class taken off the character stay in the store (their draws are kept) but are not shown (§165)
        specs = [s for s in specs if s["clip"] in rank or "@" not in s["clip"]]
        cells = [self._cell(s, ch["anchor_candidate_id"]) for s in sorted(specs, key=lambda s: rank.get(s["clip"], len(rank)))]
        per_grip = [c["clip"] for c in self.p.cfg["animation_sets"].get(aset, []) if c.get("per_grip")]
        for c in cells:   # which grip class a cell belongs to: the plain per-grip clips are the primary's
            base, _, g = c["clip"].partition("@")
            c["grip"] = g or (grips[0] if grips and base in per_grip else None)
        t = self.p.cfg.get("asset_templates", {}).get(ch["template"] or "", {})
        anchor = t.get("identity_anchor")
        typical = self._typical_s("sheets")
        sheets = [{**{k: s[k] for k in ("id", "status", "pick", "error", "created_at")}, "origin": self._origin(s["run_dir"], s["meta"]),
                   "progress": self._progress(s, typical)}
                  for s in self.db.all("SELECT * FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        src = self.db.one("SELECT idea, source FROM roster WHERE character_id = ?", cid)
        for c in cells:
            c["ready"] = self.cell_ready({**ch, "cells": cells}, c)
        # one draw makes all four views, so the view cells share their draws in flight (counted once in the progress)
        views = [c for c in cells if c["clip"] == "view"]
        view_draws = sum(c["pending_draws"] for c in views)
        for c in views:
            c["pending_draws"] = view_draws
            if view_draws and c["status"] != "approved":
                c["status"] = "drawing"
        return {
            **ch, "sheets": sheets, "roster_source": src, "cells": cells, "clip_labels": labels, "template_label": t.get("label"),
            "grips": grips, "per_grip": per_grip,
            "grip_classes": [{"id": k, "label": v.get("label", k), "clips": self.p.grip_clips(aset, k)} for k, v in self.p.grip_classes.items()],
            "draws_per_cell": t.get("draws_per_cell", 4), "anchor_slot": anchor,
            "progress": {"approved": sum(c["status"] == "approved" for c in cells), "total": len(cells),
                         "review": sum(c["to_review"] for c in cells),
                         "drawing": sum(c["pending_draws"] for c in cells if c["clip"] != "view") + view_draws},
        }

    def list_characters(self) -> list[dict]:
        out = []
        for ch in self.db.all("SELECT id FROM characters ORDER BY created_at, id"):
            d = self.character_detail(ch["id"])
            # overview thumbnail: the anchor clip, else the first approved cell, else the first cell with a draw to review
            shown = [c for c in d["cells"] if c["show_candidate"]]
            pick = next((c for c in shown if c["status"] == "approved"), shown[0] if shown else None)
            thumb = d["anchor_candidate_id"] or (pick and pick["show_candidate"]["id"])
            out.append({**{k: d[k] for k in ("id", "name", "template", "template_label", "asset_class", "bible_status", "progress", "anchor_candidate_id", "sheet_id")},
                        "thumb_candidate_id": thumb, "category": asset_category(d["asset_class"], d["bible"])})
        return out

    def cell_ready(self, d: dict, cell: dict) -> bool:
        """The order of work: views and props need the approved design sheet, motions need the approved view of their direction."""
        if cell["clip"] == "view" or self.p.cls(d["asset_class"]).get("static"):
            return d["sheet_id"] is not None
        # a motion needs the picture it is drawn from: the adopted flat view of its direction (§77: HD-2D sprites are drawn eye-level),
        # or for a battle clip the adopted stance of its direction (§156)
        views = [c for c in d["cells"] if c["clip"] == cell.get("start", "view")]
        return not views or any(c["direction"] == cell["direction"] and c["status"] == "approved" for c in views)

    def set_anchor(self, cid: str, candidate_id: int) -> dict:
        """The approved identity-anchor pick of this character (§21.2 ③)."""
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        if spec["character_id"] != cid:
            raise ValueError("candidate belongs to another character")
        if cand["status"] != "approved":
            self.approve(candidate_id)
        self.db.update("characters", cid, anchor_candidate_id=candidate_id)
        self._anchor_ref(cid, rebuild=True)
        return self.character_detail(cid)

    # --- identity anchor: later draws attach it, conversion locks its palette, G7 compares against it ------------------
    def _anchor(self, cid: str) -> dict | None:
        aid = self.character(cid)["anchor_candidate_id"]
        cand = aid and self.db.one("SELECT * FROM candidates WHERE id = ?", aid)
        return cand if cand and cand.get("conv_dir") and Path(cand["conv_dir"], "frames").is_dir() else None

    def _identity(self, cid: str) -> dict | None:
        a = self._anchor(cid)
        if not a:
            return None
        key = (a["id"], a["conv_dir"])
        if _identity_cache.get(cid, (None,))[0] != key:
            _identity_cache[cid] = (key, identity_from_frames(self._frames(a)))
        return _identity_cache[cid][1]

    def _anchor_ref(self, cid: str, rebuild: bool = False) -> Path | None:
        """The anchor clip as a reference image: its frames side by side on the chroma background, scaled up 4x so the
        model sees the pixel clusters (the design sheet shows the character, this shows how it is drawn in pixels)."""
        a = self._anchor(cid)
        if not a:
            return None
        out = self.p.approved_dir / cid / "anchor_ref.png"
        if rebuild or not out.is_file():
            frames = self._frames(a)
            h, w = frames[0].shape[:2]
            img = Image.new("RGBA", (w * len(frames) + 8 * (len(frames) + 1), h + 16), (*self.p.chroma_rgb(), 255))
            for i, f in enumerate(frames):
                img.alpha_composite(Image.fromarray(f, "RGBA"), (8 + i * (w + 8), 8))
            out.parent.mkdir(parents=True, exist_ok=True)
            img.convert("RGB").resize((img.width * 4, img.height * 4), Image.NEAREST).save(out)
        return out

    def _row_guide(self, cd: dict, direction: str, r: int) -> Path | None:
        """One row of the pose-guide sheet (cut beside it), for a motion drawn row by row."""
        full = self._guide_for(cd, direction)
        if not full:
            return None
        rows = self.p.sheet_layout(cd["frames"])[1]
        out = full.with_name(f"{full.stem}_row{r}.png")
        if not out.is_file() or out.stat().st_mtime < full.stat().st_mtime:
            im = Image.open(full)
            h = im.height // rows
            im.crop((0, r * h, im.width, (r + 1) * h)).save(out)
        return out

    def _refs(self, spec: dict, no_guide: bool = False, row: int | None = None) -> list[Path]:
        # the four views are redrawn from the design sheet; a motion gets only the approved view of its own direction (the sheet when the
        # template has no views) and the pose guide of the motion
        view = None if spec["clip_def"].get("view") else self._view_ref(spec["character_id"], spec["direction"], spec["clip_def"].get("start", "view"))
        refs = [r for r in (view or self._sheet_ref(spec["character_id"]),) if r]
        if row is not None and spec["clip_def"].get("pose_guide") and not no_guide:
            refs.append(self._row_guide(spec["clip_def"], spec["direction"], row))
        elif spec["clip_def"].get("pose_guide") and not no_guide:   # the pose guide is always the last image (the prompt says so)
            from .imaging.poseguide import guide_path

            cols, rows = self.p.sheet_layout(spec["clip_def"]["frames"])
            refs.append(guide_path(self.p.root, spec["clip_def"]["pose_guide"], spec["direction"], tuple(self.p.gen["canvas"]), cols, rows,
                                   spec["clip_def"]["frames"]))
        return refs

    def pose_guide_file(self, spec_id: int) -> Path | None:
        """The pose-guide sheet a motion draw is given (its frame sequence), or None for a clip without one."""
        spec = self.spec(spec_id)
        return self._guide_for(spec["clip_def"], spec["direction"])

    def _guide_for(self, cd: dict, direction: str) -> Path | None:
        if not cd.get("pose_guide"):
            return None
        from .imaging.poseguide import guide_path

        cols, rows = self.p.sheet_layout(cd["frames"])
        return guide_path(self.p.root, cd["pose_guide"], direction, tuple(self.p.gen["canvas"]), cols, rows, cd["frames"])

    def _view_ref(self, cid: str, direction: str, clip: str = "view") -> Path | None:
        """The approved still of one view (or of another single still, e.g. the battle stance, §156) as a reference image: enlarged 4x
        on the chroma background so the model sees the pixel blocks."""
        row = self.db.one("SELECT c.conv_dir FROM candidates c JOIN specs s ON s.id = c.spec_id "
                          "WHERE s.character_id = ? AND s.clip = ? AND s.direction = ? AND c.status = 'approved'", cid, clip, direction)
        src = row and Path(row["conv_dir"], "frames", "01.png")
        if not src or not src.is_file():
            return None
        out = self.p.approved_dir / cid / f"{clip}_{direction}_ref.png"
        if not out.is_file() or out.stat().st_mtime < src.stat().st_mtime:
            f = Image.open(src).convert("RGBA")
            img = Image.new("RGBA", (f.width + 16, f.height + 16), (*self.p.chroma_rgb(), 255))
            img.alpha_composite(f, (8, 8))
            out.parent.mkdir(parents=True, exist_ok=True)
            img.convert("RGB").resize((img.width * 4, img.height * 4), Image.NEAREST).save(out)
        return out

    # --- character design sheets (§23) -----------------------------------------------------------
    def _look_skip(self, ch: dict) -> set[str] | None:
        """Which look parameters a draw leaves out: None = all of them (the parameters describe a person, so a creature or a
        prop is not given a sex, hair or a sword), otherwise the ones the world text already pins down."""
        if not str(ch["asset_class"]).startswith("humanoid"):
            return None
        src = self.db.one("SELECT idea, source FROM roster WHERE character_id = ?", ch["id"]) or {}
        return pinned_looks(f"{src.get('idea') or ''} {src.get('source') or ''}")

    def _sheet_engine(self, engine: str) -> str:
        if engine not in generation.ENGINES:
            raise ValueError(f"unknown engine {engine}")
        if engine == "codex" and not fakegen.enabled():
            generation.quota_guard()
        return engine

    def preview_sheet_prompt(self, cid: str) -> dict:
        """The text a fresh design-sheet draw would send now: only the look parameters the user locked are in it; the rest are
        rolled at draw time, so the preview leaves them out (`random` counts them)."""
        ch = self.character(cid)
        look = ch["bible"].get("look") or {}
        typed = (ch["bible"].get("sheet_prompt") or "").strip()
        skip = self._look_skip(ch)
        parts = {} if typed or skip is None else {k: v for k, v in roll_variation(random.Random(), [], look, skip).items() if k in look}
        src = self.db.one("SELECT idea, source FROM roster WHERE character_id = ?", cid) or {}
        prompt = compile_sheet_prompt(self.p, ch, src.get("source") or src.get("idea") or "", variation_text(parts))
        return {"prompt": prompt, "random": 0 if typed or skip is None else len([k for k in LOOK_KEYS if k not in look and k not in skip])}

    def draw_sheets(self, cid: str, n: int, engine: str = "codex") -> list[int]:
        """Queue n design-sheet draws for the character (one image each; pick the best, it becomes the reference)."""
        engine = self._sheet_engine(engine)
        ch = self.character(cid)
        # The look is rolled here, one draw after the other, so a batch avoids repeats within itself: the draws run in parallel
        # and none of them has saved its result yet when the next one starts.
        look = ch["bible"].get("look") or {}
        typed = (ch["bible"].get("sheet_prompt") or "").strip()   # a hand-typed positive prompt is the user's own wording: roll nothing
        skip = self._look_skip(ch)
        history = [(r["meta"] or {}).get("variation_parts") or {} for r in self.db.all(
            "SELECT meta FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        ids = []
        for _ in range(n):
            parts = {} if typed or skip is None else roll_variation(random.Random(), history, look, skip)
            history.append(parts)
            ids.append(self.db.insert("sheets", character_id=cid, status="queued", meta={
                "variation_parts": parts, "variation_locked": [k for k in parts if k in look], "engine": engine}))
        for sid in ids:
            _jobs.put((self.p.id, "sheet", sid))
        _ensure_worker()
        return ids

    def draw_sheet_variants(self, cid: str, sid: int, n: int, reroll: list[str] | None = None, engine: str = "codex") -> list[int]:
        """Queue n text-only draws that keep the look of sheet `sid` (every parameter it used is locked) except the `reroll` ones.
        Nothing of the old picture is attached: each draw is a fresh session, so there is no repaint and no context carried over."""
        engine = self._sheet_engine(engine)
        s = self.sheet(sid)
        if s["character_id"] != cid:
            raise ValueError("sheet belongs to another character")
        parts = (s["meta"] or {}).get("variation_parts") or {}
        locked = {k: v for k, v in parts.items() if k not in (reroll or [])}
        history = [(r["meta"] or {}).get("variation_parts") or {} for r in self.db.all("SELECT meta FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        ids = []
        for _ in range(n):
            new = roll_variation(random.Random(), history, locked, self._look_skip(self.character(cid))) if parts else {}
            history.append(new)
            ids.append(self.db.insert("sheets", character_id=cid, status="queued", meta={
                "variation_parts": new, "variation_locked": list(locked), "variant_of": sid, "engine": engine}))
        for i in ids:
            _jobs.put((self.p.id, "sheet", i))
        _ensure_worker()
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
        ids = [self.db.insert("sheets", character_id=cid, status="queued", meta={
            "edit_of": sid, "edit_change": change.strip(), "variation_parts": (s["meta"] or {}).get("variation_parts") or {}, "engine": engine}) for _ in range(n)]
        for i in ids:
            _jobs.put((self.p.id, "sheet", i))
        _ensure_worker()
        return ids

    def run_sheet(self, sid: int) -> None:
        row = self.db.one("SELECT * FROM sheets WHERE id = ?", sid)
        ch = self.character(row["character_id"])
        run_dir = self.p.runs_dir / f"sheet_{sid:05d}"
        self.db.update("sheets", sid, status="running", run_dir=str(run_dir), meta={**(row["meta"] or {}), "started_at": time.time()})
        try:
            src = self.db.one("SELECT idea, source FROM roster WHERE character_id = ?", ch["id"]) or {}
            parts = (row["meta"] or {}).get("variation_parts") or {}   # rolled when the draw was queued
            variation = variation_text(parts)
            rmeta = row["meta"] or {}
            refs: list[Path] = []
            if rmeta.get("edit_of"):   # one change to an approved picture, drawn in a fresh session
                parent = self.sheet(rmeta["edit_of"])["raw_path"]
                refs = [Path(parent)]
                variation = ""
                prompt = compile_sheet_edit_prompt(self.p, rmeta["edit_change"])
            else:
                prompt = compile_sheet_prompt(self.p, ch, src.get("source") or src.get("idea") or "", variation)
            if fakegen.enabled():
                meta = fakegen.generate_sheet(prompt, run_dir)
            else:
                meta = generation.generate(prompt, refs, run_dir, self.p.gen["timeout_s"], REPO_ROOT, engine=rmeta.get("engine") or "codex")
        except Exception as e:
            self.db.update("sheets", sid, status="failed", error=str(e))
            return
        meta["variation"], meta["variation_parts"] = variation, parts
        meta["variation_locked"] = (row["meta"] or {}).get("variation_locked") or []
        for k in ("edit_of", "edit_change", "variant_of"):
            if (row["meta"] or {}).get(k) is not None:
                meta[k] = row["meta"][k]
        raw = (meta["images"] or [None])[0]
        if meta["status"] == "done" and raw:   # §59: measure the four views, even them out to one size on one baseline
            try:
                report, norm = check_sheet(Image.open(raw), self.p.chroma_rgb())
                meta["check"] = report
                if norm is not None:
                    dst = Path(raw).with_name("sheet_norm.png")
                    norm.save(dst)
                    meta["raw_image"], raw = raw, str(dst)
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
        """The character's reference design sheet: later animation draws attach this image."""
        s = self.sheet(sid)
        if s["character_id"] != cid or not s["raw_path"]:
            raise ValueError("sheet has no image or belongs to another character")
        self.db.update("sheets", sid, pick="approved")
        for other in self.db.all("SELECT id FROM sheets WHERE character_id = ? AND pick = 'approved' AND id != ?", cid, sid):
            self.db.update("sheets", other["id"], pick="pending")
        dst = self.p.approved_dir / cid / "design_sheet.png"
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy(s["raw_path"], dst)
        self.db.update("characters", cid, sheet_id=sid)
        return self.character_detail(cid)

    # --- deleting what was rejected (permanent: the rows and the files only they own) ---------------
    def _inside(self, path: str | Path | None) -> Path | None:
        """The path when it lies inside the project folder (nothing else is ever deleted), else None."""
        if not path:
            return None
        p, root = Path(path).resolve(), self.p.root.resolve()
        return p if root in p.parents else None

    def _drop_candidate(self, cand: dict) -> None:
        conv = self._inside(cand.get("conv_dir"))
        if conv and conv.is_dir():
            shutil.rmtree(conv, ignore_errors=True)
        raw = self._inside(cand.get("raw_path"))
        shared = self.db.one("SELECT count(*) AS n FROM candidates WHERE raw_path = ? AND id != ?", cand["raw_path"], cand["id"])["n"]
        if raw and raw.is_file() and not shared:   # the cut image goes only when no other candidate was made from the same file
            raw.unlink(missing_ok=True)
        with self.db.conn() as c:
            c.execute("DELETE FROM assets WHERE candidate_id = ?", (cand["id"],))
            c.execute("DELETE FROM candidates WHERE id = ?", (cand["id"],))

    def delete_candidate(self, cid: int) -> dict:
        cand = self.candidate(cid)
        if cand["status"] != "rejected":
            raise ValueError("only a rejected candidate can be deleted")
        self._drop_candidate(cand)
        return {"deleted": [cid]}

    def _drop_sheet(self, sheet: dict) -> None:
        run = self._inside(sheet.get("run_dir"))
        if run and run.is_dir():
            shutil.rmtree(run, ignore_errors=True)
        with self.db.conn() as c:
            c.execute("DELETE FROM sheets WHERE id = ?", (sheet["id"],))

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

    def reject_sheet(self, cid: str, sid: int) -> dict:
        self.sheet(sid)
        self.db.update("sheets", sid, pick="rejected")
        if self.character(cid)["sheet_id"] == sid:
            self.db.update("characters", cid, sheet_id=None)
            (self.p.approved_dir / cid / "design_sheet.png").unlink(missing_ok=True)
        return self.character_detail(cid)

    def _sheet_ref(self, cid: str) -> Path | None:
        sid = self.character(cid)["sheet_id"]
        raw = sid and self.sheet(sid)["raw_path"]
        return Path(raw) if raw and Path(raw).is_file() else None

    def review_queue(self) -> list[dict]:
        """Every converted, pending candidate of a cell that has no approved pick yet, across characters, best first per cell."""
        rows = self.db.all(
            "SELECT c.id, c.spec_id, c.generation_id, c.report, c.play_order, c.play_ms, c.edits, c.created_at, s.character_id, s.clip, s.direction, ch.name AS character_name "
            "FROM candidates c JOIN specs s ON s.id = c.spec_id JOIN characters ch ON ch.id = s.character_id "
            "WHERE c.status = 'pending' AND c.report IS NOT NULL "
            "AND NOT EXISTS (SELECT 1 FROM candidates a WHERE a.spec_id = c.spec_id AND a.status = 'approved') "
            "ORDER BY s.character_id, s.id, c.id")
        rows = [r for r in rows if "overall" in (r["report"] or {})]
        labels: dict[str, dict] = {}
        for r in rows:
            ch = labels.get(r["character_id"])
            if ch is None:
                who = self.character(r["character_id"])
                ch = labels[r["character_id"]] = {s["clip"]: s["label"] for s in self._slots(who["bible"].get("animation_set"), self._grips(who))}
            r["clip_label"] = ch.get(r["clip"], r["clip"])
        cache: dict = {}
        for r in rows:
            r["origin"] = self._gen_origin(r["generation_id"], cache)
        rank = {"pass": 0, "warn": 1, "fail": 2}
        rows.sort(key=lambda r: (r["character_id"], r["spec_id"], rank.get(r["report"]["overall"], 3), (r["report"].get("order") or {}).get("mean_step", 99)))
        return rows

    def character(self, cid: str) -> dict:
        c = self.db.one("SELECT * FROM characters WHERE id = ?", cid)
        if not c:
            raise KeyError(f"unknown character {cid!r}")
        return c

    # --- specs -------------------------------------------------------------------------
    def create_spec(self, character_id: str, clip: str, direction: str) -> dict:
        ch = self.character(character_id)
        aset = ch["bible"].get("animation_set")
        cdef = self.p.clip_def(aset, clip)
        if direction not in cdef["directions"]:
            raise ValueError(f"{clip!r} is not generated for direction {direction!r} ({cdef['directions']})")
        sid = self.db.insert("specs", character_id=character_id, animation_set=aset, clip=clip, direction=direction)
        return self.spec(sid)

    def spec(self, sid: int, no_guide: bool = False, row: int | None = None) -> dict:
        s = self.db.one("SELECT * FROM specs WHERE id = ?", sid)
        if not s:
            raise KeyError(f"unknown spec {sid}")
        s["clip_def"] = self._clip_def(s)
        guide = self._guide_for(s["clip_def"], s["direction"])   # its file version goes into the image URL: a redrawn guide is never shown from cache
        s["pose_guide_rev"] = int(guide.stat().st_mtime) if guide else None
        reasons = [r for row in self.db.all("SELECT reject_reasons FROM candidates WHERE spec_id = ? AND status = 'rejected'", sid)
                   for r in (row["reject_reasons"] or [])]
        s["rework_hints"] = rework_hints(reasons)
        s["prompt"] = compile_prompt(**self._prompt_args(s, no_guide, row))
        return s

    def _prompt_args(self, s: dict, no_guide: bool = False, row: int | None = None) -> dict:
        """What the prompt of one spec is built from: the draw and the prompt book (§136) use the same arguments."""
        ch = self.character(s["character_id"])
        cls = self.p.cls(ch["asset_class"])
        guide = str(s["clip_def"].get("pose_guide") or "")
        return dict(project=self.p, character=ch, clip=s["clip_def"], direction=s["direction"], avoid=s["rework_hints"],
                    reference=self._sheet_ref(s["character_id"]) is not None,
                    static=bool(cls.get("static")), block_px=cls.get("block_hint_px", 6), view=cls.get("view"),
                    pose_guide=bool(guide) and not no_guide, pose_legs=guide.endswith("_legs"), pose_sides=guide.endswith(("_limbs", "_body")),
                    pose_steps=None if no_guide or row is not None else self._pose_steps(s["clip_def"]),
                    row=None if row is None else (row, 0))

    # --- the prompt book (§136): every prompt a character's draws send, with the pictures attached, read in Chinese ---------------
    def prompt_book(self, cid: str) -> list[dict]:
        """The prompts this character's draws can send: the design sheet, every cell it has, the video of every motion cell, and the
        one-change edits."""
        ch = self.character(cid)
        static = bool(self.p.cls(ch["asset_class"]).get("static"))
        out = [{"key": "sheet", "group": "设计稿", "label": "设计稿"}, {"key": "sheet_edit", "group": "设计稿", "label": "设计稿 · 改一处"}]
        dirs = {"s": "正面", "n": "背面", "e": "右侧", "w": "左侧"}
        seen_view = False
        for sp in self.db.all("SELECT * FROM specs WHERE character_id = ? ORDER BY id", cid):
            cd = self._clip_def(sp)
            if cd.get("view"):
                if not seen_view:   # one prompt draws all four views
                    out.append({"key": f"spec:{sp['id']}", "group": "四面", "label": "四面（一次画四个朝向）"})
                    seen_view = True
                continue
            label = f"{cd.get('label') or sp['clip']} · {dirs.get(sp['direction'], sp['direction'])}"
            out.append({"key": f"spec:{sp['id']}", "group": "单张" if static else "动作", "label": label})
            if not static and not cd.get("pose_still"):
                out.append({"key": f"video:{sp['id']}", "group": "视频", "label": f"{label} · 视频"})
        if seen_view:
            out.append({"key": "edit_view", "group": "改一处", "label": "单张 · 改一处"})
        if any(o["group"] == "动作" for o in out):
            out.append({"key": "edit_motion", "group": "改一处", "label": "动作帧表 · 改一处"})
        return out

    def prompt_preview(self, cid: str, key: str, no_guide: bool = False) -> dict:
        """One entry of the prompt book: its parts (English sent, Chinese reading, source), the full text, and the pictures in the
        order they are attached, each with what it is for."""
        from .prompts import build_candidate_edit, build_prompt, build_sheet, build_sheet_edit, build_video, explain, text

        ch = self.character(cid)
        refs: list[dict] = []
        note = ""
        sheet = self._sheet_ref(cid)

        def ref(path: Path | None, role: str, missing: str = "") -> None:
            refs.append({"path": str(path) if path else None, "role": role, "missing": None if path else missing})

        if key == "sheet":
            look = ch["bible"].get("look") or {}
            typed = (ch["bible"].get("sheet_prompt") or "").strip()
            skip = self._look_skip(ch)
            parts = {} if typed or skip is None else {k: v for k, v in roll_variation(random.Random(), [], look, skip).items() if k in look}
            src = self.db.one("SELECT idea, source FROM roster WHERE character_id = ?", cid) or {}
            segs = build_sheet(self.p, ch, src.get("source") or src.get("idea") or "", variation_text(parts))
            rolled = 0 if typed or skip is None else len([k for k in LOOK_KEYS if k not in look and k not in skip])
            note = "设计稿还没有参考图，是唯一描述长相的提示词。" + (f"另有 {rolled} 项外观没锁定，每次抽卡随机加进「角色」那段，这里看不到。" if rolled else "")
        elif key == "sheet_edit":
            segs = build_sheet_edit(self.p, "（你在「改一处」里写的话）")
            ref(sheet, "要改的设计稿（已采用）：照它原样重画，只改一处", "还没有采用的设计稿")
        elif key in ("edit_view", "edit_motion"):
            segs = build_candidate_edit(self.p, "（你在「改一处」里写的话）", "e" if key == "edit_view" else None)
            ref(None, "被改的那张图（单张放大 4 倍铺在底色上；动作是原帧表）", "审核时对某一张点「改一处」才有")
            if key == "edit_view":
                ref(sheet, "设计稿：改动涉及的细节以它为准", "还没有采用的设计稿")
                note = "这里按右侧单张示例；实际朝向跟着被改的那张走。"
        else:
            kind, sid = key.split(":")
            s = self.spec(int(sid), no_guide=no_guide)
            if kind == "video":
                segs = build_video(self.p, s["direction"], s["clip"], None, s["clip_def"])
                st = s["clip_def"].get("start", "view")
                ref(self._view_ref(cid, s["direction"], st), "视频首帧：这一面已采用的" + ("单张" if st == "view" else "战斗姿势") + "（放大 4 倍铺在底色上）——长相的唯一来源",
                    "这一面还没有采用的" + ("单张" if st == "view" else "战斗姿势") + "，不能出视频")
                note = "发给 Google Flow（Omni 1.1 Flash，4 秒），整段是一句话，没有给 Agent 的指令。"
            else:
                segs = build_prompt(**self._prompt_args(s, no_guide))
                sent = self._refs(s, no_guide)   # exactly what the draw attaches; only the captions are added here
                if not sent:
                    ref(None, "长相来源", "还没有采用的设计稿")
                for path in sent:
                    if path == sheet:
                        ref(path, "设计稿——四面的长相全部照它" if s["clip_def"].get("view") else "设计稿（这一面还没采用单张，先用设计稿）——长相来源")
                    elif path == self._view_ref(cid, s["direction"]):
                        ref(path, "这一面已采用的单张（放大 4 倍铺在底色上）——长相的唯一来源")
                    elif s["clip_def"].get("start") and path == self._view_ref(cid, s["direction"], s["clip_def"]["start"]):
                        ref(path, "这一面已采用的战斗姿势（放大 4 倍铺在底色上）——长相和起始姿势的来源")
                    else:
                        ref(path, "姿势引导图（永远是最后一张）——只管姿势，不管长相")
        sent = " ".join(x.en for x in segs if x.en) if key.startswith("video:") else text(segs)
        return {"key": key, "segments": explain(segs), "prompt": sent, "refs": refs, "note": note}

    def prompt_book_file(self, path: str) -> Path:
        """A picture of the prompt book, only from inside this project."""
        f = Path(path).resolve()
        if not f.is_relative_to(self.p.root.resolve()) or not f.is_file():
            raise KeyError("no such picture in this project")
        return f

    def list_specs(self) -> list[dict]:
        rows = self.db.all("SELECT * FROM specs ORDER BY id")
        for r in rows:
            r["counts"] = {x["status"]: x["n"] for x in self.db.all(
                "SELECT status, COUNT(*) n FROM candidates WHERE spec_id = ? GROUP BY status", r["id"])}
        return rows

    # --- gacha -------------------------------------------------------------------------
    def draw(self, spec_id: int, n: int, engine: str = "codex", no_guide: bool = False) -> list[int]:
        s = self.spec(spec_id)
        if engine == "codex" and not fakegen.enabled():
            generation.quota_guard()
        ch = self.character(s["character_id"])
        if (s["clip_def"].get("view") or self.p.cls(ch["asset_class"]).get("static")) and not ch["sheet_id"]:
            raise ValueError("pick the design sheet first: views and props are redrawn from it")
        if engine not in generation.ENGINES:
            raise ValueError(f"unknown engine {engine}")
        if s["clip_def"].get("view"):   # the draws of the four-view set all hang on its first view
            spec_id = self._view_specs(ch["id"]).get(VIEW_ORDER[0], s)["id"]
        rows = self.p.sheet_layout(s["clip_def"]["frames"])[1]
        if s["clip_def"].get("by_row") and rows > 1 and not s["clip_def"].get("view"):   # §101: one draw per row, stitched when all are in
            ids = []
            for _ in range(n):
                group = uuid.uuid4().hex[:8]
                ids += [self.db.insert("generations", spec_id=spec_id, status="queued", engine=engine,
                                       meta={"group": group, "row": r, "rows": rows, **({"no_guide": True} if no_guide else {})}) for r in range(rows)]
        else:
            ids = [self.db.insert("generations", spec_id=spec_id, status="queued", engine=engine, **({"meta": {"no_guide": True}} if no_guide else {}))
                   for _ in range(n)]
        for gid in ids:
            _jobs.put((self.p.id, "gen", gid))
        _ensure_worker()
        return ids

    def draw_candidate_edits(self, candidate_id: int, change: str, n: int, engine: str = "codex") -> list[int]:
        """Queue n edits of one picture (a view cut or a motion sheet): that picture is the reference, plus one change sentence."""
        if not (change or "").strip():
            raise ValueError("say what to change")
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        if spec["clip_def"].get("view"):   # the cut, enlarged on the chroma background so the model sees the pixel blocks
            ref = self._view_cut_ref(cand)
        else:
            ref = Path(cand["raw_path"])
        if not ref or not ref.is_file():
            raise ValueError("that picture has no image")
        if engine == "codex" and not fakegen.enabled():
            generation.quota_guard()
        ids = [self.db.insert("generations", spec_id=spec["id"], status="queued", engine=engine,
                              meta={"edit_change": change.strip(), "edit_raw": str(ref), "edit_of": candidate_id}) for _ in range(n)]
        for gid in ids:
            _jobs.put((self.p.id, "gen", gid))
        _ensure_worker()
        return ids

    # --- the video route (§116) ---------------------------------------------------------------------------------------
    def draw_video(self, spec_id: int, n: int = 1, ref_video: str | None = None) -> list[int]:
        """Queue n video jobs for a motion cell: Flow makes a walk video from the character's approved view, the video becomes a
        real-pixel frame loop, and that loop is a candidate like any drawn one. Each job costs Flow points."""
        s = self.spec(spec_id)
        if s["clip_def"].get("view") or s["clip_def"].get("pose_still"):
            raise ValueError("single stills are drawn, not made from a video")
        start = s["clip_def"].get("start", "view")
        if not self._view_ref(s["character_id"], s["direction"], start):
            raise ValueError(f"adopt the {s['direction']} {start} first: the video starts from it")
        ids = [self.db.insert("generations", spec_id=spec_id, status="queued", engine="video",
                              meta={"kind": "video", "stage": "queue", "stage_log": [["queue", time.time()]], "ref_video": ref_video or videojob.DEFAULT_REF})
               for _ in range(n)]
        for gid in ids:
            _video_jobs.put((self.p.id, "gen", gid))
        _ensure_worker()
        return ids

    def _vstage(self, gen_id: int, key: str, pct: int | None = None) -> None:
        g = self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)
        m = g["meta"] or {}
        log = m.get("stage_log") or []
        if m.get("stage") != key or not log:
            log = [*log, [key, time.time()]]
        self.db.update("generations", gen_id, meta={**m, "stage": key, "stage_pct": pct, "stage_log": log})

    def _video_cut(self, spec: dict) -> dict:
        """How a motion video is cut into frames (§139): a loop clip by its cycle, a gait (walk, run) from a contact pose; read at
        the size of the adopted view of the same direction (§148)."""
        cd = spec["clip_def"]
        ref = None
        if spec["clip"] != "view":
            row = self.db.one("SELECT c.conv_dir FROM candidates c JOIN specs s ON s.id = c.spec_id WHERE s.character_id = ? "
                              "AND s.clip = 'view' AND s.direction = ? AND c.status = 'approved'", spec["character_id"], spec["direction"])
            src = row and Path(row["conv_dir"], "frames", "01.png")
            if src and src.is_file():
                ref = np.asarray(Image.open(src).convert("RGBA"))[..., 3] > 0
        return {"frames": cd["frames"], "loop": bool(cd.get("loop")), "gait": gate_profile(cd) == LOCOMOTION,
                "side": spec["direction"] in ("e", "w"), "ref": ref}

    def run_video(self, gen_id: int) -> None:
        g = self.db.one("SELECT * FROM generations WHERE id = ?", gen_id)
        if g["status"] not in ("queued", "running"):   # cancelled while it waited in the queue: never buy it
            return
        meta = g["meta"] or {}
        spec = self.spec(g["spec_id"])
        cdef = spec["clip_def"]
        run_dir = self.p.runs_dir / f"gen_{gen_id:05d}"
        run_dir.mkdir(parents=True, exist_ok=True)
        video = run_dir / "video.mp4"
        prompt = compile_video_prompt(self.p, spec["direction"], spec["clip"], meta.get("ref_video"), cdef)
        (run_dir / "prompt.md").write_text(prompt, encoding="utf-8")
        self.db.update("generations", gen_id, status="running", run_dir=str(run_dir), meta={**meta, "started_at": time.time()})
        try:
            if not video.is_file():   # a restart after the video came in does not buy it again
                image = self._view_ref(spec["character_id"], spec["direction"], cdef.get("start", "view"))
                self._vstage(gen_id, "queue")
                with videojob.flow_slot() as slot:   # one Flow session per slot (§168); the others wait here as "queue"
                    res = videojob.run_flow(image, prompt, video, meta.get("ref_video"), lambda k, pct: self._vstage(gen_id, k, pct), slot=slot)
                flowpoints.record_job(gen_id, res.get("cost"), res.get("balance"))
                self.db.update("generations", gen_id, meta={**self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"],
                                                           "flow_points": {"cost": res.get("cost"), "balance": res.get("balance")}})
            frames, info = video_to_frames(str(video), **self._video_cut(spec), on_stage=lambda k: self._vstage(gen_id, k))
            self._vstage(gen_id, "gates")
            raw = run_dir / "raw_1.png"
            videojob.frames_to_sheet(frames, self.p.sheet_layout(cdef["frames"]), self.p.chroma_rgb()).save(raw)
        except (videojob.FlowFailed, VideoError) as e:
            self.db.update("generations", gen_id, status="failed", error=f"{e.code}: {e}" if isinstance(e, VideoError) else str(e))
            return
        except Exception as e:
            self.db.update("generations", gen_id, status="failed", error=f"ERROR: {e}")
            raise
        m = self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"] or {}
        self.db.update("generations", gen_id, meta={**m, "images": [str(raw)], "video": str(video), "video_info": info, "engine": "video"})
        self._add_candidate(gen_id, spec["id"], raw)   # still "running" until the candidate is converted and gated: the cell never shows a gap
        self.db.update("generations", gen_id, status="done", meta={**self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"],
                                                                  "elapsed_s": round(time.time() - m["started_at"], 1)})

    def rebuild_video_candidate(self, cand_id: int) -> None:
        """A candidate that came from a Flow video is cut from that video again (after the frame-cutting algorithm changed); the
        video is kept, so it costs no Flow points. Other candidates are left alone."""
        cand = self.candidate(cand_id)
        g = self.db.one("SELECT run_dir, meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
        if (g.get("meta") or {}).get("kind") != "video":
            return
        video = Path(g["run_dir"] or "", "video.mp4")
        if not video.is_file():
            return
        spec = self.spec(cand["spec_id"])
        frames, info = video_to_frames(str(video), **self._video_cut(spec))
        videojob.frames_to_sheet(frames, self.p.sheet_layout(spec["clip_def"]["frames"]), self.p.chroma_rgb()).save(cand["raw_path"])
        self.db.update("generations", cand["generation_id"], meta={**g["meta"], "video_info": info})

    def _view_cut_ref(self, cand: dict) -> Path | None:
        src = Path(cand["conv_dir"] or "", "frames", "01.png")
        if not src.is_file():
            return None
        out = Path(cand["raw_path"]).with_name(f"ref_{cand['id']}.png")
        f = Image.open(src).convert("RGBA")
        img = Image.new("RGBA", (f.width + 16, f.height + 16), (*self.p.chroma_rgb(), 255))
        img.alpha_composite(f, (8, 8))
        img = img.resize((img.width * 4, img.height * 4), Image.NEAREST)
        img.save(out)
        return out

    def run_generation(self, gen_id: int) -> None:
        g = self.db.one("SELECT * FROM generations WHERE id = ?", gen_id)
        if (g["meta"] or {}).get("kind") == "video":
            return self.run_video(gen_id)
        row = (g["meta"] or {}).get("row")   # one row of a motion sheet (§101)
        spec = self.spec(g["spec_id"], row=row)
        run_dir = self.p.runs_dir / f"gen_{gen_id:05d}"
        salvaged = generation.salvage(run_dir, (g["meta"] or {}).get("started_at")) if (g["meta"] or {}).get("resume") else None   # cut off by a restart (recover_jobs)
        self.db.update("generations", gen_id, status="running", run_dir=str(run_dir), meta={**(g["meta"] or {}), "started_at": time.time()})
        edit = (g["meta"] or {}).get("edit_raw")   # one change to one picture (a view cut or a motion sheet)
        view_set = bool(spec["clip_def"].get("view"))   # a drawn row of four views, cut apart
        no_guide = bool((g["meta"] or {}).get("no_guide"))   # a simple motion drawn without the pose guide image and prompt line
        if no_guide:
            spec = self.spec(g["spec_id"], no_guide=True, row=row)
        try:
            if salvaged:
                meta = salvaged
            elif fakegen.enabled() and view_set:
                meta = fakegen.generate_sheet(spec["prompt"], run_dir)
            elif fakegen.enabled():  # offline loop: no Codex, no quota (fakegen.py)
                band = self.p.cls(self.character(spec["character_id"])["asset_class"]).get("native_height_px")
                meta = fakegen.generate(spec["prompt"], [], run_dir, self.p.gen["timeout_s"], REPO_ROOT,
                                        native_height=sum(band) // 2 if band else 66)
            else:
                prompt, refs = spec["prompt"], self._refs(spec, no_guide, row)
                if edit:   # the picture first; a view also gets the design sheet as the truth for what the change touches
                    prompt = compile_candidate_edit_prompt(self.p, g["meta"]["edit_change"],
                                                           spec["direction"] if view_set or spec["clip_def"].get("pose_still") else None)
                    refs = [Path(edit), *([self._sheet_ref(spec["character_id"])] if view_set else [])]
                    refs = [r for r in refs if r]
                meta = generation.generate(prompt, refs, run_dir, self.p.gen["timeout_s"], REPO_ROOT, engine=g["engine"] or "codex")
        except generation.QuotaExceeded as e:  # leaves the cell open for a later fill
            self.db.update("generations", gen_id, status="skipped", error=str(e))
            self._row_done(gen_id)
            return
        except Exception as e:
            self.db.update("generations", gen_id, status="failed", error=str(e))
            self._row_done(gen_id)
            return
        for k_ in ("edit_change", "edit_raw", "edit_of", "no_guide", "group", "row", "rows", "replace_of"):
            if (g["meta"] or {}).get(k_) is not None:
                meta[k_] = g["meta"][k_]
        self.db.update("generations", gen_id, status=meta["status"], meta=meta)
        if row is not None:
            self._row_done(gen_id)
            return
        for k, raw in enumerate(meta["images"], 1):
            if view_set and edit:   # a single redrawn view: cropped to its figure, kept in its own folder (its own "set")
                out = run_dir / f"set_{k}"
                out.mkdir(parents=True, exist_ok=True)
                cut = split_views(Image.open(raw), self.p.chroma_rgb(), 1)[0]
                cut.save(out / f"view_{spec['direction']}.png")
                self._add_candidate(gen_id, spec["id"], out / f"view_{spec['direction']}.png")
            elif view_set:
                self._add_view_set(gen_id, spec["character_id"], Path(raw), run_dir / f"set_{k}")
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
        sheet = Image.new("RGB", (W, rh * rows), self.p.chroma_rgb())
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
        cd = self.spec(cand["spec_id"])["clip_def"]
        rows = self.p.sheet_layout(cd["frames"])[1]
        if not cd.get("by_row") or not 0 <= row < rows:
            raise ValueError("this motion is not drawn row by row, or the row does not exist")
        if engine == "codex" and not fakegen.enabled():
            generation.quota_guard()
        ids = [self.db.insert("generations", spec_id=cand["spec_id"], status="queued", engine=engine,
                              meta={"group": uuid.uuid4().hex[:8], "row": row, "rows": rows, "replace_of": candidate_id}) for _ in range(n)]
        for gid in ids:
            _jobs.put((self.p.id, "gen", gid))
        _ensure_worker()
        return ids

    # --- the four views (§59.20): one draw is a row of four views, cut into the four view cells ---------------------------
    def _view_specs(self, cid: str) -> dict[str, dict]:
        return {s["direction"]: s for s in self.db.all("SELECT * FROM specs WHERE character_id = ? AND clip = 'view'", cid)}

    def _add_view_set(self, gen_id: int, cid: str, raw: Path, out: Path) -> list[int]:
        specs = self._view_specs(cid)
        out.mkdir(parents=True, exist_ok=True)
        ids = []
        cuts = [(d, img) for d, img in zip(VIEW_ORDER, split_views(Image.open(raw), self.p.chroma_rgb(), len(VIEW_ORDER))) if d in specs]
        for d, img in cuts:   # all four are on disk before any is converted: they share one palette and one height (`_view_look`)
            img.save(out / f"view_{d}.png")
        for d, _ in cuts:
            ids.append(self._add_candidate(gen_id, specs[d]["id"], out / f"view_{d}.png"))
        return ids

    def view_sets(self, cid: str) -> list[dict]:
        """The drawn four-view rows of the character, newest first: each with its cut per direction."""
        specs = {s["id"]: s["direction"] for s in self._view_specs(cid).values()}
        if not specs:
            return []
        rows = self.db.all(f"SELECT c.*, g.engine AS engine FROM candidates c JOIN generations g ON g.id = c.generation_id "
                           f"WHERE c.spec_id IN ({','.join('?' * len(specs))}) ORDER BY c.id", *specs)
        sets: dict[str, dict] = {}
        cache: dict = {}
        for r in rows:
            r["origin"] = self._gen_origin(r["generation_id"], cache)   # one draw: the same origin on its four cuts
            key = str(Path(r["raw_path"]).parent)
            lone = r["origin"].get("edit_change") == "game camera"   # an old one-direction game-camera draw: a row with one cut, not an edit branch
            st = sets.setdefault(key, {"key": key, "generation_id": r["generation_id"], "engine": r["engine"], "created_at": r["created_at"],
                                       "edit_change": None if lone else r["origin"].get("edit_change"), "edit_of": None if lone else r["origin"].get("edit_of"), "views": {}})
            st["views"][specs[r["spec_id"]]] = r
        return sorted(sets.values(), key=lambda s: -min(v["id"] for v in s["views"].values()))

    def approve_view_set(self, candidate_id: int) -> dict:
        """Adopt a whole drawn row: every view cut of it goes into its cell (the reviewer has looked at them, gates do not block)."""
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        cid = spec["character_id"]
        folder = str(Path(cand["raw_path"]).parent)
        for s in self.view_sets(cid):
            if s["key"] == folder:
                for v in s["views"].values():
                    if v["status"] not in ("approved", "error"):
                        self.approve(v["id"], force=True, row=True)
                break
        return self.character_detail(cid)

    def import_raw(self, spec_id: int, raw: Path) -> int:
        """Register an existing sheet as a candidate (no generation cost). For tests and
        for sheets made outside the tool."""
        self.spec(spec_id)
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

    # --- conversion + gates ----------------------------------------------------------------
    @staticmethod
    def _pose_steps(cdef: dict) -> list[str] | None:
        # the per-frame wording and G9's expected signals describe a walk cycle; other motions only get the guide image
        if not str(cdef.get("pose_guide") or "").startswith("walk") or cdef["frames"] != 8:
            return None
        from .imaging.poseguide import pose_text

        name = str(cdef["pose_guide"])
        return pose_text(8, legs_only=name.endswith("_legs"), swing=name.endswith(("_limbs", "_body")))

    @staticmethod
    def _pose_expected(cdef: dict, direction: str):
        if not str(cdef.get("pose_guide") or "").startswith("walk"):
            return None
        from .imaging.poseguide import expected_signals

        return direction, expected_signals(direction, cdef["frames"])

    def _view_look(self, cand: dict) -> dict:
        """The palette and height all the still views of one character share (`look.json` beside a drawn row). A row is judged
        together; a one-picture edit inherits the look of the picture it was drawn from, so an edit never changes the colours."""
        folder = Path(cand["raw_path"]).parent
        f = folder / "look.json"
        if f.is_file():
            return json.loads(f.read_text(encoding="utf-8"))
        src = (self._gen_origin(cand["generation_id"], {}) or {}).get("edit_of")
        if src:
            look = self._view_look(self.candidate(src))
        else:
            cuts = sorted(folder.glob("view_?.png"))
            colors = self.p.art["palette_colors"]
            look = shared_look([Image.open(p) for p in cuts], self.p.chroma_rgb(), colors)
        f.write_text(json.dumps(look), encoding="utf-8")
        return look

    def _adopted_look(self, cid: str, besides_spec: int | None = None) -> dict | None:
        """The look of the character's adopted views (the lowest-numbered one speaks for all: they were adopted as a row)."""
        row = self.db.one("SELECT c.* FROM candidates c JOIN specs s ON s.id = c.spec_id "
                          "WHERE s.character_id = ? AND s.clip = 'view' AND c.status = 'approved' AND s.id != ? ORDER BY c.id", cid, besides_spec or -1)
        if not row:
            return None
        applied = Path(row["conv_dir"] or "", "look.json")   # what that picture was actually converted with (it may differ from its row's own)
        return json.loads(applied.read_text(encoding="utf-8")) if applied.is_file() else self._view_look(row)

    def character_palette(self, cid: str) -> list | None:
        """The one palette of a character: that of its adopted views, so the motions snap to it."""
        look = self._adopted_look(cid)
        return look["palette"] if look else None

    def process_candidate(self, cid: int) -> dict:
        cand = self.candidate(cid)
        prev_edits = cand.get("edits")
        spec = self.spec(cand["spec_id"])
        ch = self.character(spec["character_id"])
        cls = self.p.cls(ch["asset_class"])
        cdef = spec["clip_def"]
        layout = self.p.sheet_layout(cdef["frames"])
        sheet = Image.open(cand["raw_path"])
        # a view or a pose still (§156) is one still figure: converted and gated like a prop
        static = bool(cls.get("static")) or bool(cdef.get("view")) or bool(cdef.get("pose_still"))
        # the anchor clip is the character's identity: its colours become the locked palette and G7's yardstick
        anchor = self._anchor(ch["id"])
        identity = self._identity(ch["id"]) if anchor and anchor["id"] != cid and not static else None
        lock = identity["palette"] if identity is not None and self.p.art.get("lock_palette", True) else None
        look = None
        if cdef.get("view"):
            look = self._look_override.get(cid) or self._view_look(cand)
            lock = np.array(look["palette"], int)
        elif (not static or cdef.get("pose_still")) and self.p.art.get("lock_palette", True) and (cp := self.character_palette(ch["id"])):
            lock = np.array(cp, int)   # the colours the four views were converted to, so a motion cannot drift from them
        gen = self.db.one("SELECT meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
        if (gen.get("meta") or {}).get("kind") == "video" and not static:   # real pixels already registered by video_to_frames: no re-alignment
            conv = convert_video_sheet(sheet, self.p.chroma_rgb(), layout, cls.get("palette_colors") or self.p.art["palette_colors"], palette=lock)
        else:
            conv = convert_sheet(sheet, self.p.chroma_rgb(), cdef["frames"], cls.get("palette_colors") or self.p.art["palette_colors"],
                                 tuple(cls["cell"]) if cls.get("cell") else None, single=static, palette=lock,
                                 equalize=gate_profile(cdef) == LOCOMOTION, fit_height=look["height"] if look else None,
                                 target_height=self._own_height(ch["id"], cid) if gate_profile(cdef) == LOCOMOTION else None,
                                 scale_to=None if static else self._view_height(ch["id"], spec["direction"]))
        if cdef.get("mirror_half") and spec["direction"] in ("s", "n") and len(conv.frames) % 2 == 0:
            conv.frames = mirror_half(conv.frames)
            conv.notes.append("second half mirrored from the first")
        if not static and gate_profile(cdef) == LOOP and len(conv.frames) >= 3:   # idle-like loops: no colour shimmer between frames
            from .imaging.stabilize import redraw_share, stabilize

            conv.frames, share = stabilize(conv.frames)
            conv.redraw = redraw_share(conv.frames)   # after smoothing: shimmer is gone, what still changes is motion or a redraw
            conv.notes.append(f"colour shimmer smoothed across frames ({share:.0%} of pixels)")
        report = run_static(sheet, conv, self.p, cls, size_band=not (cdef.get("view") or cdef.get("pose_still"))) if static else run_all(
            sheet, conv, self.p, cls, layout, cdef["frames"], front_view=spec["direction"] in ("s", "n"), profile=gate_profile(cdef),
            identity=identity, pose=self._pose_expected(cdef, spec["direction"]), own_height=self._own_height(ch["id"], cid),
            timed=(gen.get("meta") or {}).get("kind") == "video")
        report["conversion"] = {"cell": conv.cell, "block_px": conv.block_px, "native_sizes": conv.native_sizes, "notes": conv.notes}
        if look:
            report["conversion"]["look"] = _look_id(look)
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
        return self.candidate(cid)

    def _render(self, out: Path, frames, order, ms) -> None:
        sheet_image(frames, order).save(out / "sheet.png")
        preview_gif(frames, order, ms, out / "preview.gif")

    def _frames(self, cand: dict):
        import numpy as np

        return [np.asarray(Image.open(p).convert("RGBA")) for p in sorted(Path(cand["conv_dir"], "frames").glob("*.png"))]

    # --- review ------------------------------------------------------------------------
    def candidate(self, cid: int) -> dict:
        c = self.db.one("SELECT * FROM candidates WHERE id = ?", cid)
        if not c:
            raise KeyError(f"unknown candidate {cid}")
        return c

    def _view_height(self, character_id: str, direction: str) -> float | None:
        """Native height of the character's adopted view (§74, §77): every motion is scaled to it, so the prompt never has to ask for
        a size. The view of the same direction, else the median of the adopted ones."""
        rows = self.db.all("SELECT s.direction, c.report FROM candidates c JOIN specs s ON s.id = c.spec_id "
                           "WHERE s.character_id = ? AND s.clip = 'view' AND c.status = 'approved'", character_id)
        hs = {r["direction"]: r["report"]["conversion"]["native_sizes"][0][1] for r in rows
              if r["report"] and r["report"].get("conversion", {}).get("native_sizes")}
        return float(hs[direction]) if direction in hs else (float(np.median(list(hs.values()))) if hs else None)

    def _own_height(self, character_id: str, exclude_cid: int) -> float | None:
        """Median native height of the character's approved clips: the size every new draw of it should match."""
        rows = self.db.all("SELECT c.id, c.report FROM candidates c JOIN specs s ON s.id = c.spec_id "
                           "WHERE s.character_id = ? AND c.status = 'approved' AND c.id != ?", character_id, exclude_cid)
        hs = [r["report"]["gates"]["G6_size"]["native_height"] for r in rows
              if r["report"] and "G6_size" in r["report"].get("gates", {}) and "native_height" in r["report"]["gates"]["G6_size"]]
        return float(np.median(hs)) if len(hs) >= 2 else None

    def list_candidates(self, spec_id: int) -> list[dict]:
        rows = self.db.all("SELECT c.*, g.engine AS engine FROM candidates c JOIN generations g ON g.id = c.generation_id "
                           "WHERE c.spec_id = ? ORDER BY c.id", spec_id)
        cache: dict = {}
        for r in rows:
            r["origin"] = self._gen_origin(r["generation_id"], cache)
        return rows

    def set_order(self, cid: int, order: list[int]) -> dict:
        return self.set_animation(cid, order)

    def set_animation(self, cid: int, order: list[int], durations: list[int] | None = None, edits: dict | None = None) -> dict:
        """Save the playback order, optional per-frame durations (ms, aligned with `order`) and
        manual frame edits (None keeps the current ones, {} clears them). Originals stay in
        frames_orig/, so edits can always be redone from the converted frames."""
        cand = self.candidate(cid)
        conv = Path(cand["conv_dir"])
        if edits is not None:
            orig = conv / "frames_orig"
            if not orig.exists():
                shutil.copytree(conv / "frames", orig)
            originals = {int(p.stem): np.asarray(Image.open(p).convert("RGBA")) for p in sorted(orig.glob("*.png"))}
            h, w = next(iter(originals.values())).shape[:2]
            edits = clean_edits(edits, len(originals), (h, w))
            outside = {c for e in edits.values() for _, _, c in e["paint"]} - set(self.edit_palette(cid)["colors"])
            if outside:
                raise ValueError(f"colours outside the character's palette: {', '.join(sorted(outside))}")
            for k, arr in originals.items():
                Image.fromarray(apply_edit(arr, edits[str(k)]) if str(k) in edits else arr, "RGBA").save(conv / "frames" / f"{k:02d}.png")
            self.db.update("candidates", cid, edits=edits or None)
        frames = self._frames(cand)
        # Any non-empty sequence of valid frame numbers: reorder, drop or repeat frames.
        if not order or not set(order) <= set(range(1, len(frames) + 1)):
            raise ValueError(f"order must use frame numbers 1..{len(frames)}")
        if durations is not None and (len(durations) != len(order) or not all(20 <= d <= 5000 for d in durations)):
            raise ValueError("durations must be one value of 20-5000 ms per frame in the order")
        spec = self.spec(cand["spec_id"])
        default = spec["clip_def"]["ms"]
        if durations is not None and all(d == default for d in durations):
            durations = None
        self._render(conv, frames, order, durations or default)
        self.db.update("candidates", cid, play_order=order, play_ms=durations)
        cand = self.candidate(cid)
        if cand["status"] == "approved":   # the promoted copy follows the edit
            self._resync_approved(cand, spec)
        return cand

    def _resync_approved(self, cand: dict, spec: dict) -> None:
        dst = self.p.approved_dir / spec["character_id"] / f"{spec['clip']}_{spec['direction']}"
        if not dst.is_dir():
            return
        conv = Path(cand["conv_dir"])
        shutil.rmtree(dst / "frames", ignore_errors=True)
        shutil.copytree(conv / "frames", dst / "frames")
        for name in ("sheet.png", "preview.gif"):
            shutil.copy(conv / name, dst / name)
        meta_file = dst / "asset.json"
        if meta_file.is_file():
            meta = json.loads(meta_file.read_text(encoding="utf-8"))
            meta["playback"]["order"] = cand["play_order"]
            meta.setdefault("provenance", {})["edited"] = bool(cand.get("edits"))
            meta_file.write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")

    def edit_palette(self, cid: int) -> dict:
        """The colours a hand-painted pixel may use: the palette the picture was converted to (its look), else the colours it has."""
        cand = self.candidate(cid)
        conv = Path(cand["conv_dir"] or "")
        look = conv / "look.json"
        if look.is_file():
            colors = [tuple(c) for c in json.loads(look.read_text(encoding="utf-8"))["palette"]]
        else:
            seen: set[tuple] = set()
            for f in sorted((conv / ("frames_orig" if (conv / "frames_orig").is_dir() else "frames")).glob("*.png")):
                a = np.asarray(Image.open(f).convert("RGBA"))
                seen |= {tuple(int(v) for v in px[:3]) for px in a.reshape(-1, 4) if px[3] > 0}
            colors = sorted(seen)
        return {"colors": ["#%02x%02x%02x" % tuple(c[:3]) for c in colors]}

    def _replay_edits(self, cid: int, prev: dict, palette: np.ndarray | None) -> None:
        """A picture converted again keeps its hand edits: painted colours go to the nearest colour of the new palette,
        and edits that no longer fit the frame size are dropped."""
        from .imaging.edit import hex_rgb

        conv = Path(self.candidate(cid)["conv_dir"])
        h, w = np.asarray(Image.open(sorted((conv / "frames").glob("*.png"))[0])).shape[:2]
        out: dict = {}
        for k, e in prev.items():
            if any(x >= w or y >= h for x, y in e.get("erase", [])) or any(x >= w or y >= h for x, y, _ in e.get("paint", [])):
                continue
            paint = []
            for x, y, c in e.get("paint", []):
                if palette is not None and len(palette):
                    rgb = np.array(hex_rgb(c))
                    near = palette[int(np.argmin(((palette[:, :3] - rgb) ** 2).sum(1)))]
                    c = "#%02x%02x%02x" % tuple(int(v) for v in near[:3])
                paint.append([x, y, c])
            out[k] = {**e, "paint": paint}
        if out:
            self.set_animation(cid, self.candidate(cid)["play_order"] or [1], None, out)

    def reject(self, cid: int, reasons: list[str]) -> dict:
        self.db.update("candidates", cid, status="rejected", reject_reasons=reasons)
        return self.candidate(cid)

    # Gates whose failure means the animation is broken (not just off-size): approval is refused unless forced.
    BLOCKING_GATES = ("G1_background", "G2_layout", "G8_gait")

    def approve(self, cid: int, approved_by: str = "user", force: bool = False, row: bool = False) -> dict:
        """Promote a candidate into projects/<id>/assets/approved/<character>/<clip>_<dir>/ (§8.3)."""
        cand = self.candidate(cid)
        if not row and (cand.get("report") or {}).get("conversion", {}).get("look"):
            # one adopted picture joins views drawn in another row: it is converted again to their palette and height first
            spec0 = self.spec(cand["spec_id"])
            other = self._adopted_look(spec0["character_id"], spec0["id"])
            if other and _look_id(other) != cand["report"]["conversion"]["look"]:
                self._look_override[cid] = other
                try:
                    cand = self.process_candidate(cid)
                finally:
                    self._look_override.pop(cid, None)
        if cand["status"] == "error":
            raise ValueError("cannot approve a candidate that failed conversion")
        gates = (cand.get("report") or {}).get("gates", {})
        broken = [k for k in self.BLOCKING_GATES if gates.get(k, {}).get("verdict") == "fail"]
        if broken and not force:
            raise ValueError(f"candidate {cid} fails {', '.join(broken)}: " + "; ".join(
                f"{k}: {gates[k].get('fails')}" for k in broken if gates[k].get("fails")) + " (pass force=True to approve anyway)")
        spec = self.spec(cand["spec_id"])
        cdef = spec["clip_def"]
        # One approved asset per cell: a new pick puts the previous one back into review.
        replaced = [prev["id"] for prev in self.db.all("SELECT id FROM candidates WHERE spec_id = ? AND status = 'approved' AND id != ?", spec["id"], cid)]
        for prev in replaced:
            self.db.update("candidates", prev, status="pending")
        dst = self.p.approved_dir / spec["character_id"] / f"{spec['clip']}_{spec['direction']}"
        if dst.exists():
            shutil.rmtree(dst)  # re-approval replaces the previous pick for this clip
        (dst / "frames").mkdir(parents=True)
        src = Path(cand["conv_dir"])
        for f in (src / "frames").glob("*.png"):
            shutil.copy(f, dst / "frames" / f.name)
        shutil.copy(src / "sheet.png", dst / "sheet.png")
        shutil.copy(src / "preview.gif", dst / "preview.gif")
        shutil.copy(cand["raw_path"], dst / "source_raw.png")
        rep = cand["report"]
        asset = {
            "asset_id": f"{spec['character_id']}/{spec['clip']}_{spec['direction']}",
            "project": self.p.id, "status": "approved", "approved_by": approved_by, "approved_at": now(),
            "character": spec["character_id"], "clip": spec["clip"], "direction": spec["direction"],
            "playback": {"order": cand["play_order"], "duration_ms": cdef["ms"], "loop": cdef["loop"],
                         **({"durations_ms": cand["play_ms"]} if cand.get("play_ms") else {})},
            "cell": rep["conversion"]["cell"],
            "provenance": {"candidate_id": cid, "edited": bool(cand.get("edits")), "generation_id": cand["generation_id"], "prompt": spec["prompt"],
                           "gates": {k: v["verdict"] for k, v in rep["gates"].items()}},
        }
        (dst / "asset.json").write_text(json.dumps(asset, indent=2, ensure_ascii=False), encoding="utf-8")
        aid = self.db.insert("assets", candidate_id=cid, spec_id=spec["id"], path=str(dst), approved_at=now())
        self.db.update("candidates", cid, status="approved")
        self.db.update("specs", spec["id"], status="approved")
        return {"asset_id": aid, "path": str(dst), "replaced": replaced, **asset}

    def unapprove(self, cid: int, restore: int | None = None) -> dict:
        """Undo an approval: drop the promoted asset and put the candidate back into review.
        `restore` re-approves the pick this one had replaced (approve() reports it as `replaced`)."""
        cand = self.candidate(cid)
        if cand["status"] != "approved":
            raise ValueError("candidate is not approved")
        spec = self.spec(cand["spec_id"])
        dst = self.p.approved_dir / spec["character_id"] / f"{spec['clip']}_{spec['direction']}"
        if dst.exists():
            shutil.rmtree(dst)
        with self.db.conn() as c:
            c.execute("DELETE FROM assets WHERE candidate_id = ?", (cid,))
        self.db.update("candidates", cid, status="pending")
        self.db.update("specs", spec["id"], status="open")
        if restore is not None:
            self.approve(restore, force=True)
        return self.candidate(cid)

    def unreject(self, cid: int) -> dict:
        cand = self.candidate(cid)
        if cand["status"] != "rejected":
            raise ValueError("candidate is not rejected")
        self.db.update("candidates", cid, status="pending", reject_reasons=None)
        return self.candidate(cid)

    # --- export --------------------------------------------------------------------------
    def export_unity(self, assets_dir: Path) -> dict:
        """Write every approved clip as <clip>.png + <clip>.pixelpipe.json for the Unity
        importer (unity/com.pixelpipe.importer). One folder per character. Assets not in
        the workbench format (e.g. hand-curated spike assets) are skipped and reported."""
        written, skipped = [], []
        for a in sorted(self.p.approved_dir.glob("*/*/asset.json")):
            meta = json.loads(a.read_text(encoding="utf-8"))
            if not {"character", "clip", "direction"} <= meta.keys() or not (a.parent / "sheet.png").exists():
                skipped.append(str(a.parent.relative_to(self.p.approved_dir)))
                continue
            if meta["clip"] == "view":   # the four views are references for the motions, not game assets
                continue
            sheet = Image.open(a.parent / "sheet.png")
            n = len(meta["playback"]["order"])
            cw, ch = sheet.width // n, sheet.height
            clip = f"{meta['clip'].replace('@', '_')}_{meta['direction']}"   # attack@staff -> attack_staff_s (§165)
            cls = self.p.cls(self.character(meta["character"])["asset_class"])
            pivot = [0.5, 0.5] if cls.get("pivot") == "center" else [(cw // 2) / cw, 0.0]
            out = Path(assets_dir) / meta["character"]
            out.mkdir(parents=True, exist_ok=True)
            sheet.save(out / f"{clip}.png")
            manifest = {
                "pixelpipe_version": 1, "character": meta["character"], "clip": clip, "texture": f"{clip}.png",
                "cell": [cw, ch], "ppu": self.p.art["ppu"], "pivot": pivot, "loop": meta["playback"]["loop"],
                "source": meta["asset_id"],
                "frames": [{"name": f"{clip}_{i:02d}", "rect": [i * cw, 0, cw, ch],
                            "duration_ms": (meta["playback"].get("durations_ms") or [meta["playback"]["duration_ms"]] * n)[i]}
                           for i in range(n)],
            }
            (out / f"{clip}.pixelpipe.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
            written.append(str(out / f"{clip}.png"))
        return {"written": written, "skipped": skipped}

    # --- clear the library (§49) -----------------------------------------------------------
    LIBRARY_TABLES = ("assets", "candidates", "generations", "sheets", "specs", "characters")   # children first (foreign keys)

    def library_counts(self) -> dict:
        n = {t: self.db.one(f"SELECT COUNT(*) n FROM {t}")["n"] for t in (*self.LIBRARY_TABLES, "roster", "roster_proposals")}
        n["busy"] = (self.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]
                     + self.db.one("SELECT COUNT(*) n FROM sheets WHERE status IN ('queued','running')")["n"])
        return n

    def clear_library(self, roster: bool = False) -> dict:
        """Delete every character with its specs, draws, candidates, design sheets and approved assets (files and rows), after
        zipping all of it, database included, into backups/library/. The roster entries stay, back to "listed, not built",
        unless `roster` is set: then the roster and its proposals go too. World documents, project config, concept art and
        guides are never touched, nor anything already exported to Unity."""
        import zipfile

        before = self.library_counts()
        if before.pop("busy"):
            raise ValueError("还有生成任务在排队或进行中，等它们结束再清空")
        dirs = [d for d in (self.p.approved_dir, self.p.characters_dir, self.p.runs_dir, self.p.root / "videos") if d.is_dir()]
        bdir = self.p.root / "backups" / "library"
        bdir.mkdir(parents=True, exist_ok=True)
        backup = bdir / f"{now().replace(':', '')}{'_roster' if roster else ''}.zip"
        db_copy = bdir / "pixelpipe.db.tmp"
        dst = sqlite3.connect(db_copy)
        self.db.conn().backup(dst)
        dst.close()
        files = 0
        with zipfile.ZipFile(backup, "w", zipfile.ZIP_STORED) as z:   # mostly PNGs: compressing buys little
            z.write(db_copy, "local/pixelpipe.db")
            for d in dirs:
                for f in d.rglob("*"):
                    if f.is_file():
                        z.write(f, f.relative_to(self.p.root).as_posix())
                        files += 1
        db_copy.unlink()
        for d in dirs:
            for child in d.iterdir():
                shutil.rmtree(child) if child.is_dir() else child.unlink()
        with self.db.conn() as c:
            for t in self.LIBRARY_TABLES:
                c.execute(f"DELETE FROM {t}")
            if roster:
                c.execute("DELETE FROM roster_proposals")
                c.execute("DELETE FROM roster")
            else:
                c.execute("UPDATE roster SET character_id = NULL")
        removed = {t: before[t] for t in (*self.LIBRARY_TABLES, *(("roster", "roster_proposals") if roster else ()))}
        return {"backup": str(backup), "files": files, "removed": removed}
