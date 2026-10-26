"""Redraw a 3D kit's PBR textures as pixel art with Codex (the original is attached as the layout reference), in parallel.

    python scripts/redraw_textures.py <kit_textures_dir> <out_dir> [workers=3] [names...]

Each job: Codex draws the same texture as pixel art on a coarse grid (same layout, same tiling); the pixel grid is fitted,
blocks collapse to one pixel, and the result is resampled to the exact target size so it lines up with the kit's UVs.
Writes <out_dir>/<Name>_ai.png (native) and keeps the raw draw under <out_dir>/runs/<Name>/.
"""
from __future__ import annotations

import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from pixelpipe import generation  # noqa: E402
from pixelpipe.config import REPO_ROOT  # noqa: E402
from pixelpipe.imaging.convert import build_palette, edge_profiles, fit_period, native_sprite  # noqa: E402
from pixelpipe.prompts import HEADER  # noqa: E402

# name -> (source file, target native size, what it is)
JOBS = {
    "Plaster": ("T_Plaster_BaseColor.png", 192, "warm cream lime plaster wall with faint stains and hairline cracks"),
    "RoundTiles": ("T_RoundTiles_BaseColor.png", 256, "rows of round terracotta roof tiles with a little green moss"),
    "UnevenBrick": ("T_UnevenBrick_BaseColor.png", 192, "irregular grey fieldstones set in mortar"),
    "Brick": ("T_Brick_BaseColor.png", 192, "grey cut-stone bricks in staggered courses"),
    "RedBrick": ("T_RedBrick_BaseColor.png", 192, "orange-red clay bricks in staggered courses"),
    "RockTrim": ("T_RockTrim_BaseColor.png", 192, "a stone trim sheet: a band of fitted stones on top and a smooth grey stone slab band at the bottom"),
}

PROMPT = """{header}

Image content: redraw the ATTACHED texture as pixel art for an HD-2D game (Octopath Traveler style environment texture).
- It is a texture map: {what}.
- Keep EXACTLY the same layout as the attached image: every stone, tile, plank, band and crack in the same place and the same size, the same colours and the same seamless tiling (left edge continues into the right edge, top into bottom). Square image 1:1, filling the whole image edge to edge, no border, no text.
- Pixel art: drawn on a grid of about {n}x{n} square pixels and enlarged with nearest-neighbour, so every pixel is a visible square block of the same size; hard edges, no anti-aliasing, no blur, no gradients, no painterly brush noise; clean clusters, a 1-pixel darker shadow line under/around each stone or tile and a 1-pixel lighter highlight on its upper edge, about 16 colours.
- Even, flat lighting across the whole image (no vignette, no strong cast shadow).
"""


def to_native(raw: Path, n: int, colors: int = 18) -> Image.Image:
    rgb = np.asarray(Image.open(raw).convert("RGB")).astype(int)
    h, w = rgb.shape[:2]; s = min(h, w)
    rgb = rgb[(h - s) // 2:(h - s) // 2 + s, (w - s) // 2:(w - s) // 2 + s]
    ex, ey = edge_profiles(rgb)
    period = fit_period([ex, ey], lo=3.0, hi=16.0, step=0.02)
    col, a = native_sprite(rgb, np.ones(rgb.shape[:2], bool), period, period)
    pal = build_palette(col[a], colors)
    idx = ((col[..., None, :].astype(int) - pal[None, None]) ** 2).sum(-1).argmin(-1)
    native = Image.fromarray(pal[idx].astype(np.uint8))
    # the model's grid is close to, but not exactly, n: resample block centres to exactly n x n so UVs line up
    return native.resize((n, n), Image.NEAREST), period


def job(kit: Path, out: Path, name: str) -> str:
    src, n, what = JOBS[name]
    run = out / "runs" / name
    meta = generation.generate(PROMPT.format(header=HEADER, what=what, n=n), [kit / src], run, 420, REPO_ROOT)
    if not meta["images"]:
        return f"{name}: no image ({meta['status']})"
    img, period = to_native(Path(meta["images"][0]), n)
    img.save(out / f"{name}_ai.png")
    return f"{name}: block {period:.2f}px -> {n}x{n}"


def main(kit: str, out: str, workers: int = 3, *names: str) -> None:
    kit_p, out_p = Path(kit), Path(out); out_p.mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(max_workers=workers) as ex:
        for r in ex.map(lambda nm: job(kit_p, out_p, nm), names or list(JOBS)):
            print(r, flush=True)


if __name__ == "__main__":
    a = sys.argv[1:]
    main(a[0], a[1], *( [int(a[2])] if len(a) > 2 else []), *a[3:])
