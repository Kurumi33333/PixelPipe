"""A walk video on a flat colour background -> a real-pixel frame loop (handbook §114, §115).

The generator draws "pixel art" on a grid ~4.5 video px per art pixel. We key the background, measure one shared box for the whole
clip, sample that grid with a cell median (so the result is real pixels, not a resize), find the loop period from the silhouettes,
take N evenly spaced frames of one loop, then clean after pixelising: drop the background-tinted fringe, one shared palette.
Each stage is announced through `on_stage(name)`; a clip that cannot be used raises VideoError with a short code.
"""
from __future__ import annotations

from typing import Callable

import cv2
import numpy as np

STAGES = ("extract", "loop", "pixelize", "clean")


class VideoError(Exception):
    """code: BG (background not flat) | EDGE (figure touches the frame) | LOOP (no repeating cycle) | SHORT (too few frames)"""
    def __init__(self, code: str, msg: str):
        super().__init__(msg)
        self.code = code


def _biggest(m: np.ndarray) -> np.ndarray:
    n, lab, st, _ = cv2.connectedComponentsWithStats(m.astype(np.uint8))
    return lab == 1 + int(np.argmax(st[1:, 4])) if n > 1 else m


def _tint(px_bgr: np.ndarray, bg: np.ndarray) -> np.ndarray:
    """How much a colour leans towards the background hue: cosine of the chroma directions (0 = not at all)."""
    p = px_bgr.astype(float) - px_bgr.astype(float).mean(axis=2, keepdims=True)
    b = bg - bg.mean()
    return (p @ b) / (np.linalg.norm(p, axis=2) * np.linalg.norm(b) + 1e-6)


def read_frames(video: str) -> list[np.ndarray]:
    cap = cv2.VideoCapture(str(video))
    out = []
    while True:
        ok, f = cap.read()
        if not ok:
            break
        out.append(f)
    cap.release()
    return out


