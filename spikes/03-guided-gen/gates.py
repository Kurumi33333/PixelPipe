"""Spike 1b: post-generation gates G1-G5 for a 4x2 walk sheet.

Runs the spike-2 v3 converter (process_v2.py) into <out>, then checks:
  G1 background   magenta border, flat background, no guide residue
  G2 layout       8 sprites, one per cell, not clipped
  G3 grid         shared square block size, consistent per-frame scale
  G4 baseline     feet on one line, head centred
  G5 motion       duplicate frames, jumpy steps, loop closure
Prints a table and writes <out>/gates.json.

Usage: python gates.py <sheet.png> --out <dir>
"""
import argparse
import json
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

SPIKE2 = Path(__file__).resolve().parents[1] / "02-slice-pixelize"
sys.path.insert(0, str(SPIKE2))
from process import detect_sprites  # noqa: E402
from process_v2 import edge_profiles, fit_period, magenta_mask, native_sprite_uniform  # noqa: E402

GUIDE_BLUE = np.array([40, 110, 255])
COLS, ROWS = 4, 2


def verdict(ok: bool, warn: bool = False) -> str:
    return "pass" if ok else ("warn" if warn else "fail")


def g1_background(rgb, fg, boxes):
    h, w, _ = rgb.shape
    band = np.zeros((h, w), bool)
    band[:12], band[-12:], band[:, :12], band[:, -12:] = True, True, True, True
    border_magenta = 1 - fg[band].mean()
    bg = ~fg
    bg_std = float(rgb[bg].std(axis=0).mean())
    # residue: non-magenta pixels outside the sprite boxes (dilated)
    outside = np.ones((h, w), bool)
    for x0, y0, x1, y1 in boxes:
        outside[max(y0 - 8, 0) : y1 + 8, max(x0 - 8, 0) : x1 + 8] = False
    residue = float(fg[outside].mean())
    blue = int((np.abs(rgb - GUIDE_BLUE).sum(-1) < 90).sum())
    ok = border_magenta > 0.99 and bg_std < 12 and residue < 0.002 and blue < 300
    return verdict(ok, warn=border_magenta > 0.97), {
        "border_magenta": round(float(border_magenta), 4),
        "bg_rgb_std": round(bg_std, 2),
        "residue_outside_sprites": round(residue, 5),
        "guide_blue_px": blue,
    }


