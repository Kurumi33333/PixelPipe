"""Cut named props / tiles out of a concept board: parchment background -> transparent, trimmed, saved as RGBA PNG.

    python scripts/slice_board.py <board.webp> <slices.json> <out_dir>

slices.json: {"house_small": [x0, y0, x1, y1], ...} in board pixel coordinates. A box with a 5th element "tile" keeps
the full rectangle (terrain tiles) instead of removing the background.
"""
from __future__ import annotations

import json
import sys
from collections import deque
from pathlib import Path

import numpy as np
from PIL import Image


def label(mask: np.ndarray) -> np.ndarray:
    """4-connected component labels (0 = background)."""
    h, w = mask.shape
    lab = np.zeros((h, w), np.int32)
    n = 0
    for y0 in range(h):
        for x0 in range(w):
            if mask[y0, x0] and not lab[y0, x0]:
                n += 1; lab[y0, x0] = n
                q = deque([(y0, x0)])
                while q:
                    y, x = q.popleft()
                    for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                        ny, nx = y + dy, x + dx
                        if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and not lab[ny, nx]:
                            lab[ny, nx] = n; q.append((ny, nx))
    return lab


def cut(rgb: np.ndarray, tol: float = 34.0) -> np.ndarray:
    """Flood-fill from the box border over pixels close to the border's background colour; fill becomes alpha 0."""
    h, w, _ = rgb.shape
    border = np.concatenate([rgb[0], rgb[-1], rgb[:, 0], rgb[:, -1]]).astype(np.float32)
    bg = np.median(border, axis=0)
    near = np.linalg.norm(rgb.astype(np.float32) - bg, axis=2) <= tol
    seen = np.zeros((h, w), bool)
    q: deque[tuple[int, int]] = deque()
    for x in range(w):
        for y in (0, h - 1):
            if near[y, x] and not seen[y, x]:
                seen[y, x] = True; q.append((y, x))
    for y in range(h):
        for x in (0, w - 1):
            if near[y, x] and not seen[y, x]:
                seen[y, x] = True; q.append((y, x))
    while q:
        y, x = q.popleft()
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            ny, nx = y + dy, x + dx
            if 0 <= ny < h and 0 <= nx < w and near[ny, nx] and not seen[ny, nx]:
                seen[ny, nx] = True; q.append((ny, nx))
    # enclosed holes (arch openings, bridge arches): bg-coloured regions not connected to the border, big enough to be a gap
    hole = near & ~seen
    lab = label(hole)
    for i in range(1, lab.max() + 1):
        if (lab == i).sum() >= 90:
            seen |= lab == i
    keep = ~seen
    # defringe: drop bg-coloured pixels hugging the cut edge (anti-aliased halo), then trim one more pixel
    dist = np.linalg.norm(rgb.astype(np.float32) - bg, axis=2)
    for _ in range(3):
        edge = np.zeros_like(keep)
        edge[1:] |= ~keep[:-1]; edge[:-1] |= ~keep[1:]; edge[:, 1:] |= ~keep[:, :-1]; edge[:, :-1] |= ~keep[:, 1:]
        keep &= ~(edge & (dist <= tol * 2.4))
    edge = np.zeros_like(keep)
    edge[1:] |= ~keep[:-1]; edge[:-1] |= ~keep[1:]; edge[:, 1:] |= ~keep[:, :-1]; edge[:, :-1] |= ~keep[:, 1:]
    keep &= ~edge
    return np.dstack([rgb, np.where(keep, 255, 0).astype(np.uint8)])


def dilate(m: np.ndarray, r: int = 2) -> np.ndarray:
    out = m.copy()
    for _ in range(r):
        n = out.copy()
        n[1:] |= out[:-1]; n[:-1] |= out[1:]; n[:, 1:] |= out[:, :-1]; n[:, :-1] |= out[:, 1:]
        out = n
    return out


def main(board: str, slices: str, out: str) -> None:
    img = Image.open(board).convert("RGB")
    out_dir = Path(out); out_dir.mkdir(parents=True, exist_ok=True)
    for name, box in json.loads(Path(slices).read_text(encoding="utf-8")).items():
        crop = img.crop(tuple(box[:4]))
        if len(box) > 4 and box[4] == "tile":
            crop.convert("RGBA").save(out_dir / f"{name}.png")
            continue
        arr = cut(np.asarray(crop))
        if len(box) > 4 and box[4] == "split":      # several loose objects in one box -> name_0, name_1, ...
            lab = label(arr[..., 3] > 0)
            for i in range(1, lab.max() + 1):
                m = (lab == i) & (arr[..., 3] > 0)
                if m.sum() < 150:
                    continue
                part = arr.copy(); part[..., 3] = np.where(m, 255, 0)
                im = Image.fromarray(part); im = im.crop(im.getchannel("A").getbbox())
                im.save(out_dir / f"{name}_{i}.png"); print(f"{name}_{i}", im.size)
            continue
        rgba = Image.fromarray(arr)
        bbox = rgba.getchannel("A").getbbox()
        if bbox:
            rgba = rgba.crop(bbox)
        rgba.save(out_dir / f"{name}.png")
        print(name, rgba.size)


if __name__ == "__main__":
    main(*sys.argv[1:4])
