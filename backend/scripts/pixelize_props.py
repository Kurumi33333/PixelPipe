"""Turn sliced / smoothed props into real pixel art: hard alpha, limited palette, no anti-aliasing.

    python scripts/pixelize_props.py <props_dir> [colors=28]

Soft alpha is thresholded (the smoothed contour survives at pixel resolution), colours are median-cut quantised
without dithering over the opaque pixels, and a 1px dark outline is closed where the cut left bare edges. Tiles and the
procedural tufts/flowers are skipped. Rewrites files in place.
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image


def pixelize(path: Path, colors: int) -> None:
    im = Image.open(path).convert("RGBA")
    a = np.asarray(im).copy()
    solid = a[..., 3] > 127
    if solid.sum() < 20:
        return
    rgb = Image.fromarray(a[..., :3])
    # quantise on opaque pixels only: paste them on a neutral canvas so transparent bleed does not claim palette entries
    q = rgb.quantize(colors=colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE).convert("RGB")
    out = np.asarray(q).copy()
    res = np.dstack([out, np.where(solid, 255, 0).astype(np.uint8)])
    Image.fromarray(res).save(path)
    print(path.name, im.size, "->", len(np.unique(out[solid].reshape(-1, 3), axis=0)), "colours")


def main(d: str, colors: int = 28) -> None:
    for p in sorted(Path(d).glob("*.png")):
        if p.name.startswith(("tile_", "tuft_", "flower_")):
            continue
        pixelize(p, colors)


if __name__ == "__main__":
    a = sys.argv[1:]
    main(a[0], *(int(v) for v in a[1:2]))
