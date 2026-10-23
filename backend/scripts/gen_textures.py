"""Generate tileable pixel-art material textures for the 3D scene kit (walls, roofs, stone) with Codex.

    python scripts/gen_textures.py <out_dir> [names...]

Each draw asks for one seamless square texture drawn on a coarse pixel grid. The grid is recovered with the sprite
converter's period fit, every block collapses to one pixel, the colours are quantised, and the tile is written at native
resolution (<name>.png) next to the raw draw. Native tiles are then used at 32 texels per world unit by the
Echo/PixelTriplanar shader, so every material shares the characters' pixel density.
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from pixelpipe import generation  # noqa: E402
from pixelpipe.config import REPO_ROOT  # noqa: E402
from pixelpipe.imaging.convert import build_palette, edge_profiles, fit_period, native_sprite  # noqa: E402
from pixelpipe.prompts import HEADER  # noqa: E402

MATERIALS = {
    "plaster": "warm cream-white lime plaster wall with subtle cracks, a few chipped spots showing small stones, slight soft stains",
    "timber": "dark warm brown wooden planks running vertically, visible grain lines and a few knots, thin dark gaps between planks",
    "stone": "a wall of rough grey-blue cut stone blocks of mixed sizes with dark mortar lines, a few mossy green specks",
    "roof_red": "overlapping orange-red clay roof tiles in neat staggered rows, each tile with a lighter top edge and a dark shadow line under it",
    "roof_slate": "overlapping dark blue-grey slate roof shingles in neat staggered rows, each shingle with a lighter top edge and a dark shadow line under it",
    "cobble": "grey cobblestone paving of rounded stones with dark gaps and a little grass between some stones",
    "wood_light": "light honey-coloured wooden beam surface with long grain lines, a hard-edged old timber look",
    "rock": "a natural rough mountain rock face, grey-brown stone with irregular cracks, ledges and a few tufts of moss; no bricks, no masonry, no regular blocks",
    # ground (seen from above): HD-2D field textures, organic, no visible tile grid
    "ground_grass": "a top-down view of a lush meadow ground: dense short grass in 3-4 olive-to-fresh greens drawn as many small blade clusters pointing up, a few tiny clover leaves and two or three tiny white and yellow flowers; organic and irregular, no rows, no grid, no stones",
    "ground_grass_dry": "a top-down view of a dry sunny meadow: short yellow-green and ochre grass blade clusters with a few bare earth specks; organic and irregular, no rows, no grid",
    "ground_dirt": "a top-down view of a packed brown dirt path: warm brown earth with small pebbles, a few cart-wheel ruts and tiny tufts of grass at random spots; organic, no grid",
    "ground_flagstone": "a top-down view of an old town square paving of large irregular grey-beige flagstones of different sizes and shapes, worn rounded edges, dark gaps with a little moss; organic, not a regular grid",
    "ground_sand": "a top-down view of damp pale sand and small pebbles at a pond shore, a few tiny shells; organic, no grid",
}

PROMPT = """{header}

Image content: ONE seamless, tileable square texture for a 2D/HD-2D pixel-art game, seen straight on (orthographic, no perspective).
- Material: {material}.
- Pixel art: drawn on a coarse grid of about 48x48 big square pixels and enlarged with nearest-neighbour so every pixel is a clearly visible square block of the same size; hard edges, NO anti-aliasing, NO gradients, NO blur, NO painterly texture, NO dithering noise; flat colour clusters, about 10 colours.
- The texture fills the WHOLE image edge to edge (no border, no frame, no background, no object, no text) and must tile seamlessly: the left edge continues into the right edge and the top into the bottom.
- Even lighting, no strong shadows or highlights across the whole tile, no vignette.
- Image aspect: square 1:1.
"""


def to_native(raw: Path, colors: int = 12) -> Image.Image:
    rgb = np.asarray(Image.open(raw).convert("RGB")).astype(int)
    h, w = rgb.shape[:2]
    s = min(h, w)
    rgb = rgb[(h - s) // 2:(h - s) // 2 + s, (w - s) // 2:(w - s) // 2 + s]
    ex, ey = edge_profiles(rgb)
    # the model draws ~6-10 px blocks; a wider search locks onto a harmonic on calm materials (plaster gave 60 px)
    joint = fit_period([ex, ey], lo=4.0, hi=16.0, step=0.02)
    px = fit_period([ex], lo=joint * 0.97, hi=joint * 1.03, step=0.005)
    py = fit_period([ey], lo=joint * 0.97, hi=joint * 1.03, step=0.005)
    col, a = native_sprite(rgb, np.ones(rgb.shape[:2], bool), px, py)
    col, a = col[1:-1, 1:-1], a[1:-1, 1:-1]            # drop partial border blocks
    pal = build_palette(col[a], colors)
    d = ((col[..., None, :].astype(int) - pal[None, None]) ** 2).sum(-1)
    print(raw.parent.name, "block", round(px, 2), round(py, 2), "native", col.shape[1], "x", col.shape[0])
    return Image.fromarray(pal[d.argmin(-1)].astype(np.uint8))


def main(out: str, names: list[str]) -> None:
    out_dir = Path(out)
    if names[:1] == ["--reconvert"]:  # rebuild the native tiles from the raw draws already on disk
        for raw in sorted(out_dir.glob("runs/*/raw_1.png")):
            to_native(raw).save(out_dir / f"{raw.parent.name}.png")
        return
    out_dir.mkdir(parents=True, exist_ok=True)

    def one(name: str) -> None:
        for attempt in range(2):   # a draw sometimes returns no image: retry once
            run = out_dir / "runs" / (name if attempt == 0 else f"{name}_r")
            meta = generation.generate(PROMPT.format(header=HEADER, material=MATERIALS[name]), [], run, 300, REPO_ROOT)
            if meta["images"]:
                to_native(Path(meta["images"][0])).save(out_dir / f"{name}.png"); return
        print(name, "no image", meta["status"], flush=True)

    from concurrent.futures import ThreadPoolExecutor
    with ThreadPoolExecutor(max_workers=3) as ex:   # Codex image draws in parallel
        list(ex.map(one, names or list(MATERIALS)))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2:])
