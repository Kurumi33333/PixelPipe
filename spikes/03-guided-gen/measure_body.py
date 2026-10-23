"""Body-proportion check against a character bible (prototype for a G6 extension).

Per converted frame: height, head height (top -> first cape-red row), head width,
legs width (bottom 10 rows), width incl. cape. Reports the per-candidate median and
the ratios that describe build (heads tall, head/height, width/height, legs/height).

Usage: python measure_body.py characters/adventurer_01.json <benchmark_dir> <conv_dir> [<conv_dir> ...]
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image


def measure(frame: np.ndarray) -> dict | None:
    a = frame[..., 3] > 0
    r, g, b = (frame[..., i].astype(int) for i in range(3))
    red = a & (r > 130) & (g < 80) & (b < 80) & (r - g > 70)
    ys, xs = np.nonzero(a)
    if not len(ys):
        return None
    top, bot = ys.min(), ys.max()
    red_rows = np.nonzero(red[top:].any(1))[0]
    if not len(red_rows):
        return None
    neck = top + red_rows.min()

    def width(y0, y1):
        cols = np.nonzero(a[y0:y1].any(0))[0]
        return int(cols.max() - cols.min() + 1) if len(cols) else 0

    h = int(bot - top + 1)
    body = a & ~red
    cx = int(np.median(np.nonzero(body[neck:bot + 1])[1]))

    def run_width(y):
        """Width of the contiguous non-cape run through the body centre on row y."""
        row = body[y]
        if not row[cx]:
            return 0
        l = r = cx
        while l > 0 and row[l - 1]:
            l -= 1
        while r < row.size - 1 and row[r + 1]:
            r += 1
        return r - l + 1

    widths = [run_width(y) for y in range(neck, bot + 1)]
    torso_w = int(np.median(widths[: max(1, len(widths) // 2)]))
    # legs: rows from the feet upward that stay clearly narrower than the torso
    leg_len = 0
    for w in reversed(widths):
        if 0 < w < 0.7 * torso_w or w == 0:
            leg_len += 1
        else:
            break
    return {
        "height": h,
        "head_h": int(neck - top),
        "head_w": width(top, neck),
        "legs_w": width(bot - 9, bot + 1),
        "cape_w": width(neck, bot + 1),
        "torso_w": torso_w,
        "leg_len": leg_len,
    }


def ratios(m: dict) -> dict:
    return {
        "heads_tall": m["height"] / max(m["head_h"], 1),
        "head_w/height": m["head_w"] / m["height"],
        "torso_w/height": m["torso_w"] / m["height"],
        "leg_len/height": m["leg_len"] / m["height"],
        "head_w/torso_w": m["head_w"] / max(m["torso_w"], 1),
    }


def candidate_ratios(d: str) -> dict | None:
    ms = [m for p in sorted(Path(d, "frames").glob("*.png")) if (m := measure(np.asarray(Image.open(p).convert("RGBA"))))]
    if not ms:
        return None
    return ratios({k: float(np.median([m[k] for m in ms])) for k in ms[0]})


def main() -> None:
    # Target = the human-approved benchmark measured with the same method
    # (bible numbers are hand-measured and not directly comparable).
    target = candidate_ratios(sys.argv[2])
    print(f"{'target':>12s}  " + "  ".join(f"{k}={v:.2f}" for k, v in target.items()))
    for d in sys.argv[3:]:
        rt = candidate_ratios(d)
        if not rt:
            print(f"{d}: no measurable frames")
            continue
        dev = max(abs(rt[k] - target[k]) / target[k] for k in target)
        print(f"{Path(d).parent.name[-12:]:>12s}  " + "  ".join(f"{k}={v:.2f}" for k, v in rt.items()) + f"  max_dev={dev:.0%}")


if __name__ == "__main__":
    main()
