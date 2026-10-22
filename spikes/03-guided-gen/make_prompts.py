"""Spike 1c: build the three A/B prompts. Identical body; only the input-image block differs."""
from pathlib import Path

OUT = Path(__file__).parent / "prompts_1c"

HEADER = """Call your built-in image generation tool exactly ONCE, then reply "done" and stop.
The generated image may not be shown back to you; that is expected. Do NOT call the tool again, do NOT retry.
Do NOT run any shell commands, do NOT read, write, copy or move any files.
"""

CHARACTER = (
    "Character: young adventurer, chibi proportions, messy brown hair, red cape, brown leather armor with a "
    "diagonal strap and gold round brooch, brown gloves and boots, short sword with grey blade and gold hilt "
    "worn on the character's LEFT hip (viewer's right) in every frame."
)

INPUTS = {
    "a_none": f"Input images: none.\n{CHARACTER}\n",
    "b_anchor": (
        "Input images:\n"
        "- Image 1: IDENTITY ANCHOR. Draw exactly this character in every frame: same face, hair, cape, armor, "
        "gloves, boots, sword side, proportions, outline and palette. Do not redesign.\n"
    ),
    "c_anchor_guide": (
        "Input images:\n"
        "- Image 1: IDENTITY ANCHOR. Draw exactly this character in every frame: same face, hair, cape, armor, "
        "gloves, boots, sword side, proportions, outline and palette. Do not redesign.\n"
        "- Image 2: LAYOUT + POSE GUIDE (construction only, never draw it). 4x2 cells, dashed head-top and feet "
        "lines, one stick figure per cell. BLUE limbs = character's LEFT arm/leg (viewer's right). ORANGE limbs = "
        "character's RIGHT arm/leg (viewer's left). Use it only for leg/arm placement and cell layout; keep the "
        "motion as subtle as the guide shows.\n"
    ),
}

BODY = """
Use case: identity-preserve
Asset type: 2D game sprite sheet, pixel art walk cycle, sliced into 8 frames by a script.

Layout: 1536x1024 canvas, 4 columns x 2 rows of equal cells, frames in reading order (top row 1-4, bottom row 5-8). One character per cell, horizontally centred, feet on the same baseline in every cell, same size in every cell, clear empty gap between cells.
View: front view, walking toward the viewer, in place (no travel across the cell).

Motion (classic pixel-art walk, keep it SMALL and SMOOTH like a 16-bit RPG):
1. contact_L: left foot slightly forward, both feet on the ground
2. down_L: body 1 pixel lower, weight on left foot
3. pass_R: right foot passes under the body, lifted at most 2 pixels, body 1 pixel higher
4. up_R: right foot reaching forward
5. contact_R: right foot slightly forward, both feet on the ground
6. down_R: body 1 pixel lower, weight on right foot
7. pass_L: left foot passes, lifted at most 2 pixels, body 1 pixel higher
8. up_L: left foot reaching forward
Rules: body bob is exactly 1 pixel; no high knee lifts, no marching; arms swing slightly opposite to the legs; the cape trails the body by one frame and sways slightly; head, torso and outfit keep the same pixel size in every frame; frame 8 must flow into frame 1 and must not look the same as frame 1; all 8 frames slightly different.

Style: crisp hard-edged pixel art, limited palette, 1px dark outline, no anti-aliasing, no blur, no dithering noise, all pixels on one consistent square grid.
Background: perfectly flat solid magenta #FF00FF over the whole canvas, edge to edge.
Avoid: stick figures, coloured guide limbs, grid lines, cell borders, dashed lines, labels, numbers, text, shadows, ground plane, gradients, vignette, extra props, extra characters, mirrored frames.
"""


def main() -> None:
    OUT.mkdir(exist_ok=True)
    for name, inputs in INPUTS.items():
        (OUT / f"{name}.md").write_text(HEADER + "\n" + inputs + BODY, encoding="utf-8")
        print(OUT / f"{name}.md")


if __name__ == "__main__":
    main()
