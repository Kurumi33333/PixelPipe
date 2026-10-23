"""Spike 1b: deterministic guide images for guided sprite-sheet generation.

  anchor.png  identity anchor: native-res master sprite, upscaled, on magenta
  guide.png   layout + pose guide: 4x2 cells, baseline / head-top lines, and a
              colour-coded stick figure per cell (LEFT limbs blue, RIGHT orange)

Usage: python guides.py --anchor-src <native_rgba.png> [--out guides]
"""
import argparse
import json
import math
from pathlib import Path

from PIL import Image, ImageDraw

W, H = 1536, 1024
COLS, ROWS = 4, 2
CELL_W, CELL_H = W // COLS, H // ROWS
BLOCK = 6  # target pseudo-pixel size in the generated image
NATIVE_H = 64  # target character height in pixel-art pixels
CHAR_H = BLOCK * NATIVE_H  # 384
BASELINE = CELL_H - 56  # feet line inside a cell
HEAD_TOP = BASELINE - CHAR_H

MAGENTA = (255, 0, 255)
LINE = (120, 0, 120)
LEFT = (40, 110, 255)  # character's left limbs
RIGHT = (255, 140, 0)  # character's right limbs
BODY = (90, 90, 90)

# Motion amplitudes in native pixels. Spike 1b used bob 2 / lift 9 / fwd 2.5 / knee 4
# and read as marching; handbook §6.6 says bob 1, front-view foot lift <= 2.
AMP = {"bob": 2.0, "lift": 9.0, "fwd": 2.5, "knee": 4.0, "arm": 2.0}


def walk_pose(i: int, n: int = 8) -> dict:
    """Front-view walk keyframe i of n. t=0: left foot forward contact.
    Forward foot sits lower on screen (closer to camera); the passing foot lifts;
    body bobs up at passing positions; arms swing opposite to legs."""
    t = 2 * math.pi * i / n
    return {
        "frame": i + 1,
        "name": ["contact_L", "down_L", "pass_R", "up_R", "contact_R", "down_R", "pass_L", "up_L"][i],
        "left_foot_fwd": math.cos(t),  # +1 = forward
        "right_foot_fwd": -math.cos(t),
        "left_foot_lift": max(0.0, -math.sin(t)),  # lifts while passing
        "right_foot_lift": max(0.0, math.sin(t)),
        "bob": abs(math.sin(t)),  # 0 at contacts, 1 at passing
        "left_arm_fwd": -math.cos(t),
        "right_arm_fwd": math.cos(t),
    }


def draw_stick(d: ImageDraw.ImageDraw, cx: int, p: dict) -> None:
    s = CHAR_H / 64  # one native pixel in image px
    bob = -p["bob"] * AMP["bob"] * s
    head_r = 11 * s
    head_cy = HEAD_TOP + head_r + bob
    neck = head_cy + head_r
    hip_y = HEAD_TOP + 40 * s + bob
    shoulder_y = neck + 3 * s
    w = int(3 * s)

    d.ellipse([cx - head_r, head_cy - head_r, cx + head_r, head_cy + head_r], outline=BODY, width=w)
    d.line([cx, neck, cx, hip_y], fill=BODY, width=w)
    d.line([cx - 8 * s, shoulder_y, cx + 8 * s, shoulder_y], fill=BODY, width=w)
    d.line([cx - 5 * s, hip_y, cx + 5 * s, hip_y], fill=BODY, width=w)

    # Character's left is on the viewer's right in a front view.
    for side, sign, col in (("left", 1, LEFT), ("right", -1, RIGHT)):
        hip_x = cx + sign * 5 * s
        fwd, lift = p[f"{side}_foot_fwd"], p[f"{side}_foot_lift"]
        foot_y = BASELINE + fwd * AMP["fwd"] * s - lift * AMP["lift"] * s
        knee_y = (hip_y + foot_y) / 2 - lift * AMP["knee"] * s
        foot_x = hip_x + sign * 1 * s
        knee_x = hip_x + sign * (1 + lift * AMP["knee"] / 2) * s
        d.line([hip_x, hip_y, knee_x, knee_y, foot_x, foot_y], fill=col, width=w, joint="curve")
        d.line([foot_x - 3 * s, foot_y, foot_x + 3 * s, foot_y], fill=col, width=w)  # foot
        sh_x = cx + sign * 8 * s
        arm = p[f"{side}_arm_fwd"]
        hand_y = shoulder_y + 14 * s - arm * AMP["arm"] * s
        hand_x = sh_x + sign * (2 + arm * 1) * s
        d.line([sh_x, shoulder_y, hand_x, hand_y], fill=col, width=w)


def make_guide(out: Path) -> list[dict]:
    img = Image.new("RGB", (W, H), MAGENTA)
    d = ImageDraw.Draw(img)
    poses = []
    for r in range(ROWS):
        for c in range(COLS):
            i = r * COLS + c
            x0, y0 = c * CELL_W, r * CELL_H
            d.rectangle([x0 + 2, y0 + 2, x0 + CELL_W - 3, y0 + CELL_H - 3], outline=LINE, width=2)
            for y, dash in ((y0 + BASELINE, 12), (y0 + HEAD_TOP, 6)):
                for x in range(x0 + 20, x0 + CELL_W - 20, dash * 2):
                    d.line([x, y, x + dash, y], fill=LINE, width=2)
            p = walk_pose(i)
            poses.append(p)
            # draw_stick works in cell-local coordinates; paste the cell in place
            sub = Image.new("RGB", (CELL_W, CELL_H), MAGENTA)
            draw_stick(ImageDraw.Draw(sub), CELL_W // 2, p)
            stick = Image.eval(sub.convert("L"), lambda v: 0)
            stick.paste(255, mask=Image.eval(sub.getchannel("G"), lambda v: 255 if v > 0 else 0))
            img.paste(sub, (x0, y0), stick)
    img.save(out)
    return poses


def make_anchor(src: Path, out: Path) -> None:
    """Upscale a native sprite (integer nearest) to ~80% of a 1024 canvas, centred on magenta."""
    sprite = Image.open(src).convert("RGBA")
    sprite = sprite.crop(sprite.getbbox())
    scale = (1024 - 200) // sprite.height
    big = sprite.resize((sprite.width * scale, sprite.height * scale), Image.NEAREST)
    canvas = Image.new("RGBA", (1024, 1024), MAGENTA + (255,))
    canvas.alpha_composite(big, ((1024 - big.width) // 2, (1024 - big.height) // 2))
    canvas.convert("RGB").save(out)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--anchor-src", type=Path, required=True)
    ap.add_argument("--out", type=Path, default=Path(__file__).parent / "guides")
    ap.add_argument("--name", default="guide")
    for k, v in AMP.items():
        ap.add_argument(f"--{k}", type=float, default=v)
    args = ap.parse_args()
    for k in AMP:
        AMP[k] = getattr(args, k)
    args.out.mkdir(parents=True, exist_ok=True)
    make_anchor(args.anchor_src, args.out / "anchor.png")
    poses = make_guide(args.out / f"{args.name}.png")
    spec = {
        "canvas": [W, H], "grid": [COLS, ROWS], "cell": [CELL_W, CELL_H],
        "block_px": BLOCK, "native_height": NATIVE_H,
        "baseline_y_in_cell": BASELINE, "head_top_y_in_cell": HEAD_TOP,
        "amplitudes_native_px": AMP,
        "poses": poses,
    }
    (args.out / f"{args.name}_spec.json").write_text(json.dumps(spec, indent=2), encoding="utf-8")
    print(f"wrote {args.out}")


if __name__ == "__main__":
    main()
