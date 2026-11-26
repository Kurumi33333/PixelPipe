"""Candidate review, manual edits and adoption."""
from __future__ import annotations

import json
import shutil
from pathlib import Path

import numpy as np
from PIL import Image

from .imaging.convert import build_palette, oklab
from .imaging.edit import apply_edit, clean_edits
from .store import now
from .wb_files import _replace_copy
from .wb_flow_image import ENGINE as FLOW_IMAGE_ENGINE
from .wb_views import _look_id


class CandidateMixin:
    def candidate(self, cid: int) -> dict:
        c = self.db.one("SELECT * FROM candidates WHERE id = ?", cid)
        if not c:
            raise KeyError(f"unknown candidate {cid}")
        return c

    def list_candidates(self, spec_id: int) -> list[dict]:
        rows = self.db.all("SELECT c.*, g.engine AS engine FROM candidates c JOIN generations g ON g.id = c.generation_id "
                           "WHERE c.spec_id = ? ORDER BY c.id", spec_id)
        cache: dict = {}
        for r in rows:
            r["origin"] = self._gen_origin(r["generation_id"], cache)
            r["rev"] = self._rev(r)
        return rows

    def set_order(self, cid: int, order: list[int]) -> dict:
        return self.set_animation(cid, order)

    def set_animation(self, cid: int, order: list[int], durations: list[int] | None = None, edits: dict | None = None) -> dict:
        """Save the playback order, optional per-frame durations (ms, aligned with `order`) and
        manual frame edits (None keeps the current ones, {} clears them). Originals stay in
        frames_orig/, so edits can always be redone from the converted frames."""
        cand = self.candidate(cid)
        if cand["status"] == "approved":   # an adopted cell of an accepted character is locked (§512)
            self._assert_unlocked(self.spec(cand["spec_id"])["character_id"])
        conv = Path(cand["conv_dir"])
        if edits is not None:
            orig = conv / "frames_orig"
            if not orig.exists():
                shutil.copytree(conv / "frames", orig)
            originals = {int(p.stem): np.asarray(Image.open(p).convert("RGBA")) for p in sorted(orig.glob("*.png"))}
            h, w = next(iter(originals.values())).shape[:2]
            edits = clean_edits(edits, len(originals), (h, w))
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
            _replace_copy(conv / name, dst / name)
        meta_file = dst / "asset.json"
        if meta_file.is_file():
            meta = json.loads(meta_file.read_text(encoding="utf-8"))
            meta["playback"]["order"] = cand["play_order"]
            if conversion := (cand.get("report") or {}).get("conversion"):
                meta["cell"] = conversion["cell"]
            meta.setdefault("provenance", {})["edited"] = bool(cand.get("edits"))
            meta_file.write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")

    def edit_palette(self, cid: int) -> dict:
        """Suggest up to six representative colours from the untouched frames."""
        conv_dir = self.candidate(cid)["conv_dir"]
        if not conv_dir:
            return {"colors": []}
        conv = Path(conv_dir)
        originals = conv / "frames_orig"
        visible = []
        for path in sorted((originals if originals.is_dir() else conv / "frames").glob("*.png")):
            with Image.open(path) as image:
                rgba = np.asarray(image.convert("RGBA"))
            visible.append(rgba[rgba[..., 3] > 0, :3])
        if not visible:
            return {"colors": []}

        pixels = np.concatenate(visible)
        colors = np.unique(pixels, axis=0)
        if len(colors) > 6:
            # Snap the cluster centres back to distinct colours that really appear in the sprite.
            lab = oklab(colors)
            distances = ((oklab(build_palette(pixels, 6))[:, None] - lab) ** 2).sum(-1)
            picks = []
            for distance in distances:
                pick = int(distance.argmin())
                picks.append(pick)
                distances[:, pick] = np.inf
            colors = colors[picks]
        colors = colors[np.argsort(oklab(colors)[:, 0], kind="stable")]
        return {"colors": ["#{:02x}{:02x}{:02x}".format(*color) for color in colors]}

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
                    c = "#{:02x}{:02x}{:02x}".format(*(int(v) for v in near[:3]))
                paint.append([x, y, c])
            out[k] = {**e, "paint": paint}
        if out:
            self.set_animation(cid, self.candidate(cid)["play_order"] or [1], None, out)

    def reject(self, cid: int, reasons: list[str]) -> dict:
        self.db.update("candidates", cid, status="rejected", reject_reasons=reasons)
        return self.candidate(cid)

    # Gates whose failure means the animation is broken (not just off-size): approval is refused unless forced.
    BLOCKING_GATES = ("G1_background", "G2_layout", "G8_gait")

    def approve(self, cid: int, approved_by: str = "user", force: bool = False, row: bool = False, *,
                require_pass: bool = False) -> dict:
        """Promote a candidate into projects/<id>/assets/approved/<character>/<clip>_<dir>/ (§8.3)."""
        cand = self.candidate(cid)
        requested = self.spec(cand["spec_id"])
        self._assert_source_direction(requested)
        self._assert_unlocked(requested["character_id"])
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
        report = cand.get("report") or {}
        if require_pass and (report.get("overall") != "pass" or self.db.one(
                "SELECT id FROM candidates WHERE spec_id = ? AND status = 'approved'", cand["spec_id"])):
            raise ValueError("候选未通过全部检查，或该格已有采用结果")
        gates = report.get("gates", {})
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
        raw = Path(cand["raw_path"])
        if raw.suffix.lower() == ".png":
            shutil.copy(raw, dst / "source_raw.png")
        else:
            with Image.open(raw) as image:
                image.save(dst / "source_raw.png")
        rep = cand["report"]
        origin = self._gen_origin(cand["generation_id"])
        asset = {
            "asset_id": f"{spec['character_id']}/{spec['clip']}_{spec['direction']}",
            "project": self.p.id, "status": "approved", "approved_by": approved_by, "approved_at": now(),
            "character": spec["character_id"], "clip": spec["clip"], "direction": spec["direction"],
            "playback": {"order": cand["play_order"], "duration_ms": cdef["ms"], "loop": cdef["loop"],
                         **({"durations_ms": cand["play_ms"]} if cand.get("play_ms") else {})},
            "cell": rep["conversion"]["cell"],
            "provenance": {"candidate_id": cid, "edited": bool(cand.get("edits")), "generation_id": cand["generation_id"],
                           "prompt": origin["prompt"] if origin["engine"] == FLOW_IMAGE_ENGINE else spec["prompt"],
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
        self._assert_unlocked(spec["character_id"])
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
