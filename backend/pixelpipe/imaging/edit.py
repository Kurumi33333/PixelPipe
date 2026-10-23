"""Manual frame touch-ups applied after conversion: flip, shift by whole pixels, erase pixels.

An edit is {"flip": bool, "dx": int, "dy": int, "erase": [[x, y], ...]}, applied in that order,
so erase coordinates are in the frame as shown (after flip and shift). Frames are never rescaled.
"""
from __future__ import annotations

import numpy as np

MAX_ERASE = 8192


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
        clean = {"flip": bool(e.get("flip")), "dx": dx, "dy": dy, "erase": [list(p) for p in erase]}
        if clean["flip"] or dx or dy or erase:
            out[str(k)] = clean
    return out


def apply_edit(frame: np.ndarray, e: dict) -> np.ndarray:
    f = frame[:, ::-1] if e.get("flip") else frame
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
    return f
