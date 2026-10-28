"""A motion video on a flat colour background -> a real-pixel frame loop (handbook §114, §134, §139).

The generator draws "pixel art" on a grid ~4.5 video px per art pixel, and the video itself is stable. So: key the background, fit
ONE grid (scale and phase from the evidence of many frames) for the whole clip, read the core of every block, and keep each block at
its own row and column. Nothing is cropped, aligned or registered per frame: every "stabilising" move we tried added the jitter (§134).
Then one shared palette, and the loop is picked from the pixel frames by numbers alone: the period from the self-similarity of the
frames, the start where the clip repeats best, and for a gait a contact pose, so the four directions begin alike.
Each stage is announced through `on_stage(name)`; a clip that cannot be used raises VideoError with a short code.
"""
from __future__ import annotations

from typing import Callable

import cv2
import numpy as np

STAGES = ("extract", "pixelize", "clean", "loop")


class VideoError(Exception):
    """code: BG (background not flat) | EDGE (figure touches the frame; black letterbox bands are cut first) | LOOP (no repeating cycle) | SHORT (too few frames)"""
    def __init__(self, code: str, msg: str):
        super().__init__(msg)
        self.code = code


def _biggest(m: np.ndarray) -> np.ndarray:
    n, lab, st, _ = cv2.connectedComponentsWithStats(m.astype(np.uint8))
    return lab == 1 + int(np.argmax(st[1:, 4])) if n > 1 else m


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


