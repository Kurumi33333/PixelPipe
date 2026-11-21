"""Sprite body edits, standard height and normalization."""
from __future__ import annotations

import json
import shutil
import threading
from pathlib import Path

import numpy as np
from PIL import Image

from .config import source_cell
from .imaging.edit import SCALE_RANGE, rebase_marks

_cell_body_locks: dict[tuple[str, str], threading.Lock] = {}   # one adjustment of a cell at a time: two at once rewrite the same frame files, and Windows refuses (Errno 13 / 22)
_cell_body_locks_guard = threading.Lock()


class NormalizeMixin:
    def _norm_file(self, cid: str) -> Path:
        return self.p.approved_dir / cid / "normalize_undo.json"

    def _height_file(self, cid: str) -> Path:
        return self.p.approved_dir / cid / "standard_height.json"

    def standard_height(self, cid: str) -> int | None:
        """The standing height (px) set for this character, or None = take it from its own idles."""
        f = self._height_file(cid)
        return json.loads(f.read_text(encoding="utf-8")).get("height") if f.exists() else None

    def set_standard_height(self, cid: str, height: int | None) -> int | None:
        self._assert_unlocked(cid)
        self.character(cid)
        f = self._height_file(cid)
        if height is None:
            f.unlink(missing_ok=True)
            return None
        if not 40 <= height <= 400:
            raise ValueError("standing height must be 40–400 px")
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(json.dumps({"height": int(height)}), encoding="utf-8")
        return int(height)

    def view_height(self, cid: str) -> int | None:
        """The four-view reference's standing height (px, median over the approved views' frames): the one unit every motion is measured in."""
        hs = []
        for a in sorted((self.p.approved_dir / cid).glob("view_*/asset.json")):
            if source_cell(a.parent.name) != a.parent.name:
                continue
            for f in sorted((a.parent / "frames").glob("*.png")):
                box = Image.open(f).convert("RGBA").getchannel("A").point(lambda v: 255 if v > 8 else 0).getbbox()
                if box:
                    hs.append(box[3] - box[1])
        return sorted(hs)[len(hs) // 2] if hs else None

    def standard_unit(self, cid: str) -> tuple[int | None, str]:
        """(height, where it came from): set by hand, else the four views, else the median of the idles (§510)."""
        med = lambda xs: sorted(xs)[len(xs) // 2]
        if (h := self.standard_height(cid)):
            return h, "手动设定"
        if (h := self.view_height(cid)):
            return h, "四面图"
        idles = [c["body_h"] for c in self.playtest(cid)["cells"] if c["clip"] == "idle" and not c.get("mirror_from")]
        return (med(idles), "待机中位数") if idles else (None, "")

    UPRIGHT_CLIPS = ("idle", "walk", "run", "interact")   # the motions where the whole figure stands straight

    def normalize_plan(self, cid: str) -> list[dict]:
        """One standard height for the upright motions (§198, §510, §513). Idle / walk / run / interact all take the character's standard: the
        four-view reference's height unless one was set by hand. Every other motion (a battle stance, an attack, a cast, a hurt...) is NOT scaled to
        it: a bent knee or a wide stance is lower by itself, and stretching it to the standard would make a giant. Those are only made equal across
        their own four directions (the median of the clip), and the rest is for the person's hand. Cells within 2 % are left alone; the rest are
        scaled evenly (width and height by the same factor), the move sideways is kept. Returns [{cell, from_h, to_h, sw, sh, dx}]."""
        med = lambda xs: sorted(xs)[len(xs) // 2]
        stand_h, _ = self.standard_unit(cid)
        if stand_h is None:
            raise ValueError("this character has no four-view or idle motion to take the standard height from: set one by hand")
        groups: dict[str, list[dict]] = {}
        for c in self.playtest(cid)["cells"]:
            if not c.get("mirror_from"):
                groups.setdefault(c["clip"], []).append(c)
        plan = []
        for clip, cs in groups.items():
            target = stand_h if clip in self.UPRIGHT_CLIPS else (med([c["body_h"] for c in cs]) if len(cs) > 1 else None)
            if target is None:
                continue
            for c in cs:
                r = target / c["body_h"]
                if abs(r - 1) < 0.02:
                    continue
                clamp = lambda v: max(SCALE_RANGE[0], min(SCALE_RANGE[1], round(v)))
                plan.append({"cell": c["name"], "from_h": c["body_h"], "to_h": target, "sw": clamp(c["sw"] * r), "sh": clamp(c["sh"] * r), "dx": c["dx"],
                             "was": {"sw": c["sw"], "sh": c["sh"], "dx": c["dx"]}})
        return plan

    def normalize_apply(self, cid: str) -> list[dict]:
        """Apply normalize_plan; what each cell had is kept in normalize_undo.json beside the approved cells, for normalize_undo."""
        self._assert_unlocked(cid)
        plan = self.normalize_plan(cid)
        f = self._norm_file(cid)
        had = json.loads(f.read_text(encoding="utf-8")) if f.exists() else {}
        for p in plan:
            had.setdefault(p["cell"], p["was"])   # the oldest state wins, so applying twice still undoes back to the start
        f.write_text(json.dumps(had, indent=1), encoding="utf-8")
        for p in plan:
            self.set_cell_body(cid, p["cell"], p["sw"], p["sh"], p["dx"])
        return plan

    def normalize_undo(self, cid: str) -> list[str]:
        self._assert_unlocked(cid)
        f = self._norm_file(cid)
        had = json.loads(f.read_text(encoding="utf-8")) if f.exists() else {}
        for cell, b in had.items():
            self.set_cell_body(cid, cell, b["sw"], b["sh"], b["dx"])
        f.unlink(missing_ok=True)
        return list(had)

    def _cell_body(self, meta: dict) -> tuple[int, int, int]:
        """Width / height (%) the hand edits give the cell's frames (§144), and how many px the whole cell was moved sideways; 100 / 100 / 0 when none."""
        cand_id = (meta.get("provenance") or {}).get("candidate_id")
        row = self.db.one("SELECT edits, report FROM candidates WHERE id = ?", cand_id) if cand_id else None
        edits = row["edits"] if row else None
        edits = json.loads(edits) if isinstance(edits, str) else edits
        e = next(iter((edits or {}).values()), {})
        report = (row["report"] if row else None) or {}
        report = json.loads(report) if isinstance(report, str) else report
        return int(e.get("sw", 100)), int(e.get("sh", 100)), int(report.get("conversion", {}).get("body_dx", 0))

    def set_cell_body(self, cid: str, cell: str, sw: int, sh: int, dx: int = 0) -> dict:
        self._assert_unlocked(cid)
        source = source_cell(cell)
        mirrored = source != cell
        with _cell_body_locks_guard:
            lock = _cell_body_locks.setdefault((cid, source), threading.Lock())
        with lock:   # a slider drag sends several requests in a row; each one starts from the untouched frames, so running them one after another is correct
            result = self._set_cell_body(cid, source, sw, sh, -dx if mirrored else dx)
            return {**result, "dx": dx} if mirrored else result

    def _set_cell_body(self, cid: str, cell: str, sw: int, sh: int, dx: int = 0) -> dict:
        """Fatter / thinner (sw) and taller / shorter (sh) for every frame of an approved cell, the same hand edit the pixel workbench makes
        (§144), and moves it left / right (dx px, positive = right): the candidate's edits change and the approved copy follows. Absolute, from
        the untouched frames, so 100 / 100 / 0 undoes it. The move is added to every frame's own shift, so a hand-shifted frame stays shifted."""
        meta_file = self.p.approved_dir / cid / cell / "asset.json"
        if not meta_file.is_file():
            raise KeyError(f"no such cell: {cell}")
        cand_id = (json.loads(meta_file.read_text(encoding="utf-8")).get("provenance") or {}).get("candidate_id")
        if not cand_id:
            raise ValueError("this cell has no candidate to edit")
        cand = self.candidate(cand_id)
        have = cand.get("edits")
        have = json.loads(have) if isinstance(have, str) else (have or {})
        conv = Path(cand["conv_dir"])
        src_dir = conv / "frames_orig" if (conv / "frames_orig").is_dir() else conv / "frames"
        first = next(iter(sorted(src_dir.glob("*.png"))))
        h0, w0 = np.asarray(Image.open(first)).shape[:2]   # the size the old marks are in, before the cell may grow
        sx, sy = self._fit_cell(cand, conv, sw, sh, dx, meta_file)
        n = len(list((conv / "frames").glob("*.png")))
        info = self.candidate(cand_id)["report"]
        info = json.loads(info) if isinstance(info, str) else info
        move = dx - int(info["conversion"].get("body_dx", 0))
        info["conversion"]["body_dx"] = dx
        self.db.update("candidates", cand_id, report=info)
        edits = {}
        for k in range(1, n + 1):
            e = dict(have.get(str(k), {"flip": False, "dx": 0, "dy": 0, "erase": [], "paint": []}))
            new = {**e, "dx": int(e.get("dx", 0)) + move}
            new.pop("sw", None); new.pop("sh", None)
            if sw != 100: new["sw"] = sw
            if sh != 100: new["sh"] = sh
            # what was erased / painted stays on the same body pixel, through the new size, the move and any rows / columns added
            edits[str(k)] = rebase_marks(e, new, (h0, w0), (h0 + sy, w0 + 2 * sx), (sx, sy))
        self.set_animation(cand_id, cand["play_order"], cand.get("play_ms"), edits)
        return {"sw": sw, "sh": sh, "dx": dx}

    def _fit_cell(self, cand: dict, conv: Path, sw: int, sh: int, dx: int, meta_file: Path) -> tuple[int, int]:
        """Make the cell big enough for the figure after the edit (growing is anchored at the feet and the centre line, so a taller or
        wider figure, or one moved sideways, would otherwise pass the frame's edge and be cropped): transparent rows are added at the top
        and the same number of columns on both sides of the untouched frames, or taken off again, down to the size the cell was converted
        at. Returns (columns, rows) the picture moved by. The pivot is the bottom centre, so the feet stay put."""
        orig = conv / "frames_orig"
        if not orig.is_dir():
            shutil.copytree(conv / "frames", orig)
        files = sorted(orig.glob("*.png"))
        arrs = [np.asarray(Image.open(f).convert("RGBA")) for f in files]
        h, w = arrs[0].shape[:2]
        rep = cand["report"] if isinstance(cand["report"], dict) else json.loads(cand["report"])
        info = rep["conversion"]
        base_w, base_h = info.setdefault("cell_w0", info["cell"][0]), info.setdefault("cell_h0", info["cell"][1])   # as converted
        top, need = 0, 0.0
        for a in arrs:
            rows, cols = np.where(a[:, :, 3] > 0)
            if rows.size:
                top = max(top, int(h - rows.min()))
                need = max(need, (w / 2 - cols.min()) * sw / 100 - dx, (cols.max() + 1 - w / 2) * sw / 100 + dx)
        want_h = int(max(base_h, -(-top * sh // 100)))
        want_w = int(base_w + 2 * max(0, -(-(2 * need - base_w) // 2)))
        meta = json.loads(meta_file.read_text(encoding="utf-8"))
        if (want_h, want_w) == (h, w) and info["cell"] == [w, h] and meta["cell"] == [w, h]:
            return 0, 0
        pad = (want_w - w) // 2
        for f, a in zip(files, arrs):
            if (want_h, want_w) == (h, w):
                break
            out = np.zeros((want_h, want_w, 4), np.uint8)
            m = min(want_h, h)
            src = a[h - m:]
            if pad >= 0:
                out[want_h - m:, pad:pad + w] = src
            else:
                out[want_h - m:] = src[:, -pad:w + pad]
            Image.fromarray(out, "RGBA").save(f)
        info["cell"] = [want_w, want_h]
        self.db.update("candidates", cand["id"], report=rep)
        meta["cell"] = [want_w, want_h]
        meta_file.write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
        return pad, want_h - h
