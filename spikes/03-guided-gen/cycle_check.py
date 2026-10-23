"""Walk-cycle completeness check (prototype G5b).

For each frame, a signed left/right asymmetry of the lower body and of the arms:
  legs: centroid-y of the left half of the leg region minus the right half
        (the forward/lower foot pulls its side's centroid down)
  arms: same on the arm band (shoulder .. hip)
A complete front-view walk alternates: the signal must swing clearly to BOTH signs
(left step and right step) and, in playback order, change sign exactly twice per loop.

Usage: python cycle_check.py <sheet_dir_with_walk_s_sheet.png> [...]
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image


def frames_of(sheet: Path):
    im = Image.open(sheet).convert("RGBA")
    cw = im.width // 8
    return [np.asarray(im.crop((i * cw, 0, (i + 1) * cw, im.height))) for i in range(8)]


def side_signal(f: np.ndarray, y0f: float, y1f: float) -> float:
    a = f[..., 3] > 0
    ys, xs = np.nonzero(a)
    top, bot = ys.min(), ys.max()
    h = bot - top + 1
    y0, y1 = int(top + h * y0f), int(top + h * y1f) + 1
    cx = np.median(xs[(ys >= top) & (ys < top + h * 0.3)])  # head centre
    band = a[y0:y1]
    by, bx = np.nonzero(band)
    left, right = by[bx < cx], by[bx >= cx]
    if not len(left) or not len(right):
        return 0.0
    return float(left.mean() - right.mean())


def sign_changes(v, eps):
    s = [np.sign(x) if abs(x) > eps else 0 for x in v]
    s = [x for x in s if x != 0]
    if len(s) < 2:
        return 0
    return sum(1 for i in range(len(s)) if s[i] != s[(i + 1) % len(s)])


def check(d: Path) -> dict:
    """Legs only: the arm band signal turned out too weak to be informative."""
    v = [side_signal(f, 0.72, 1.0) for f in frames_of(d / "walk_s_sheet.png")]
    pos, neg = max(v), -min(v)
    eps = 0.3 * max(pos, neg)
    n_pos = sum(x > eps for x in v)
    n_neg = sum(x < -eps for x in v)
    amp_balance = min(pos, neg) / max(pos, neg) if max(pos, neg) else 0
    dur_balance = min(n_pos, n_neg) / max(n_pos, n_neg) if max(n_pos, n_neg) else 0
    sc = sign_changes(v, eps)
    ok = sc == 2 and amp_balance >= 0.7 and dur_balance >= 0.6
    print(
        f"  legs: {' '.join(f'{x:+.1f}' for x in v)}  step L/R amplitude balance={amp_balance:.2f}"
        f"  frames L/R={n_pos}/{n_neg}  sign_changes={sc}  -> {'COMPLETE' if ok else 'incomplete'}"
    )
    return {"amp_balance": amp_balance, "dur_balance": dur_balance, "sign_changes": sc, "complete": ok}


def leg_signals(frames) -> list[float]:
    return [side_signal(f, 0.72, 1.0) for f in frames]


def is_complete(v) -> tuple[bool, float]:
    pos, neg = max(v), -min(v)
    if max(pos, neg) <= 0:
        return False, 0.0
    eps = 0.3 * max(pos, neg)
    n_pos, n_neg = sum(x > eps for x in v), sum(x < -eps for x in v)
    amp = min(pos, neg) / max(pos, neg)
    dur = min(n_pos, n_neg) / max(n_pos, n_neg) if max(n_pos, n_neg) else 0
    return sign_changes(v, eps) == 2 and amp >= 0.7 and dur >= 0.6, amp


def cycle_aware_order(frames, D, top_k: int = 200):
    """Among the smoothest cyclic orders (frame 1 fixed), return the first whose
    leg signal forms a complete left/right cycle; fall back to the smoothest."""
    import itertools

    n = len(frames)
    v = leg_signals(frames)

    def steps(o):
        return [D[o[i]][o[(i + 1) % n]] for i in range(n)]

    ranked = sorted(((0,) + p for p in itertools.permutations(range(1, n))), key=lambda o: (max(steps(o)), sum(steps(o))))
    for o in ranked[:top_k]:
        ok, _ = is_complete([v[i] for i in o])
        if ok:
            return list(o), True
    return list(ranked[0]), False


if __name__ == "__main__":
    for p in sys.argv[1:]:
        print(Path(p).parent.name if Path(p).name.startswith("conv") else Path(p).name)
        check(Path(p))
