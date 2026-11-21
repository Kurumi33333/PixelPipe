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


def rebase_marks(old: dict, new: dict, old_size: tuple[int, int], new_size: tuple[int, int], pad: tuple[int, int] = (0, 0)) -> dict:
    """`new` (a geometry: sw / sh / flip / dx / dy) with the erase / paint of `old` carried over so they stay on the same picture pixels.

    Erase and paint coordinates are in the frame as shown, i.e. after the geometry, so changing the geometry (fatter, taller, flipped, moved,
    or the cell grown by `pad` = (columns, rows) added left / top of the untouched frame) would leave them on the wrong pixels. Each mark
    is traced back through the old geometry to the untouched pixel it sits on, then forward through the new one (every output pixel that
    shows that source pixel gets the mark)."""
    (h0, w0), (h1, w1) = old_size, new_size
    if not (old.get("erase") or old.get("paint")):
        return new
    sw0, sh0, dx0, dy0 = int(old.get("sw", 100)), int(old.get("sh", 100)), int(old.get("dx", 0)), int(old.get("dy", 0))
    xs0, ys0 = scale_index(w0, sw0, False), scale_index(h0, sh0, True)
    back: dict[tuple[int, int], str | None] = {}   # untouched pixel -> colour (None = erased)
    def trace(x: int, y: int):
        x, y = x - dx0, y - dy0
        if old.get("flip"):
            x = w0 - 1 - x
        if 0 <= x < w0 and 0 <= y < h0 and xs0[x] >= 0 and ys0[y] >= 0:
            return int(xs0[x]) + pad[0], int(ys0[y]) + pad[1]
        return None
    for x, y in old.get("erase", []):
        if (u := trace(int(x), int(y))): back[u] = None
    for x, y, c in old.get("paint", []):
        if (u := trace(int(x), int(y))): back[u] = c
    sw1, sh1, dx1, dy1 = int(new.get("sw", 100)), int(new.get("sh", 100)), int(new.get("dx", 0)), int(new.get("dy", 0))
    ox: dict[int, list[int]] = {}
    oy: dict[int, list[int]] = {}
    for i, u in enumerate(scale_index(w1, sw1, False)):
        if u >= 0: ox.setdefault(int(u), []).append(i)
    for i, v in enumerate(scale_index(h1, sh1, True)):
        if v >= 0: oy.setdefault(int(v), []).append(i)
    erase, paint = [], {}
    for (u, v), c in back.items():
        for x in ox.get(u, []):
            for y in oy.get(v, []):
                fx = (w1 - 1 - x if new.get("flip") else x) + dx1
                fy = y + dy1
                if 0 <= fx < w1 and 0 <= fy < h1:
                    if c is None: erase.append([fx, fy])
                    else: paint[(fx, fy)] = c
    return {**new, "erase": sorted(erase), "paint": [[x, y, c] for (x, y), c in sorted(paint.items())]}
