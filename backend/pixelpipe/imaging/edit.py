"""Manual frame touch-ups applied after conversion: squash/stretch, flip, shift by whole pixels, erase pixels, paint pixels.

An edit is {"sw": int, "sh": int, "flip": bool, "dx": int, "dy": int, "erase": [[x, y], ...], "paint": [[x, y, "#rrggbb"], ...]},
applied in that order, so erase and paint coordinates are in the frame as shown (after the rest).
sw / sh are width / height in percent (100 = untouched): nearest-neighbour about the frame's centre line and its bottom edge, so
the feet stay on their row; the frame size never changes. A pixel is in at most one of erase / paint (paint wins).
frontend/src/frameEdit.ts mirrors this with the same integer arithmetic.
"""
from __future__ import annotations

import re

import numpy as np

MAX_ERASE = 8192
SCALE_RANGE = (50, 150)


def scale_index(n: int, pct: int, bottom: bool) -> np.ndarray:
    """For each output index 0..n-1 the source index (or -1) when that axis is scaled to pct %: centred, or anchored at the end."""
    a2 = 2 * n if bottom else n  # twice the anchor: the bottom edge, or the centre line (integers throughout)
    src = ((2 * np.arange(n, dtype=np.int64) + 1) * 100 + a2 * (pct - 100)) // (2 * pct)
    return np.where((src >= 0) & (src < n), src, -1)
HEX = re.compile(r"^#[0-9a-fA-F]{6}$")


def hex_rgb(c: str) -> tuple[int, int, int]:
    return int(c[1:3], 16), int(c[3:5], 16), int(c[5:7], 16)


def clean_edits(edits: dict, n_frames: int, size: tuple[int, int]) -> dict:
    """Validate and normalise {frame_number: edit}; drops empty edits."""
    h, w = size
    out: dict[str, dict] = {}
    for key, e in edits.items():
        k = int(key)
        if not 1 <= k <= n_frames:
            raise ValueError(f"edit for frame {k}: frames are 1..{n_frames}")
        dx, dy = int(e.get("dx", 0)), int(e.get("dy", 0))
        if abs(dx) > w or abs(dy) > h:
            raise ValueError(f"edit for frame {k}: shift is larger than the frame")
        erase = sorted({(int(x), int(y)) for x, y in e.get("erase", []) if 0 <= int(x) < w and 0 <= int(y) < h})
        if len(erase) > MAX_ERASE:
            raise ValueError(f"edit for frame {k}: too many erased pixels")
        paint: dict[tuple[int, int], str] = {}
        for x, y, c in e.get("paint", []):
            if not (0 <= int(x) < w and 0 <= int(y) < h):
                continue
            if not isinstance(c, str) or not HEX.match(c):
                raise ValueError(f"edit for frame {k}: {c!r} is not a #rrggbb colour")
            paint[(int(x), int(y))] = c.lower()
        if len(paint) > MAX_ERASE:
            raise ValueError(f"edit for frame {k}: too many painted pixels")
        erase = [p for p in erase if p not in paint]
        sw, sh = int(e.get("sw", 100)), int(e.get("sh", 100))
        if not (SCALE_RANGE[0] <= sw <= SCALE_RANGE[1] and SCALE_RANGE[0] <= sh <= SCALE_RANGE[1]):
            raise ValueError(f"edit for frame {k}: width / height must be {SCALE_RANGE[0]}–{SCALE_RANGE[1]} %")
        clean = {"flip": bool(e.get("flip")), "dx": dx, "dy": dy, "erase": [list(p) for p in erase],
                 "paint": [[x, y, c] for (x, y), c in sorted(paint.items())]}
        if sw != 100: clean["sw"] = sw
        if sh != 100: clean["sh"] = sh
        if clean["flip"] or dx or dy or erase or paint or sw != 100 or sh != 100:
            out[str(k)] = clean
    return out


def apply_edit(frame: np.ndarray, e: dict) -> np.ndarray:
    f = frame
    sw, sh = int(e.get("sw", 100)), int(e.get("sh", 100))
    if sw != 100 or sh != 100:
        h, w = f.shape[:2]
        xs, ys = scale_index(w, sw, False), scale_index(h, sh, True)
        out = f[np.clip(ys, 0, None)][:, np.clip(xs, 0, None)].copy()
        out[ys < 0] = 0
        out[:, xs < 0] = 0
        f = out
    f = f[:, ::-1] if e.get("flip") else f
    dx, dy = int(e.get("dx", 0)), int(e.get("dy", 0))
    if dx or dy:
        h, w = f.shape[:2]
        moved = np.zeros_like(f)
        if abs(dx) < w and abs(dy) < h:
            moved[max(0, dy): h - max(0, -dy), max(0, dx): w - max(0, -dx)] = f[max(0, -dy): h - max(0, dy), max(0, -dx): w - max(0, dx)]
        f = moved
    f = np.array(f)  # own the memory before writing
    for x, y in e.get("erase", []):
        if 0 <= y < f.shape[0] and 0 <= x < f.shape[1]:
            f[y, x] = 0
    for x, y, c in e.get("paint", []):
        if 0 <= y < f.shape[0] and 0 <= x < f.shape[1]:
            f[y, x] = (*hex_rgb(c), 255)
    return f
