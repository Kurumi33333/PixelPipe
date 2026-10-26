"""Procedural pixel-art grass tufts and flowers (billboard scatter for the Unity demo).

    python scripts/make_tufts.py <props_dir> [tile_grass.png]

Greens are sampled from the grass tile so the tufts sit in the ground's palette; flowers use a small fixed palette.
"""
from __future__ import annotations

import random
import sys
from pathlib import Path

import numpy as np
from PIL import Image


def palette(tile: Path) -> list[tuple[int, int, int]]:
    a = np.asarray(Image.open(tile).convert("RGB"), np.float32).reshape(-1, 3)
    lum = a @ np.array([0.3, 0.59, 0.11])
    idx = np.argsort(lum)
    n = len(idx)
    pick = [a[idx[int(n * q)]] for q in (0.08, 0.35, 0.65, 0.92)]
    return [tuple(int(v) for v in c) for c in pick]


def tuft(seed: int, pal) -> Image.Image:
    r = random.Random(seed)
    w, h = 24, 14
    im = Image.new("RGBA", (w, h), (0, 0, 0, 0)); px = im.load()
    dark, mid, light, hi = pal
    for _ in range(r.randint(8, 12)):
        x0 = r.randint(3, w - 5); top = r.randint(2, h - 6); lean = r.choice((-1, 0, 0, 1))
        for i, y in enumerate(range(h - 1, top - 1, -1)):
            x = x0 + (lean if i > (h - top) // 2 else 0)
            if 0 <= x < w:
                c = hi if y == top else (light if i > 1 else mid)
                px[x, y] = c + (255,)
                if x + 1 < w and px[x + 1, y][3] == 0: px[x + 1, y] = dark + (255,) if y > top else mid + (255,)
    return im


def flower(seed: int, pal, col, centre) -> Image.Image:
    r = random.Random(seed)
    w, h = 12, 16
    im = Image.new("RGBA", (w, h), (0, 0, 0, 0)); px = im.load()
    dark, mid, light, hi = pal
    x = 6; top = r.randint(3, 6)
    for y in range(h - 1, top, -1):
        px[x, y] = (mid if y % 2 else light) + (255,)
    for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
        px[x + dx, top + dy] = col + (255,)
    px[x, top] = centre + (255,)
    px[x - 1, h - 3] = light + (255,); px[x + 1, h - 4] = mid + (255,); px[x - 2, h - 2] = dark + (255,)
    return im


def main(out: str, tile: str | None = None) -> None:
    d = Path(out)
    pal = palette(Path(tile) if tile else d / "tile_grass.png")
    for i in range(4):
        tuft(i + 1, pal).save(d / f"tuft_{i + 1}.png")
    flowers = [((250, 250, 245), (250, 210, 70)), ((250, 215, 80), (200, 120, 40)), ((240, 130, 170), (250, 235, 120)), ((120, 160, 245), (250, 240, 200)), ((200, 110, 230), (250, 235, 160))]
    for i, (c, m) in enumerate(flowers):
        flower(i + 10, pal, c, m).save(d / f"flower_{i + 1}.png")
    print("wrote", 4 + len(flowers), "sprites to", d)


if __name__ == "__main__":
    main(*sys.argv[1:3])
