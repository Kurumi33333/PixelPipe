"""Spike 1: measure a generated sprite sheet (size, background, grid via projections)."""
import sys
from pathlib import Path

import numpy as np
from PIL import Image


def runs(mask_1d: np.ndarray, min_len: int) -> list[tuple[int, int]]:
    """Return [start, stop) spans where mask_1d is True, ignoring short spans."""
    spans, start = [], None
    for i, v in enumerate(np.append(mask_1d, False)):
        if v and start is None:
            start = i
        elif not v and start is not None:
            if i - start >= min_len:
                spans.append((start, i))
            start = None
    return spans


def measure(path: Path) -> None:
    raw = Image.open(path)
    a = np.asarray(raw.convert("RGB")).astype(int)
    h, w, _ = a.shape
    print(f"== {path.name}: {w}x{h} mode={raw.mode}")

    dist = np.abs(a - np.array([255, 0, 255])).sum(axis=2)
    bg = dist < 120
    fg = ~bg
    print(f"   magenta-ish background: {bg.mean():.1%}")
    print(f"   corner colors: {[tuple(a[y, x]) for y in (0, -1) for x in (0, -1)]}")

    row_bands = runs(fg.sum(axis=1) > 2, min_len=h // 20)
    print(f"   row bands: {len(row_bands)} -> {row_bands}")
    for r, (y0, y1) in enumerate(row_bands, 1):
        band = fg[y0:y1]
        cols = runs(band.sum(axis=0) > 2, min_len=w // 40)
        print(f"   row {r} (y {y0}-{y1}, h={y1 - y0}): {len(cols)} sprites")
        for c, (x0, x1) in enumerate(cols, 1):
            cell = band[:, x0:x1]
            ys = np.where(cell.any(axis=1))[0]
            print(
                f"      #{c}: x {x0}-{x1} w={x1 - x0}  top={y0 + ys[0]} feet={y0 + ys[-1]}"
            )

    uniq = len(np.unique(a[fg].reshape(-1, 3), axis=0))
    print(f"   unique colors in foreground: {uniq}")


if __name__ == "__main__":
    for p in sys.argv[1:]:
        measure(Path(p))
