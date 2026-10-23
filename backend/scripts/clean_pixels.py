"""Clean painterly noise out of pixelized props so they read as hand-made pixel art.

    python scripts/clean_pixels.py <props_dir> [colors=16] [mode_passes=2]

Mean-shift flattens texture into clean colour regions (edges kept), the palette is re-quantised coarser, a 3x3 majority
filter removes single-pixel speckle, and the silhouette gets a 1px darkened inner outline. Rewrites in place.
"""
from __future__ import annotations

import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image


def majority(idx: np.ndarray, solid: np.ndarray, n: int) -> np.ndarray:
    h, w = idx.shape
    pad = np.pad(idx, 1, mode="edge"); sp = np.pad(solid, 1)
    cnt = np.zeros((n, h, w), np.int8)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            v = pad[1 + dy:1 + dy + h, 1 + dx:1 + dx + w]; s = sp[1 + dy:1 + dy + h, 1 + dx:1 + dx + w]
            for c in range(n):
                cnt[c] += ((v == c) & s)
    best = cnt.argmax(0)
    own = np.take_along_axis(cnt, idx[None], 0)[0]
    top = cnt.max(0)
    return np.where((top > own) & (top >= 5), best, idx)


def clean(path: Path, colors: int, passes: int) -> None:
    a = np.asarray(Image.open(path).convert("RGBA")).copy()
    solid = a[..., 3] > 127
    if solid.sum() < 20:
        return
    bgr = cv2.cvtColor(a[..., :3], cv2.COLOR_RGB2BGR)
    flat = cv2.pyrMeanShiftFiltering(bgr, sp=5, sr=22)
    rgb = Image.fromarray(cv2.cvtColor(flat, cv2.COLOR_BGR2RGB))
    q = rgb.quantize(colors=colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    idx = np.asarray(q).astype(np.int16); pal = np.asarray(q.getpalette()[:colors * 3], np.uint8).reshape(-1, 3)
    n = len(pal)
    for _ in range(passes):
        idx = majority(idx.astype(np.int16), solid, n)
    out = pal[np.clip(idx, 0, n - 1)].astype(np.float32)
    edge = solid & ~(np.pad(solid, 1)[:-2, 1:-1] & np.pad(solid, 1)[2:, 1:-1] & np.pad(solid, 1)[1:-1, :-2] & np.pad(solid, 1)[1:-1, 2:])
    out[edge] = out[edge] * 0.42 + np.array([14, 10, 20], np.float32) * 0.58
    res = np.dstack([out.clip(0, 255).astype(np.uint8), np.where(solid, 255, 0).astype(np.uint8)])
    Image.fromarray(res).save(path)
    print(path.name, im_size(a), len(np.unique(res[solid][:, :3], axis=0)), "colours")


def im_size(a): return f"{a.shape[1]}x{a.shape[0]}"


def main(d: str, colors: int = 16, passes: int = 2) -> None:
    for p in sorted(Path(d).glob("*.png")):
        if p.name.startswith(("tile_", "tuft_", "flower_")):
            continue
        clean(p, colors, passes)


if __name__ == "__main__":
    a = sys.argv[1:]
    main(a[0], *(int(v) for v in a[1:3]))
