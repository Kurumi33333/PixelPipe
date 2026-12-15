"""Finish a converted animation into clean low-res pixel art.

Ported from the experiment `local/preview/finish_try.py` with ONE change: the outline is one colour
shared by the whole character (the darkest colour of the palette in use) instead of every edge pixel
darkened on its own, so the finish step never adds a colour to the palette.

Steps, on RGBA uint8 frames (all frames of one call share the palette):
  a) one palette for the call: merge down to <= `max_colors` (OKLab, population weighted), or snap to
     `palette` when the caller locks one (a locked palette is never merged: it is the character's identity)
  b) drop isolated single-pixel specks (four equal opaque neighbours of another colour win)
  c) every opaque pixel touching transparency (4-neighbour) takes the shared outline colour
  d) alpha becomes binary (>= 128 -> 255, else 0)

Pure numpy / Pillow; `convert` is imported lazily inside the helpers (convert imports this module).
"""
from __future__ import annotations

import numpy as np


def opaque(rgba: np.ndarray) -> np.ndarray:
    """Soft alpha counts as drawn (the conversion may still hand over anti-aliased edges)."""
    return rgba[..., 3] >= 128


def _unique_rgb(rgba: np.ndarray) -> np.ndarray:
    mask = opaque(rgba)
    if not mask.any():
        return np.zeros((0, 3), np.uint8)
    return np.unique(rgba[..., :3][mask], axis=0)


def _darkest(palette: np.ndarray | None) -> np.ndarray | None:
    """The darkest palette colour by OKLab lightness: the one shared outline colour of the character."""
    if palette is None or not len(palette):
        return None
    from .convert import oklab

    return np.asarray(palette)[int(np.argmin(oklab(palette)[:, 0]))].astype(np.uint8)


def frames_palette(frames: list[np.ndarray]) -> np.ndarray:
    """The colours a set of frames actually uses, darkest last (so `palette[-1]` is the outline colour)."""
    cols = [c for c in (_unique_rgb(f) for f in frames) if len(c)]
    if not cols:
        return np.zeros((0, 3), np.uint8)
    from .convert import oklab

    pal = np.unique(np.concatenate(cols), axis=0)
    return pal[np.argsort(-oklab(pal)[:, 0])].astype(np.uint8)


def _snap(frames: list[np.ndarray], palette: np.ndarray) -> list[np.ndarray]:
    """Every opaque pixel to the perceptually nearest palette colour; alpha becomes binary."""
    from .convert import snap_to_palette

    out = []
    for f in frames:
        mask = opaque(f)
        res = np.zeros_like(f)
        if mask.any():
            cols, inv = np.unique(f[..., :3][mask], axis=0, return_inverse=True)
            idx = snap_to_palette(cols.reshape(1, -1, 3), palette).reshape(-1)
            res[..., :3][mask] = np.asarray(palette)[idx].astype(np.uint8)[inv]
            res[..., 3][mask] = 255
        out.append(res)
    return out


def _despeckle(rgba: np.ndarray) -> np.ndarray:
    """A pixel whose four neighbours are all opaque and share one colour different from its own takes
    that colour. Read from the input, written at once (no ordering artefacts)."""
    mask = opaque(rgba)
    rgb = rgba[..., :3]
    m = np.pad(mask, 1, constant_values=False)
    p = np.pad(rgb, ((1, 1), (1, 1), (0, 0)))
    up, down, left, right = p[:-2, 1:-1], p[2:, 1:-1], p[1:-1, :-2], p[1:-1, 2:]
    around = m[:-2, 1:-1] & m[2:, 1:-1] & m[1:-1, :-2] & m[1:-1, 2:]
    same = (up == down).all(-1) & (up == left).all(-1) & (up == right).all(-1)
    speck = mask & around & same & (up != rgb).any(-1)
    out = rgba.copy()
    out[..., :3][speck] = up[speck]
    return out


def interior_pixels(mask: np.ndarray) -> np.ndarray:
    """Foreground pixels with four foreground neighbours."""
    m = np.pad(mask, 1, constant_values=False)
    return mask & m[:-2, 1:-1] & m[2:, 1:-1] & m[1:-1, :-2] & m[1:-1, 2:]


def _outline(rgba: np.ndarray, colour: np.ndarray | None) -> np.ndarray:
    """Every opaque pixel with a transparent 4-neighbour becomes the one shared outline colour."""
    out = rgba.copy()
    mask = opaque(rgba)
    if colour is None or not mask.any():
        return out
    out[..., :3][mask & ~interior_pixels(mask)] = colour
    return out


def outline_frames(frames: list[np.ndarray], palette: np.ndarray | None) -> list[np.ndarray]:
    """Use the palette's darkest colour on opaque edge pixels, keeping the figure's dimensions and interior colours."""
    colour = _darkest(palette)
    return [_outline(f, colour) for f in frames]


def _binary_alpha(rgba: np.ndarray) -> np.ndarray:
    out = rgba.copy()
    out[..., 3] = np.where(opaque(rgba), 255, 0).astype(np.uint8)
    return out


def finish_frames(
    frames: list[np.ndarray],
    max_colors: int = 14,
    palette: np.ndarray | None = None,
    *,
    despeckle: bool = False,
) -> list[np.ndarray]:
    """Finish RGBA uint8 frames: one shared palette (<= `max_colors`, or the locked `palette`),
    optional speck removal, a single shared outline colour, hard alpha. The input frames are never modified."""
    if not frames:
        return []
    work = [np.array(f, dtype=np.uint8, copy=True) for f in frames]
    target = max(1, int(max_colors))
    locked = None if palette is None or not len(palette) else np.asarray(palette, dtype=np.uint8)
    if locked is not None:   # the character's own palette: snap to it, never merge it
        used = locked
    else:
        cols = [c for c in (_unique_rgb(f) for f in work) if len(c)]
        merged = np.unique(np.concatenate(cols), axis=0) if cols else np.zeros((0, 3), np.uint8)
        if len(merged) <= target:
            used = frames_palette(work)   # already within budget: keep the colours exactly
        else:
            from .convert import build_palette

            pix = np.concatenate([f[..., :3][opaque(f)] for f in work if opaque(f).any()])
            used = build_palette(pix, target).astype(np.uint8)
    if len(used):
        work = _snap(work, used)                       # (a)
    if despeckle:
        work = [_despeckle(f) for f in work]           # (b)
    colour = _darkest(used)
    work = [_outline(f, colour) for f in work]         # (c)
    return [_binary_alpha(f) for f in work]            # (d)