def g2_layout(rgb, boxes):
    h, w, _ = rgb.shape
    cw, ch = w / COLS, h / ROWS
    cells, clipped = set(), 0
    for x0, y0, x1, y1 in boxes:
        c, r = int(((x0 + x1) / 2) // cw), int(((y0 + y1) / 2) // ch)
        cells.add((r, c))
        if x0 < c * cw + 2 or x1 > (c + 1) * cw - 2 or y0 < r * ch + 2 or y1 > (r + 1) * ch - 2:
            clipped += 1
    ok = len(boxes) == 8 and len(cells) == 8 and clipped == 0
    return verdict(ok), {"sprites": len(boxes), "distinct_cells": len(cells), "touching_cell_edge": clipped}


def g3_grid(rgb, fg, boxes):
    slices = [(slice(max(y0 - 4, 0), y1 + 4), slice(max(x0 - 4, 0), x1 + 4)) for x0, y0, x1, y1 in boxes]
    profs = [edge_profiles(rgb[s]) for s in slices]
    px, py = fit_period([p[0] for p in profs]), fit_period([p[1] for p in profs])
    sx, sy = [], []
    for (x0, y0, x1, y1), s in zip(boxes, slices):
        _, a, _ = native_sprite_uniform(rgb[s], fg[s], px, py)
        ys, xs = np.nonzero(a)
        sx.append((x1 - x0) / (xs.max() - xs.min() + 1))
        sy.append((y1 - y0) / (ys.max() - ys.min() + 1))
    square = abs(px - py) / px
    spread = (max(sx) - min(sx)) / np.mean(sx)
    ok = square < 0.02 and spread < 0.05
    return verdict(ok, warn=square < 0.05), {
        "block_px": [round(px, 3), round(py, 3)],
        "non_square": round(square, 4),
        "x_scale_spread": round(float(spread), 4),
    }


def load_frames(frames_dir: Path):
    return [np.asarray(Image.open(p)) for p in sorted(frames_dir.glob("*.png"))]


def g4_baseline(frames):
    feet, heads = [], []
    for f in frames:
        a = f[..., 3] > 0
        ys, xs = np.nonzero(a)
        feet.append(int(ys.max()))
        top = a[: ys.min() + max(1, int((ys.max() - ys.min()) * 0.3))]
        heads.append(float(np.nonzero(top)[1].mean()))
    feet_spread = max(feet) - min(feet)
    head_spread = max(heads) - min(heads)
    ok = feet_spread <= 1 and head_spread <= 2
    return verdict(ok, warn=feet_spread <= 2), {"feet_y_spread_px": feet_spread, "head_x_spread_px": round(head_spread, 2)}


def leg_signal(f):
    img = Image.fromarray(f, "RGBA")
    c = Image.new("RGBA", img.size, (0, 0, 0, 255))
    c.alpha_composite(img)
    h = img.height
    return np.asarray(c.convert("L").crop((0, int(h * 0.62), img.width, h)).filter(ImageFilter.GaussianBlur(1.2))).astype(float)


# Calibrated on the human-approved benchmark (spike 2 out_v3_reorder, order
# 1,3,6,4,8,5,2,7 @120ms): mean step 8.3, max step 12.4. Smooth = small, even steps.
SMOOTH_MEAN, SMOOTH_MAX = 10.0, 13.0
DUP_STEP = 3.0  # below this two consecutive frames read as a hold/duplicate


def _cycle_steps(D, order):
    n = len(order)
    return [D[order[i], order[(i + 1) % n]] for i in range(n)]


def smoothest_order(D):
    """Cyclic order (frame 1 fixed first) minimizing the worst step, then the sum."""
    import itertools

    n = len(D)
    return min(
        ((0,) + p for p in itertools.permutations(range(1, n))),
        key=lambda o: (max(_cycle_steps(D, o)), sum(_cycle_steps(D, o))),
    )


def g5_motion(frames):
    L = [leg_signal(f) for f in frames]
    n = len(L)
    D = np.array([[np.abs(a - b).mean() for b in L] for a in L])
    steps = _cycle_steps(D, list(range(n)))
    best = smoothest_order(D)
    best_steps = _cycle_steps(D, best)

    def smooth(s):
        return np.mean(s) <= SMOOTH_MEAN and max(s) <= SMOOTH_MAX and min(s) >= DUP_STEP

    return verdict(smooth(steps), warn=smooth(best_steps)), {
        "steps": [round(float(s), 1) for s in steps],
        "mean_step": round(float(np.mean(steps)), 1),
        "max_step": round(float(max(steps)), 1),
        "holds": [i + 1 for i, s in enumerate(steps) if s < DUP_STEP],
        "suggested_order": [i + 1 for i in best],
        "suggested_mean_step": round(float(np.mean(best_steps)), 1),
        "suggested_max_step": round(float(max(best_steps)), 1),
    }


def g6_prop_side(frames):
    """Side-specific prop check: the grey blade must stay on the same side of the
    head centre in every frame (catches the model mirroring a row)."""
    sides = []
    for f in frames:
        a = f[..., 3] > 0
        rgb = f[..., :3].astype(int)
        grey = a & (rgb.max(-1) - rgb.min(-1) < 40) & (rgb.mean(-1) > 140)
        ys, xs = np.nonzero(a)
        top = a[: ys.min() + max(1, int((ys.max() - ys.min()) * 0.3))]
        head_x = np.nonzero(top)[1].mean()
        gx = np.nonzero(grey)[1]
        sides.append(0 if len(gx) < 3 else int(np.sign(gx.mean() - head_x)))
    known = [s for s in sides if s]
    majority = max(set(known), key=known.count) if known else 0
    flipped = [i + 1 for i, s in enumerate(sides) if s and s != majority]
    missing = [i + 1 for i, s in enumerate(sides) if not s]
    return verdict(not flipped and not missing, warn=not flipped), {
        "blade_side_per_frame": sides,
        "flipped_frames": flipped,
        "missing_frames": missing,
    }


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("sheet", type=Path)
    ap.add_argument("--out", type=Path, required=True)
    args = ap.parse_args()

    rgb = np.asarray(Image.open(args.sheet).convert("RGB")).astype(int)
    fg = ~magenta_mask(rgb)
    boxes = detect_sprites(fg)
    report = {"sheet": str(args.sheet)}
    report["G1_background"] = g1_background(rgb, fg, boxes)
    report["G2_layout"] = g2_layout(rgb, boxes)
    if report["G2_layout"][0] != "fail":
        report["G3_grid"] = g3_grid(rgb, fg, boxes)
        subprocess.run(
            [sys.executable, str(SPIKE2 / "process_v2.py"), str(args.sheet), "--out", str(args.out)],
            check=True, capture_output=True,
        )
        frames = load_frames(args.out / "frames")
        report["G4_baseline"] = g4_baseline(frames)
        report["G5_motion"] = g5_motion(frames)
        report["G6_prop_side"] = g6_prop_side(frames)

    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "gates.json").write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"== {args.sheet}")
    for k, v in report.items():
        if k != "sheet":
            print(f"  {k:14s} {v[0].upper():5s} {json.dumps(v[1], ensure_ascii=False)}")


if __name__ == "__main__":
    main()
