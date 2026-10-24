"""Ground layer map for the 3D scene's Echo/PixelGround shader (replaces the composed ground.png tile patchwork).

    python scripts/make_splat.py <out.png> [w_tiles=100 h_tiles=64 px_per_tile=8]

Same layout as compose_ground.py (grass field, winding dirt road, flagstone plaza) plus the canal level (towpath, canal), but drawn as
one organic map: each pixel stores a layer index in R (0 grass, 1 dry grass, 2 dirt, 3 flagstone, 4 sand, 5 water,
times 40) and a wear/shade value in G. Borders are warped by noise and left hard (no blending), so the shader can break
them into pixel steps. One tile = one world unit; image row 0 = +z edge.
"""
from __future__ import annotations

import math
import sys

import numpy as np
from PIL import Image


def noise(h: int, w: int, scale: int, seed: int) -> np.ndarray:
    r = np.random.RandomState(seed)
    small = r.rand(h // scale + 3, w // scale + 3).astype(np.float32)
    im = Image.fromarray((small * 255).astype(np.uint8)).resize(((w // scale + 3) * scale, (h // scale + 3) * scale), Image.BICUBIC)
    return np.asarray(im, np.float32)[:h, :w] / 255


def main(out: str, w: int = 100, h: int = 64, k: int = 8) -> None:
    W, H = w * k, h * k
    ys, xs = np.mgrid[0:H, 0:W].astype(np.float32) / k          # tile coordinates (float)
    cx, cy = w / 2, h / 2
    warp = (noise(H, W, 3 * k, 2) - 0.5) * 1.6                  # +-0.8 tile wobble on every border
    warp2 = (noise(H, W, k, 5) - 0.5) * 0.5
    wx, wy = xs + warp, ys + (noise(H, W, 3 * k, 9) - 0.5) * 1.6 + warp2

    layer = np.zeros((H, W), np.uint8)
    dry = noise(H, W, 14 * k, 1) + (noise(H, W, 3 * k, 3) - 0.5) * 0.3
    layer[dry > 0.66] = 1
    # winding east-west road and the road to the south edge (3 tiles wide), dirt patches where the path frays
    road_c = cy + 8.5 + 1.4 * np.sin(wx / 5.0)
    road = np.abs(wy - road_c) < 1.5 + 0.35 * np.sin(wx / 2.3)
    road |= (np.abs(wx - (cx - 6.5)) < 1.5) & (wy > cy + 3)
    layer[road] = 2
    fray = (np.abs(wy - road_c) < 2.3) & (noise(H, W, k, 7) > 0.62)
    layer[fray & ~road] = 2
    # plaza ellipse of flagstones around the fountain
    plaza = ((wx - cx) ** 2 / 49 + (wy - cy) ** 2 / 30) <= 1.0
    layer[plaza] = 3
    # canal level (EchoTerrain): below the plaza level's jogging front edge a flagstone towpath, then the canal channel
    # (straight stone banks, so its water edge is not warped)
    wz, wxw = cy - ys, xs - cx                                   # world z / x of each pixel
    cut = np.where(wxw < -10.8, -11.4, np.where(wxw < 5.4, -12.5, -11.0))
    low = wz < cut
    layer[low & (layer == 2)] = 0                                # the roads end at the edge (the south road takes the stairs)
    layer[low & (wz > -14.6)] = 3
    layer[low & (wz > -14.6) & (wz < -14.0) & (noise(H, W, k, 8) > 0.55)] = 2   # worn strip along the bank
    layer[(wz > -18.2) & (wz < -14.6)] = 5
    shade = (noise(H, W, 6 * k, 4) * 0.6 + noise(H, W, k, 6) * 0.4)
    img = np.dstack([layer * 40, (shade * 255).astype(np.uint8), np.zeros_like(layer), np.full_like(layer, 255)]).astype(np.uint8)
    Image.fromarray(img, "RGBA").save(out)
    print(out, W, H, np.bincount(layer.ravel(), minlength=6))


if __name__ == "__main__":
    a = sys.argv[1:]
    main(a[0], *(int(v) for v in a[1:4]))
