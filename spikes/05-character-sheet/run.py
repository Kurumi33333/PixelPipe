"""Spike: does a structured character-bible prompt make independent generations converge?
4 runs of the structured sheet prompt + 2 runs of a one-line baseline prompt."""
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "backend"))
from pixelpipe.generation import generate  # noqa: E402

HERE = Path(__file__).parent

CANON = """CHARACTER (canonical description, identical in every view):
- Name: Lio, an apprentice "echo-listener" (young humanoid, about 14 years old, slim, small).
- Proportions: semi-chibi, 3 heads tall (head = 1/3 of total height), big round head, short limbs, small hands and feet.
- Hair: messy short hair, deep teal (#2F7F86), one longer fringe curling over the left eye (viewer's right in front view), small cowlick on top.
- Face: large dark eyes with a single white highlight pixel, small nose dot, no mouth detail beyond a 2px line. Skin warm tan (#D9A066).
- Outfit: a knee-length indigo hooded cloak (#2B3A67) with a cream (#EFE3C2) trim along the hem and hood edge, fastened by a round brass clasp (#D4A838) at the collar; under it a cream tunic and a brown (#6B4426) belt with one small pouch on the right hip; dark brown (#3A2A22) knee-high boots with a cream cuff; no gloves.
- Accessory: a small hand bell made of brass with a short wooden handle, held in the right hand (viewer's left in front view) at hip height, plus a thin violet (#8A4FD0) ribbon tied to the bell handle.
- Palette: ONLY these colors plus their one-step darker shade and a dark 1px outline (#1B1424): teal, tan, indigo, cream, brass, brown, dark brown, violet."""

LAYOUT = """LAYOUT: one single image, 1536x1024, flat solid magenta (#FF00FF) background, no text, no labels, no frame.
Show the SAME character four times in one row, evenly spaced, all the same height (about 55% of image height), standing on one shared baseline, neutral relaxed standing pose:
 1) front view  2) three-quarter view (camera slightly above, the game's main view: top of head and shoulders visible, character upright)  3) left side view  4) back view.
Below the row, a strip of 9 small square color swatches showing the palette used."""

STYLE = """STYLE: semi-chibi pixel art, cute, crisp hard-edged pixels, limited palette, dark 1px outline, flat shading with one highlight and one shadow tone, no anti-aliasing, no gradients, no blur, no dithering. Pixel grid must be consistent: every figure is drawn at the same pixel size (same pixel scale)."""

STRUCT = "Create a pixel-art character design sheet.\n\n" + CANON + "\n\n" + LAYOUT + "\n\n" + STYLE + "\n\nDo not run any commands; just generate the image."
BASE = "Create a pixel-art character design sheet (front, three-quarter, side and back view in one row, magenta background) of a young apprentice who listens to echoes, with a small bell. Do not run any commands; just generate the image."

jobs = [("struct", i) for i in range(1, 5)] + [("base", i) for i in range(1, 3)]
for kind, i in jobs:
    run = HERE / "out" / f"{kind}_{i}"
    if (run / "meta.json").exists():
        continue
    m = generate(STRUCT if kind == "struct" else BASE, [], run, 600, HERE)
    print(kind, i, m["status"], m["elapsed_s"], m["images"], flush=True)
