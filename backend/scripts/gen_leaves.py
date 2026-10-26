"""Generate pixel-art foliage cards for the 3D trees (leaf clusters with alpha) with Codex, in parallel.

    python scripts/gen_leaves.py <out_dir> [names...]

Each draw is one leaf cluster on a magenta key. The chroma key is removed, the pseudo-pixel grid is fitted and every
block collapses to one pixel (the sprite converter, single-object mode), giving <name>.png RGBA at native resolution.
The tree builder scatters many of these cards through a crown volume and lights them with spherical normals.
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
from pixelpipe.imaging.convert import convert_sheet  # noqa: E402
from pixelpipe.prompts import HEADER  # noqa: E402

LEAVES = {
    "leaf_broad": "a dense round cluster of broad deciduous leaves for a tree crown: overlapping leaves in 4 greens from dark teal-green in the gaps to fresh yellow-green on the upper-left lit edges, a ragged leafy outline with a few single leaves sticking out",
    "leaf_broad2": "a dense oval cluster of small oak-like leaves for a tree crown: overlapping leaves in 4 olive-to-yellow greens, darker underneath, lighter on the upper edge, a ragged leafy outline",
    "leaf_pine": "a drooping spruce bough seen from the side: layered dark blue-green needles with lighter blue-green tips on top, a ragged needle outline, wider than tall",
}

PROMPT = """{header}

Image content: ONE foliage card for a 3D game tree, drawn as pixel art (Octopath Traveler style).
- Object: {what}.
- Pixel art: drawn on a coarse grid of about 64 big square pixels across and enlarged with nearest-neighbour; every pixel a visible square block of the same size; hard edges, no anti-aliasing, no blur, no gradients; about 10 colours; no dark outline around the silhouette.
- Exactly one cluster, centered, filling about 70% of the image, wide empty margin on every side, no branch, no trunk, no ground, no shadow.
- Background: solid flat magenta #FF00FF everywhere, no gradient, no text.
- Image aspect: square 1:1.
"""


def one(out: Path, name: str) -> str:
    for attempt in range(2):
        run = out / "runs" / (name if attempt == 0 else f"{name}_r")
        meta = generation.generate(PROMPT.format(header=HEADER, what=LEAVES[name]), [], run, 300, REPO_ROOT)
        if meta["images"]:
            conv = convert_sheet(Image.open(meta["images"][0]), (255, 0, 255), 1, 12, None, single=True)
            f = conv.frames[0]
            ys, xs = np.nonzero(f[..., 3]); f = f[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
            Image.fromarray(f, "RGBA").save(out / f"{name}.png")
            return f"{name}: block {conv.block_px[0]:.2f} native {f.shape[1]}x{f.shape[0]}"
    return f"{name}: no image"


def main(out: str, *names: str) -> None:
    o = Path(out); o.mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(max_workers=3) as ex:
        for r in ex.map(lambda n: one(o, n), names or list(LEAVES)):
            print(r, flush=True)


if __name__ == "__main__":
    main(*sys.argv[1:])
