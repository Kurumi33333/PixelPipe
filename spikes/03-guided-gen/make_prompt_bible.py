"""Spike 1e: render the simple walk prompt with a fixed character bible (no image inputs).

Usage: python make_prompt_bible.py characters/adventurer_01.json > prompts_1e/walk_s_bible.md
"""
import json
import sys
from pathlib import Path

HEADER = """Call your built-in image generation tool exactly ONCE, then reply "done" and stop.
The generated image may not be shown back to you; that is expected. Do NOT call the tool again, do NOT retry.
Do NOT run any shell commands, do NOT read, write, copy or move any files.
"""

LAYOUT = """
Image content: a pixel-art sprite sheet for a 2D game.
- Animation: walk cycle, facing the viewer (front / south view), 8 frames.
- Layout: a strict grid of 4 columns x 2 rows, all cells the same size. Frame order left-to-right, top row first (frames 1-4 on top, 5-8 on bottom). One character per cell, centered, feet on the same baseline in every cell, same size in every cell. Clear empty gap between cells.
- Style: crisp hard-edged pixels, limited palette, dark 1px outline, no anti-aliasing, no blur.
- Background: solid flat magenta #FF00FF everywhere, no gradient, no shadows on the ground, no text, no labels, no grid lines, no borders.
- Image aspect: landscape, roughly 3:2.
"""


def character_block(c: dict) -> str:
    b, look = c["body"], c["look"]
    lines = [
        "Character (keep EXACTLY this design and body in every frame):",
        f"- Body: {b['build']}. About {b['height_native_px']} pixel-art pixels tall, {b['heads_tall']} heads tall.",
        f"- Proportions: head about {b['head']['height_px']}px tall and {b['head']['width_px']}px wide ({b['head']['note']}); "
        f"shoulders including arms about {b['shoulders_with_arms_px']}px wide; both legs together about {b['legs_together_px']}px wide; "
        f"about {b['with_cape_px']}px wide including the cape.",
    ]
    lines += [f"- {k.capitalize()}: {v}" for k, v in look.items()]
    lines.append(f"- Palette: {c['palette']}")
    lines.append(f"- Never add: {', '.join(c['forbidden'])}.")
    return "\n".join(lines) + "\n"


def main() -> None:
    c = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
    sys.stdout.write(HEADER + "\n" + character_block(c) + LAYOUT)


if __name__ == "__main__":
    main()
