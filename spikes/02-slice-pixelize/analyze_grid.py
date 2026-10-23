"""Estimate the pseudo-pixel grid (period + phase) of a generated pixel-art image.

Color edges in pixel art sit on block boundaries, so the column/row edge-energy
profile should be periodic. We score candidate periods by folding the profile.
"""
import sys

import numpy as np
from PIL import Image


def edge_profile(a: np.ndarray, axis: int) -> np.ndarray:
    d = np.abs(np.diff(a, axis=axis)).sum(axis=2)
    return d.sum(axis=0 if axis == 1 else 1)


def fold_score(profile: np.ndarray, period: float) -> tuple[float, float]:
    """Fraction of edge energy concentrated near the best phase for this period."""
    idx = np.arange(len(profile)) + 0.5  # diff i sits between pixel i and i+1
    phase = (idx % period) / period
    bins = 32
    hist = np.bincount((phase * bins).astype(int) % bins, weights=profile, minlength=bins)
    best = hist.argmax()
    window = [(best + k) % bins for k in (-1, 0, 1)]
    return hist[window].sum() / hist.sum(), (best + 0.5) / bins * period


def main(path: str, region: tuple | None = None) -> None:
    a = np.asarray(Image.open(path).convert("RGB")).astype(int)
    if region:
        x0, y0, x1, y1 = region
        a = a[y0:y1, x0:x1]
    for axis, name in ((1, "x"), (0, "y")):
        prof = edge_profile(a, axis)
        periods = np.arange(3.0, 10.01, 0.02)
        flat = np.ones_like(prof, dtype=float)
        # Normalize by a flat profile's score so integer periods (which alias into
        # few phase bins) don't win trivially.
        scores = [
            (fold_score(prof, p)[0] / fold_score(flat, p)[0], fold_score(prof, p)[1])
            for p in periods
        ]
        top = sorted(zip(periods, scores), key=lambda t: -t[1][0])[:5]
        print(f"{name}: (1.0 = no periodicity)")
        for p, (s, ph) in top:
            print(f"   period {p:.2f}  concentration {s:.3f}  phase {ph:.2f}")


if __name__ == "__main__":
    reg = tuple(int(v) for v in sys.argv[2:6]) if len(sys.argv) >= 6 else None
    main(sys.argv[1], reg)
