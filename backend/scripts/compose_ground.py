"""Compose a ground texture from the terrain tiles cut out of a concept board (see slice_board.py).

    python scripts/compose_ground.py <props_dir> <out.png> [width_tiles height_tiles]

The layout (grass field, dirt road, stone plaza, pond) is fixed and seeded; one tile = 32 px = 1 world unit at 32 PPU.
"""
from __future__ import annotations

import random
import sys
from pathlib import Path

from PIL import Image

T = 32


def main(props: str, out: str, w: int = 64, h: int = 44) -> None:
    src = {n: Image.open(Path(props) / f"tile_{n}.png").convert("RGB").resize((T, T), Image.LANCZOS)
           for n in ("grass", "grass2", "dirt", "stone", "sand", "water")}
    rng = random.Random(7)
    grid = [[rng.choice(("grass", "grass", "grass2")) for _ in range(w)] for _ in range(h)]
    cx, cy = w // 2, h // 2
    for x in range(w):                                    # east-west dirt road, slightly winding
        yy = cy + 7 + round(1.4 * __import__("math").sin(x / 5.0))
        for dy in (0, 1, 2):
            grid[yy + dy][x] = "dirt"
    for y in range(cy + 3, h):                             # road to the south edge
        for dx in (0, 1, 2):
            grid[y][cx - 8 + dx] = "dirt"
    for y in range(cy - 5, cy + 6):                        # stone plaza around the fountain
        for x in range(cx - 7, cx + 8):
            if (x - cx) ** 2 / 49 + (y - cy) ** 2 / 30 <= 1.0:
                grid[y][x] = "stone"
    for y in range(cy + 11, cy + 17):                      # pond, south-east
        for x in range(cx + 8, cx + 17):
            if (x - cx - 12) ** 2 / 20 + (y - cy - 14) ** 2 / 9 <= 1.0:
                grid[y][x] = "water"
    for y in range(h):                                     # sand shore around water
        for x in range(w):
            if grid[y][x] in ("grass", "grass2") and any(
                    0 <= y + dy < h and 0 <= x + dx < w and grid[y + dy][x + dx] == "water"
                    for dy in (-1, 0, 1) for dx in (-1, 0, 1)):
                grid[y][x] = "sand"
    import numpy as np
    from PIL import ImageFilter
    W, H = w * T, h * T

    def noise(scale: int, seed: int) -> np.ndarray:           # smooth value noise in [0, 1], `scale` px per lattice step
        r = np.random.RandomState(seed)
        small = r.rand(H // scale + 3, W // scale + 3).astype(np.float32)
        im = Image.fromarray((small * 255).astype(np.uint8)).resize(((W // scale + 3) * scale, (H // scale + 3) * scale), Image.BICUBIC)
        return np.asarray(im, np.float32)[:H, :W] / 255

    def layer(name: str) -> Image.Image:                       # tile `name` over the whole map, random flips for variety
        im = Image.new("RGB", (W, H))
        r = random.Random(sum(map(ord, name)))
        for y in range(h):
            for x in range(w):
                t = src[name]
                if r.random() < .5: t = t.transpose(Image.FLIP_LEFT_RIGHT)
                if r.random() < .5: t = t.transpose(Image.FLIP_TOP_BOTTOM)
                if r.random() < .5: t = t.transpose(Image.TRANSPOSE)
                im.paste(t, (x * T, y * T))
        return im

    lo = noise(160, 1)
    base = np.asarray(layer("grass"), np.float32)
    alt = np.asarray(layer("grass2"), np.float32)
    m = np.clip((lo - .45) * 4, 0, 1)[..., None]                 # lighter meadow patches in big soft blobs
    acc = base * (1 - m) + alt * m
    soft = np.asarray(Image.fromarray(acc.astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.6)), np.float32)
    acc = acc * 0.55 + soft * 0.45                               # calm the tile speckle so repetition reads less
    warp = noise(24, 2)
    for name, blur in (("dirt", 7), ("sand", 5), ("stone", 4), ("water", 3)):
        mask = Image.new("L", (W, H))
        for y, row in enumerate(grid):
            for x, t in enumerate(row):
                if t == name or (name == "dirt" and False):
                    mask.paste(255, (x * T, y * T, x * T + T, y * T + T))
        mk = np.asarray(mask.filter(ImageFilter.GaussianBlur(blur)), np.float32) / 255
        mk = np.clip((mk - .5 + (warp - .5) * .55) * 5 + .5, 0, 1)[..., None]   # wobbly edge, then re-sharpen
        acc = acc * (1 - mk) + np.asarray(layer(name), np.float32) * mk
    shade = 0.86 + 0.28 * noise(96, 3) + 0.05 * (noise(12, 4) - .5)
    acc = np.clip(acc * shade[..., None], 0, 255)
    img = Image.fromarray(acc.astype(np.uint8))
    img.save(out)
    print(out, img.size)


if __name__ == "__main__":
    a = sys.argv[1:]
    main(a[0], a[1], *(int(v) for v in a[2:4]))