def detect_scale(ims: list[np.ndarray], box: tuple[int, int, int, int], lo: float = 4.0, hi: float = 5.6) -> tuple[float, float]:
    """Video px per art pixel (x, y). The grid's phase differs from frame to frame, so each frame is fitted on its own (a comb on
    the edge energy of one axis) and the median over frames is taken; x and y apart, the generator's grid is not exactly square."""
    x0, y0, x1, y1 = box
    cands = np.arange(lo, hi, .01)

    def fit(g):
        mean = g.mean() + 1e-6
        sc = [max(g[np.arange(ph, len(g) - 1, s).round().astype(int)].mean() for ph in np.arange(0, s, .25)) / mean for s in cands]
        return cands[int(np.argmax(sc))]
    sel = ims[:: max(1, len(ims) // 10)][:10]
    xs, ys = [], []
    for f in sel:
        c = f[y0:y1, x0:x1].astype(np.float32)
        xs.append(fit(np.abs(np.diff(c, axis=1)).sum((0, 2))))
        ys.append(fit(np.abs(np.diff(c, axis=0)).sum((1, 2))))
    sx, sy = float(np.median(xs)), float(np.median(ys))
    if abs(sx - sy) < .1 * (sx + sy) / 2:   # the generator's grid is square; two noisy fits of it are better as one
        sx = sy = (sx + sy) / 2
    return round(sx, 2), round(sy, 2)


def fit_phase(im, box: tuple[int, int, int, int], sx: float, sy: float) -> tuple[float, float]:
    """Where this frame's own art grid starts inside the box (the grid slides from frame to frame, so one fixed grid for the
    whole clip straddles two art pixels in most frames and the result jitters)."""
    x0, y0, x1, y1 = box
    cs = [i[y0:y1, x0:x1].astype(np.float32) for i in (im if isinstance(im, list) else [im])]   # several frames: their evidence adds up

    def fit(g, s):
        ph = np.arange(0, s, .25)
        return float(ph[int(np.argmax([g[np.arange(p, len(g) - 1, s).round().astype(int)].mean() for p in ph]))])
    return fit(sum(np.abs(np.diff(c, axis=1)).sum((0, 2)) for c in cs), sx), fit(sum(np.abs(np.diff(c, axis=0)).sum((1, 2)) for c in cs), sy)


def register(ims: list[np.ndarray], masks: list[np.ndarray], ref: int, need: set[int], band: tuple[float, float] = (.25, .6)) -> list[np.ndarray]:
    """Moves every frame so the torso of the figure sits where it does in frame `ref` (sub-pixel phase correlation on the body
    between shoulders and hips; the head and the legs are what moves, so they are left out). The generator redraws the figure each
    frame and it wanders a few video pixels; a fixed pixel grid on top of that wanders across the art pixels and the loop flickers."""
    H, W = ims[0].shape[:2]
    bx, by, bw, bh = cv2.boundingRect(masks[ref].astype(np.uint8))
    y0, y1 = by + int(bh * band[0]), by + int(bh * band[1])
    x0, x1 = max(bx - 16, 0), min(bx + bw + 16, W)
    win = cv2.createHanningWindow((x1 - x0, y1 - y0), cv2.CV_32F)

    def patch(i, m):
        g = cv2.cvtColor(ims[i], cv2.COLOR_BGR2GRAY).astype(np.float32)
        g = np.where(m, g, g[m].mean() if m.any() else 0).astype(np.float32)
        return g[y0:y1, x0:x1]
    ref_patch = patch(ref, masks[ref])
    out = []
    for i, im in enumerate(ims):
        if i == ref or i not in need:
            out.append(im)
            continue
        (dx, dy), _ = cv2.phaseCorrelate(ref_patch, patch(i, masks[i]), win)
        if abs(dx) > 40 or abs(dy) > 40:   # nonsense: leave the frame where it is
            out.append(im)
            continue
        out.append(cv2.warpAffine(im, np.float32([[1, 0, -dx], [0, 1, -dy]]), (W, H), flags=cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE))
    return out


def align_frames(out: list[np.ndarray], max_dx: int = 3, max_dy: int = 2) -> list[int]:
    """Whole-cell shifts that hold the head and torso still across the loop (the generator re-draws the figure every frame, so it
    wobbles by a cell or two; the legs are left to move). Returns the (dx, dy) applied to each frame, in place."""
    tops = [int(np.nonzero(f[:, :, 3].any(1))[0][0]) for f in out]
    ref = out[int(np.argsort(tops)[len(tops) // 2])]
    r0 = int(np.nonzero(ref[:, :, 3].any(1))[0][0])
    r1 = r0 + int((np.nonzero(ref[:, :, 3].any(1))[0][-1] - r0) * .5)
    pad = max(max_dx, max_dy)
    ra = (ref[:, :, 3] > 0).astype(np.int16)
    shifts = []
    for k, f in enumerate(out):
        fa = np.pad((f[:, :, 3] > 0).astype(np.int16), pad)
        best = (1e9, 0, 0)
        for dy in range(-max_dy, max_dy + 1):
            for dx in range(-max_dx, max_dx + 1):
                w = fa[pad - dy + r0: pad - dy + r1, pad - dx: pad - dx + ra.shape[1]]
                e = int(np.abs(w - ra[r0:r1]).sum()) + (abs(dx) + abs(dy))   # ties go to the smaller move
                if e < best[0]:
                    best = (e, dx, dy)
        _, dx, dy = best
        if dx or dy:
            g = np.zeros_like(f)
            H, W = f.shape[:2]
            g[max(dy, 0):H + min(dy, 0), max(dx, 0):W + min(dx, 0)] = f[max(-dy, 0):H + min(-dy, 0), max(-dx, 0):W + min(-dx, 0)]
            out[k] = g
        shifts.append([dx, dy])
    return shifts


def video_to_frames(video: str, frames: int = 8, scale: float | None = None, colors: int = 40, thr: float = 70,
                    mode: str = "stable", tmed: int = 3, align: bool = False, on_stage: Callable[[str], None] = lambda s: None) -> tuple[list[np.ndarray], dict]:
    """Returns (RGBA frames, one art pixel per px) and the measurements (period, scale, seam ratio, ...)."""
    on_stage("extract")
    ims = read_frames(video)
    N = len(ims)
    if N < 48:
        raise VideoError("SHORT", f"only {N} frames in the video")
    c = ims[0]
    corners = np.array([c[4, 4], c[4, -5], c[-5, 4], c[-5, -5]]).astype(float)
    bg = np.median(corners, axis=0)
    if np.abs(corners - bg).max() > 25:
        raise VideoError("BG", "the four corners are not one flat colour")
    masks = [_biggest(np.linalg.norm(im.astype(float) - bg, axis=2) > thr) for im in ims]
    bbs = np.array([cv2.boundingRect(m.astype(np.uint8)) for m in masks])
    H, W = c.shape[:2]
    x0, y0 = int(bbs[:, 0].min()) - 8, int(bbs[:, 1].min()) - 8
    x1, y1 = int((bbs[:, 0] + bbs[:, 2]).max()) + 8, int((bbs[:, 1] + bbs[:, 3]).max()) + 8
    if x0 < 0 or y0 < 0 or x1 > W or y1 > H:
        raise VideoError("EDGE", "the figure touches the edge of the frame")
    sx, sy = (scale, scale) if scale else detect_scale(ims, (x0, y0, x1, y1))
    gw, gh = int(np.ceil((x1 - x0) / sx)), int(np.ceil((y1 - y0) / sy))

    on_stage("loop")
    sil = [cv2.resize(m[y0:y1, x0:x1].astype(np.uint8), (gw, gh), interpolation=cv2.INTER_AREA).astype(float) for m in masks]

    def err(p: int) -> float:
        return float(np.mean([np.abs(sil[i] - sil[i + p]).mean() for i in range(0, N - p)]))
    cand = sorted((err(p), p) for p in range(14, min(60, N // 2)))
    p0 = cand[0][1]
    best = None
    for k in (2, 3, 4):   # the true cycle is also a fit at its multiples: refine to a fractional period
        for pp in np.arange(p0 * k - 1.5, p0 * k + 1.51, .25):
            ip = int(round(pp))
            if ip >= N - 2:
                continue
            e = err(ip)
            if best is None or e < best[0] - 1e-9:
                best = (e, pp / k)
    period = best[1] if best else float(p0)
    if cand[0][0] > .12:
        raise VideoError("LOOP", f"no repeating cycle (best silhouette difference {cand[0][0]:.3f})")
    start = int(round(N * .3))   # the generator has settled by then
    idx = [int(round(start + k * period / frames)) for k in range(frames)]
    if idx[-1] >= N:
        raise VideoError("SHORT", "the video is too short for one loop after the start-up")

    on_stage("pixelize")
    cx, cy = x0 + (np.arange(gw) + .5) * sx, y0 + (np.arange(gh) + .5) * sy
    hx, hy = sx * .3, sy * .3   # median of the central 60% of each cell: avoids the blended cell borders

    Hh, Ww = c.shape[:2]

    def _sample_with(px_, py_):
        def smp(im):
            return _grid_sample(im, px_, py_)
        return smp

    def _grid_sample(im, px_, py_):
        out = np.zeros((gh, gw, 3), np.uint8)
        for j, y in enumerate(cy + py_ + .5):
            ya = min(max(int(round(y - hy)), 0), Hh - 2); yb = min(max(int(round(y + hy)), ya + 1), Hh)
            for i, x in enumerate(cx + px_ + .5):
                xa = min(max(int(round(x - hx)), 0), Ww - 2); xb = min(max(int(round(x + hx)), xa + 1), Ww)
                out[j, i] = np.median(im[ya:yb, xa:xb].reshape(-1, 3), axis=0)
        return out

    def sample(im):   # mode "frame": this frame's own grid
        return _grid_sample(im, *fit_phase(im, (x0, y0, x1, y1), sx, sy))
    half = tmed // 2
    need = {min(max(i + d, 0), N - 1) for i in idx for d in range(-half, half + 1)}
    src = register(ims, masks, idx[0], need) if mode == "stable" else ims   # "frame": the old per-frame grid; "fixed": one grid, no registration
    gx, gy = fit_phase([src[i] for i in idx], (x0, y0, x1, y1), sx, sy) if mode in ("stable", "fixed") else (0., 0.)
    if mode in ("stable", "fixed"):
        sample = _sample_with(gx, gy)

    def window(i):   # the frame and its neighbours: the generator's per-frame flicker (hair strands, cloth edges) is voted out
        return np.median([sample(src[min(max(i + d, 0), N - 1)]) for d in range(-half, half + 1)], axis=0).astype(np.uint8) if tmed > 1 else sample(src[i])
    px = [window(i) for i in idx]

    on_stage("clean")
    out = []
    for p in px:
        d = np.linalg.norm(p.astype(float) - bg, axis=2)
        m = _biggest(d > thr)
        al = m
        # the figure has no background hue: a pixel leaning to it is a blend. Next to transparency it goes, inside it takes the neighbours' median
        bad = al & (_tint(p, bg) > .35) & (p[:, :, 0].astype(int) > p[:, :, 1] + 12)
        near = cv2.dilate((~al).astype(np.uint8), np.ones((5, 5), np.uint8)).astype(bool)
        al = al & ~(bad & near)
        rgb = p.copy()
        for y, x in zip(*np.nonzero(bad & al)):
            win = (slice(max(y - 2, 0), y + 3), slice(max(x - 2, 0), x + 3))
            ok = al[win] & ~bad[win]
            if ok.any():
                rgb[y, x] = np.median(p[win][ok], axis=0)
        nb = cv2.filter2D(al.astype(np.float32), -1, np.ones((3, 3), np.float32), borderType=cv2.BORDER_CONSTANT) - al   # specks
        al = _biggest(al & (nb > 2))
        out.append(np.dstack([rgb[:, :, ::-1], (al * 255).astype(np.uint8)]))
    shifts = align_frames(out) if align else []
    if colors:   # one palette for the whole loop: merges the near-identical shades video compression made
        allpx = np.concatenate([f[:, :, :3][f[:, :, 3] > 0] for f in out]).astype(np.float32)
        _, _, cen = cv2.kmeans(allpx, colors, None, (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_MAX_ITER, 40, .2), 3, cv2.KMEANS_PP_CENTERS)
        cen = cen.astype(np.int32)
        for f in out:
            m = f[:, :, 3] > 0
            q = f[:, :, :3][m].astype(np.int32)
            f[:, :, :3][m] = cen[np.argmin(((q[:, None, :] - cen[None]) ** 2).sum(2), axis=1)].astype(np.uint8)

    def step(f, g):
        fa, ga = f[:, :, 3] > 0, g[:, :, 3] > 0
        both = fa & ga
        col = np.abs(f[:, :, :3].astype(int) - g[:, :, :3]).sum(2)[both].mean() * both.sum() / 255 if both.any() else 0
        return float(((fa != ga).sum() + col) / (fa | ga).sum())
    adj = [step(out[k], out[k + 1]) for k in range(frames - 1)]
    seam = step(out[-1], out[0])
    info = {"frames": N, "size": [gw, gh], "scale": [sx, sy], "period": round(period, 2), "loop_err": round(cand[0][0], 4), "picked": idx, "align": shifts,
            "seam_ratio": round(seam / max(float(np.median(adj)), 1e-6), 2)}
    return out, info