def trim_bars(ims: list[np.ndarray], dark: int = 40) -> list[np.ndarray]:
    """Cuts the black letterbox bands Flow sometimes adds at the top / bottom (or sides): rows and columns at the edge that stay
    black in every sampled frame. The background is a bright chroma colour, so any real row of the picture is brighter."""
    if not ims:
        return ims
    st = np.stack(ims[:: max(1, len(ims) // 12)])
    rows = np.nonzero(st.max(axis=(0, 2, 3)) > dark)[0]
    cols = np.nonzero(st.max(axis=(0, 1, 3)) > dark)[0]
    if not len(rows) or not len(cols):
        return ims
    t, b, l, r = rows[0], rows[-1] + 1, cols[0], cols[-1] + 1
    return ims if (t, l, b, r) == (0, 0, *ims[0].shape[:2]) else [i[t:b, l:r] for i in ims]


def detect_scale(ims: list[np.ndarray], box: tuple[int, int, int, int], lo: float = 4.0, hi: float = 5.6) -> float:
    """Video px per art pixel: a comb on the edge energy of each axis, fitted on ten frames, the median taken. The generator's grid
    is square, so the two axes are averaged into one."""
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
    return round((float(np.median(xs)) + float(np.median(ys))) / 2, 2)


def fit_phase(ims: list[np.ndarray], box: tuple[int, int, int, int], s: float) -> tuple[float, float]:
    """Where the art grid starts inside the box, from the summed edge energy of many frames: one phase for the whole clip."""
    x0, y0, x1, y1 = box
    cs = [i[y0:y1, x0:x1].astype(np.float32) for i in ims]

    def fit(g):
        ph = np.arange(0, s, .25)
        return float(ph[int(np.argmax([g[np.arange(p, len(g) - 1, s).round().astype(int)].mean() for p in ph]))])
    return fit(sum(np.abs(np.diff(c, axis=1)).sum((0, 2)) for c in cs)), fit(sum(np.abs(np.diff(c, axis=0)).sum((1, 2)) for c in cs))


def _sample(ims: list[np.ndarray], masks: list[np.ndarray], xc: np.ndarray, yc: np.ndarray, r: float) -> tuple[np.ndarray, np.ndarray]:
    """The core of every block of every frame on the one grid: colour = median of the figure's pixels in the core, alpha = the core
    is mostly figure. Returns (n, H, W, 3) BGR and (n, H, W) bool."""
    offs = np.arange(-int(round(r)), int(round(r)) + 1)
    yy = np.clip(np.round(yc).astype(int)[:, None, None, None] + offs[None, None, :, None], 0, ims[0].shape[0] - 1)
    xx = np.clip(np.round(xc).astype(int)[None, :, None, None] + offs[None, None, None, :], 0, ims[0].shape[1] - 1)
    cols, als = [], []
    for im, m in zip(ims, masks):
        px = im[yy, xx].astype(np.float32)                       # H, W, k, k, 3
        mm = m[yy, xx]                                           # H, W, k, k
        al = mm.mean((2, 3)) >= .5
        px[~mm] = np.nan
        with np.errstate(all="ignore"):
            import warnings
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", RuntimeWarning)
                col = np.nanmedian(px.reshape(*px.shape[:2], -1, 3), axis=2)
        cols.append(np.nan_to_num(col).astype(np.uint8))
        als.append(al)
    return np.stack(cols), np.stack(als)


def _crop(m: np.ndarray) -> np.ndarray:
    ys, xs = np.nonzero(m)
    return m[ys.min():ys.max() + 1, xs.min():xs.max() + 1]


def match_scale(als: np.ndarray, ref: np.ndarray, lo: float = .8, hi: float = 1.25) -> tuple[float, float]:
    """How much bigger the clip draws the figure than the adopted view (§148): the head (top 22 % of the view's height) keeps its
    shape in every pose, unlike the height (a run leans and bends its knees). Each sampled frame's silhouette is shrunk by k, its
    head laid on the view's head (best sideways shift) and the overlap scored; the k with the best mean overlap wins.
    Returns (k, overlap); k > 1 means the clip's figure is larger."""
    r = _crop(ref)
    hr = max(8, int(round(r.shape[0] * .22)))
    rh = r[:hr].astype(np.float32)
    frames = [_crop(a) for a in als[:: max(1, len(als) // 12)] if a.any()]
    best = (1., -1.)
    for k in np.arange(lo, hi + 1e-9, .01):
        sc = []
        for f in frames:
            h, w = max(1, int(round(f.shape[0] / k))), max(1, int(round(f.shape[1] / k)))
            g = cv2.resize(f.astype(np.float32), (w, h), interpolation=cv2.INTER_AREA)[:hr] > .5
            if g.shape[0] < hr:
                continue
            W = max(g.shape[1], rh.shape[1]) + 16
            a = np.zeros((hr, W), bool); a[:, 8:8 + rh.shape[1]] = rh > .5
            ious = []
            for dx in range(0, W - g.shape[1] + 1):
                b = np.zeros((hr, W), bool); b[:, dx:dx + g.shape[1]] = g
                ious.append((a & b).sum() / max((a | b).sum(), 1))
            sc.append(max(ious))
        if sc and float(np.mean(sc)) > best[1]:
            best = (round(float(k), 2), float(np.mean(sc)))
    return best[0], round(best[1], 3)


def _despill(cols: np.ndarray, als: np.ndarray, bg: np.ndarray, reach: int = 2) -> int:
    """The outline blends with the key colour in the video (a dark outline on magenta comes out dark purple). For the blocks within
    `reach` of the transparent area, take the key colour's share back out: for a magenta key that is how far red and blue both rise
    above green. The inside of the figure is left alone. In place; returns how many blocks changed."""
    hi = np.argsort(bg)[1:]          # the key's two strong channels (BGR), e.g. blue and red for magenta
    lo = int(np.argmin(bg))
    k = np.ones((2 * reach + 1, 2 * reach + 1), np.uint8)
    changed = 0
    for c, a in zip(cols, als):
        near = a & cv2.dilate((~a).astype(np.uint8), k).astype(bool)
        x = c.astype(np.int16)
        spill = np.minimum(x[..., hi[0]], x[..., hi[1]]) - x[..., lo]
        fix = near & (spill > 0)
        for ch in hi:
            x[..., ch] = np.where(fix, x[..., ch] - spill, x[..., ch])
        c[:] = np.clip(x, 0, 255).astype(np.uint8)
        changed += int(fix.sum())
    return changed


def _palette(cols: np.ndarray, als: np.ndarray, bg: np.ndarray, colors: int) -> np.ndarray:
    """One palette for the whole clip (merges the shades video compression made); centres that lean to the background hue are
    blends with it and are dropped, so a fringe pixel takes the nearest real colour."""
    allpx = cols[als].astype(np.float32)
    _, _, cen = cv2.kmeans(allpx[:: max(1, len(allpx) // 60000)], colors, None,
                           (cv2.TERM_CRITERIA_EPS + cv2.TERM_CRITERIA_MAX_ITER, 30, .5), 3, cv2.KMEANS_PP_CENTERS)
    b = bg - bg.mean()
    p = cen - cen.mean(1, keepdims=True)
    lean = (p @ b) / (np.linalg.norm(p, axis=1) * np.linalg.norm(b) + 1e-6)
    keep = ~((lean > .6) & (np.linalg.norm(p, axis=1) > 40))
    return cen[keep] if keep.sum() >= 4 else cen


def pick_loop(rgba: np.ndarray, count: int, gait: bool, side: bool) -> tuple[list[int], dict]:
    """`count` evenly spaced frames of the most periodic cycle of the clip. Pure numbers on the pixel frames, nothing is moved.
    The period is the first clear dip of the lag curve (sub-frame by a parabola); for a gait the first dip can be one step (the
    legs swap), so the cycle is the dip at twice that lag when it repeats better there. A gait starts on a contact pose."""
    n = len(rgba)
    al = rgba[..., 3:] / 255.
    f = np.concatenate([rgba[..., :3] * al / 255., al], -1)
    X = (f[:, int(f.shape[1] * .55):] if gait else f).reshape(n, -1)   # a gait is read in the legs
    D = np.sqrt(np.maximum(((X[:, None] - X[None]) ** 2).mean(-1), 0))
    kmax = n // 2 + 10 if gait else n - 12   # a slow stance loop (battle idle) can take most of the clip for one cycle (§155)
    lag = np.array([np.inf] + [float(np.mean([D[i, i + k] for i in range(n - k)])) for k in range(1, min(kmax, n - 4))])
    def first_dip(lo, depth):
        return next((k for k in range(lo, len(lag) - 1)
                     if lag[k] <= lag[k - 1] and lag[k] <= lag[k + 1] and lag[k] < depth * np.max(lag[3:k + 1])), None)
    # A gait cycle is two steps (§147). Seen from the side the legs' outline after one step looks like the start, so the first dip
    # is a step and the cycle the deepest dip at 1.6-2.5x it. Seen from the front or back the swapped legs do not match, there is no
    # step dip, and the first clear dip is already the cycle. No fixed "short = step" threshold: a run's cycle (~18 frames) is
    # shorter than a walk's step dip would suggest.
    doubled = False
    if gait and side:
        st = first_dip(5, .85)
        if st is None or int(2.5 * st) + 1 >= len(lag):
            raise VideoError("LOOP", "no repeating cycle in the clip")
        lo = int(np.ceil(1.6 * st))
        k1, doubled = min(lo + int(np.argmin(lag[lo:int(2.5 * st) + 1])), len(lag) - 2), True
    else:
        k1 = first_dip(8, .75) if gait else first_dip(8, .75) or first_dip(8, .8)   # subtle breathing repeats less sharply
        if k1 is None:
            raise VideoError("LOOP", "no repeating cycle in the clip")
        if gait and 2 * k1 + 2 < len(lag):   # a front / back clip that does show a step dip: the full cycle repeats clearly better
            k2 = 2 * k1 - 2 + int(np.argmin(lag[2 * k1 - 2:2 * k1 + 3]))
            if lag[k2] < .8 * lag[k1]:
                k1, doubled = k2, True
    y0, y1, y2 = lag[k1 - 1], lag[k1], lag[min(k1 + 1, len(lag) - 1)]
    den = y0 - 2 * y1 + y2
    P = float(k1 + (.5 * (y0 - y2) / den if den > 1e-9 else 0))
    Pi = int(round(P))
    if Pi >= n - 1:
        raise VideoError("SHORT", "the video is shorter than one cycle")

    def score(s):
        nx = [D[s + k, s + Pi + k] for k in range(Pi) if s + Pi + k < n]
        return D[s, s + Pi] + (float(np.mean(nx)) if len(nx) >= Pi // 2 else 9.)
    s = min(range(n - Pi), key=score)
    c = s
    if gait:
        m = rgba[..., 3] > 0
        feet = m[:, int(m.shape[1] * .85):]
        if side:   # stride length
            spread = [np.ptp(np.nonzero(x.any(0))[0]) if x.any() else 0 for x in feet]
        else:      # facing or away from the camera: one foot lifted, the two halves' lowest pixels differ most
            W = m.shape[2]

            def low(x):
                r = np.nonzero(x.any(1))[0]
                return int(r.max()) if len(r) else 0
            spread = [abs(low(x[:, :W // 2]) - low(x[:, W // 2:])) for x in feet]
        c = s + int(np.argmax(spread[s:s + Pi]))
        if c + P > n - 1:
            c -= Pi
    idx = [int(round(c + k * P / count)) for k in range(count)]
    end = int(round(c + P))
    steps = [D[idx[k], idx[k + 1]] for k in range(count - 1)]
    seam = D[idx[-1], end] / max(float(np.mean(steps)), 1e-9) if steps else 0.
    return idx, {"period": round(P, 2), "doubled": doubled, "start": int(c), "closure": round(float(D[c, min(end, n - 1)]), 4),
                 "seam_ratio": round(float(seam), 2)}


def video_to_frames(video: str, frames: int = 8, loop: bool = True, gait: bool = False, side: bool = False, colors: int = 32,
                    thr: float = 90, ref: np.ndarray | None = None,
                    on_stage: Callable[[str], None] = lambda s: None) -> tuple[list[np.ndarray], dict]:
    """Returns (RGBA frames, one art pixel per px, all on one shared canvas) and the measurements. `ref`: the adopted view's
    silhouette (bool, art pixels); when given, the clip is read at that view's size (§148)."""
    on_stage("extract")
    ims = trim_bars(read_frames(video))
    N = len(ims)
    if N < 48:
        raise VideoError("SHORT", f"only {N} frames in the video")
    c = ims[0]
    corners = np.array([c[4, 4], c[4, -5], c[-5, 4], c[-5, -5]]).astype(float)
    if np.abs(corners - np.median(corners, axis=0)).max() > 25:
        raise VideoError("BG", "the four corners are not one flat colour")
    bg = np.median(np.concatenate([i[:40, :40].reshape(-1, 3) for i in ims[::8]]), axis=0).astype(float)
    masks = []
    for im in ims:
        d = np.linalg.norm(im.astype(float) - bg, axis=2)
        masks.append(_biggest(cv2.morphologyEx((d > thr).astype(np.uint8), cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))))
    ys, xs = np.nonzero(np.any(masks, axis=0))
    H0, W0 = c.shape[:2]
    box = (int(xs.min()) - 8, int(ys.min()) - 8, int(xs.max()) + 9, int(ys.max()) + 9)
    if box[0] < 0 or box[1] < 0 or box[2] > W0 or box[3] > H0:
        raise VideoError("EDGE", "the figure touches the edge of the frame")

    on_stage("pixelize")
    native = s = detect_scale(ims, box)

    def grid(s):
        px, py = fit_phase(ims[::4], box, s)   # ONE grid for the whole clip
        X0, Y0 = box[0] + px, box[1] + py
        W, H = int((box[2] - X0) / s), int((box[3] - Y0) / s)
        xc, yc = X0 + (np.arange(W) + .5) * s, Y0 + (np.arange(H) + .5) * s
        return (px, py), W, H, *_sample(ims, masks, xc, yc, s * .3)   # the core of each block: avoids the blended block borders
    (px, py), W, H, cols, als = grid(s)
    size_k = size_iou = None
    if ref is not None and ref.any():   # the generator draws the figure a little bigger or smaller each clip: match the adopted view
        size_k, size_iou = match_scale(als, ref)
        if abs(size_k - 1) >= .02:      # read the video on a grid that size_k times wider: the figure comes out at the view's size
            s = round(native * size_k, 3)
            (px, py), W, H, cols, als = grid(s)

    on_stage("clean")
    despilled = _despill(cols, als, bg)
    cen = _palette(cols, als, bg, colors)
    rgba = np.zeros((N, H, W, 4), np.uint8)
    for k in range(N):
        q = cen[np.argmin(((cols[k][:, :, None].astype(np.float32) - cen[None, None]) ** 2).sum(-1), axis=2)].astype(np.uint8)
        rgba[k][als[k], :3] = q[als[k]][:, ::-1]
        rgba[k][als[k], 3] = 255

    on_stage("loop")
    if loop:
        idx, linfo = pick_loop(rgba, frames, gait, side)
    else:   # a one-shot motion: evenly over the clip once the generator has settled (no cycle to find)
        a, b = int(N * .1), N - 1
        idx, linfo = [int(round(a + k * (b - a) / max(frames - 1, 1))) for k in range(frames)], {}
    info = {"frames": N, "size": [W, H], "scale": s, "native_scale": native, "size_match": size_k, "size_overlap": size_iou,
            "phase": [round(px, 2), round(py, 2)], "despilled": despilled, "picked": idx, **linfo}
    return [rgba[i] for i in idx], info
