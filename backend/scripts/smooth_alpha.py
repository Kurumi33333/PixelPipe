"""Smooth the jagged cut-out edges of sliced props (see slice_board.py).

    python scripts/smooth_alpha.py <props_dir> [median_size=7] [blur=1.1]

The alpha mask is median-filtered (removes stair-steps and stray specks), small holes/islands are dropped, then
blurred slightly so a 0.5 alpha cutoff gives a smooth contour. Colour is bled outwards into the new edge pixels so
no fringe shows. Tiles (tile_*.png) are skipped. Files are rewritten in place.
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter


def bleed(rgb: np.ndarray, known: np.ndarray, iters: int = 4) -> np.ndarray:
    rgb = rgb.astype(np.float32).copy()
    known = known.copy()
    for _ in range(iters):
        acc = np.zeros_like(rgb); cnt = np.zeros(known.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            k = np.roll(known, (dy, dx), (0, 1)); c = np.roll(rgb, (dy, dx), (0, 1))
            acc += c * k[..., None]; cnt += k
        fill = (~known) & (cnt > 0)
        rgb[fill] = acc[fill] / cnt[fill][:, None]
        known |= fill
    return rgb


def drop_islands(a: Image.Image, frac: float = 0.06) -> Image.Image:
    """Remove connected pieces much smaller than the main object (debris left over from the board crop)."""
    from slice_board import label
    m = np.asarray(a) > 127
    lab = label(m)
    if lab.max() <= 1:
        return a
    sizes = np.bincount(lab.ravel())[1:]
    keep = np.isin(lab, [i + 1 for i, n in enumerate(sizes) if n >= frac * sizes.max()])
    return Image.fromarray(np.where(keep, np.asarray(a), 0).astype(np.uint8))


def smooth(path: Path, median: int, blur: float) -> None:
    im = Image.open(path).convert("RGBA")
    pad = 6
    big = Image.new("RGBA", (im.width + pad * 2, im.height + pad * 2), (0, 0, 0, 0)); big.paste(im, (pad, pad))
    a = big.getchannel("A").point(lambda v: 255 if v > 127 else 0)
    a = a.filter(ImageFilter.MedianFilter(median)).filter(ImageFilter.GaussianBlur(blur))
    a = drop_islands(a)
    arr = np.asarray(big, np.uint8)
    old = arr[..., 3] > 127
    rgb = bleed(arr[..., :3], old)
    out = np.dstack([np.clip(rgb, 0, 255).astype(np.uint8), np.asarray(a, np.uint8)])
    res = Image.fromarray(out)
    bbox = res.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox()
    if bbox:
        res = res.crop(bbox)
    res.save(path)
    print(path.name, res.size)


def main(d: str, median: int = 7, blur: float = 1.1) -> None:
    for p in sorted(Path(d).glob("*.png")):
        if p.name.startswith("tile_"):
            continue
        smooth(p, median, blur)


if __name__ == "__main__":
    a = sys.argv[1:]
    main(a[0], *(int(v) for v in a[1:2]), *(float(v) for v in a[2:3]))
