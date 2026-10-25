"""Animated previews of every pose guide, for acceptance: one GIF per humanoid motion, the four directions side by side
(front · left · right · back), played at the clip's own frame time. Drawn exactly as the pipeline draws the guide sheets.

    uv run --project ../../backend python guide_gifs.py      # -> docs/pose_guides/<motion>.gif
"""
import json
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "backend"))
from pixelpipe.imaging import poseguide as pg  # noqa: E402

OUT = ROOT / "docs" / "pose_guides"
DIRS = [("s", "正面"), ("w", "左面"), ("e", "右面"), ("n", "背面")]
CELL = (240, 320)


def font(px):
    for f in ("msyh.ttc", "simhei.ttf"):
        try:
            return ImageFont.truetype(f, px)
        except OSError:
            pass
    return ImageFont.load_default()


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    clips = json.loads((ROOT / "projects" / "echo" / "project.json").read_text(encoding="utf-8"))["animation_sets"]["humanoid_main"]
    f_title, f_dir = font(20), font(16)
    for c in clips:
        name = c.get("pose_guide")
        if not name:
            continue
        n = c["frames"]
        frames = []
        for i in range(n):
            img = Image.new("RGB", (CELL[0] * 4, CELL[1] + 64), (32, 32, 36))
            d = ImageDraw.Draw(img)
            d.text((12, 8), f"{c['label']} {c['clip']} · 第 {i + 1}/{n} 帧 · {c['ms']}ms{' · 循环' if c['loop'] else ''}", fill=(235, 235, 235), font=f_title)
            for k, (dr, label) in enumerate(DIRS):
                cell = pg.draw_cell(i, dr, CELL, n=n, legs_only=name.endswith("_legs"), limbs=name.endswith(("_limbs", "_body")),
                                    body=name.endswith("_body"), motion=pg.motion_of(name))
                img.paste(cell, (k * CELL[0], 64))
                d.text((k * CELL[0] + 8, 40), label, fill=(200, 200, 200), font=f_dir)
            frames.append(img)
        # one-shots hold the last frame so the end pose reads before the GIF starts over
        durations = [c["ms"]] * n if c["loop"] else [c["ms"]] * (n - 1) + [600]
        frames[0].save(OUT / f"{c['clip']}.gif", save_all=True, append_images=frames[1:], duration=durations, loop=0, disposal=2)
        print(c["clip"], name, n)


if __name__ == "__main__":
    main()
