"""A motion video on a flat colour background -> a real-pixel frame loop (handbook §114, §134, §139).

The generator draws "pixel art" on a grid ~4.5 video px per art pixel, and the video itself is stable. So: key the background, fit
ONE grid (scale and phase from the evidence of many frames) for the whole clip, read the core of every block, and keep each block at
its own row and column. Nothing is cropped, aligned or registered per frame: every "stabilising" move we tried added the jitter (§134).
The loop is picked from the sampled pixel frames: the period from the self-similarity of the
frames, the start where the clip repeats best, and for a gait a contact pose, so the four directions begin alike.
Each stage is announced through `on_stage(name)`; a clip that cannot be used raises VideoError with a short code.
"""
from __future__ import annotations

from collections.abc import Callable

import cv2
import numpy as np

from . import obs_key, pixel_pusher
from .convert import edge_profiles, fit_period, oklab

STAGES = ("extract", "pixelize", "loop")
NEAR_COLOUR_DISTANCE = 0.024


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
    """Read a colour from covered samples and use the mean coverage for binary output alpha."""
    offs = np.arange(-int(round(r)), int(round(r)) + 1)
    yy = np.clip(np.round(yc).astype(int)[:, None, None, None] + offs[None, None, :, None], 0, ims[0].shape[0] - 1)
    xx = np.clip(np.round(xc).astype(int)[None, :, None, None] + offs[None, None, None, :], 0, ims[0].shape[1] - 1)
    cols, als = [], []
    for im, m in zip(ims, masks):
        px = im[yy, xx].astype(np.float32)                       # H, W, k, k, 3
        mm = m[yy, xx]                                           # H, W, k, k
        al = mm.mean((2, 3)) >= .5
        px[mm < obs_key.FOREGROUND_SAMPLE_ALPHA] = np.nan
        with np.errstate(all="ignore"):
            import warnings
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", RuntimeWarning)
                col = np.nanmedian(px.reshape(*px.shape[:2], -1, 3), axis=2)
        cols.append(np.nan_to_num(col).astype(np.uint8))
        als.append(al)
    return np.stack(cols), np.stack(als)


def _rgba(colours: np.ndarray, alpha: np.ndarray) -> np.ndarray:
    result = np.zeros((*alpha.shape, 4), np.uint8)
    result[alpha, :3] = colours[alpha, ::-1]
    result[alpha, 3] = 255
    return result


def _crop(m: np.ndarray) -> np.ndarray:
    ys, xs = np.nonzero(m)
    return m[ys.min():ys.max() + 1, xs.min():xs.max() + 1]


def _merge_near_colours(pixels: np.ndarray) -> np.ndarray:
    """Use one of the sampled colours for each tightly spaced group across the selected frames."""
    colours, inverse, counts = np.unique(pixels, axis=0, return_inverse=True, return_counts=True)
    lab = oklab(colours)
    by_lightness = np.argsort(lab[:, 0])
    lightness = lab[by_lightness, 0]
    lo = np.searchsorted(lightness, lab[:, 0] - NEAR_COLOUR_DISTANCE)
    hi = np.searchsorted(lightness, lab[:, 0] + NEAR_COLOUR_DISTANCE, side="right")
    mapped = np.full(len(colours), -1, dtype=int)

    # Start each group from its most frequent available colour. Each member must
    # be close to that colour itself, preventing a chain across distinct shades.
    for i in np.argsort(-counts, kind="stable"):
        if mapped[i] >= 0:
            continue
        nearby = by_lightness[lo[i]:hi[i]]
        available = nearby[mapped[nearby] < 0]
        distance_squared = np.sum((lab[available] - lab[i]) ** 2, axis=1)
        mapped[available[distance_squared <= NEAR_COLOUR_DISTANCE ** 2]] = i

    return colours[mapped[inverse.reshape(-1)]]


def match_scale(als: np.ndarray, ref: np.ndarray, lo: float = .8, hi: float = 2.6) -> tuple[float, float]:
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


W_STRAY = 6.0          # weight of a window's stray-action measure against its closure and repeat error
STRAY_RATIO = 1.6      # a frame whose silhouette is this many times further from the usual one than the median frame is a stray
CLOSE_OK = 0.12        # a replacement loop may close this badly (frame distance) even if the first one closed better


def pick_loop(rgba: np.ndarray, count: int, gait: bool, side: bool) -> tuple[list[int], dict]:
    """`_pick_loop`; an idle loop whose stretch holds a stray action (the model slipped an extra movement into the clip) is looked for again
    with a lag curve that ignores strays and a start that avoids them, and that one is taken when it still closes."""
    idx, info = _pick_loop(rgba, count, gait, side)
    if gait or info.get("loop_guess"):
        return idx, info
    n = len(rgba)
    A = (rgba[..., 3] > 0).reshape(n, -1).astype(np.float32)
    dm = np.sqrt(((A - np.median(A, axis=0)) ** 2).mean(-1))
    c, P = info["start"], int(round(info["period"]))
    if float(np.max(dm[c:c + P])) <= STRAY_RATIO * float(np.median(dm)):
        return idx, info
    try:
        idx2, info2 = _pick_loop(rgba, count, gait, side, robust=True)
    except VideoError:
        return idx, info
    return (idx2, {**info2, "stray_avoided": True}) if info2["closure"] <= max(CLOSE_OK, 1.5 * info["closure"]) else (idx, info)


def _pick_loop(rgba: np.ndarray, count: int, gait: bool, side: bool, robust: bool = False) -> tuple[list[int], dict]:
    """`count` evenly spaced frames of the most periodic cycle of the clip. Pure numbers on the pixel frames, nothing is moved.
    The period is the first clear dip of the lag curve (sub-frame by a parabola); for a gait the first dip can be one step (the
    legs swap), so the cycle is the dip at twice that lag when it repeats better there. A gait starts on a contact pose."""
    n = len(rgba)
    al = rgba[..., 3:] / 255.
    f = np.concatenate([rgba[..., :3] * al / 255., al], -1)
    X = (f[:, int(f.shape[1] * .55):] if gait else f).reshape(n, -1)   # a gait is read in the legs
    norms = np.einsum("ij,ij->i", X, X)
    D = np.sqrt(np.maximum((norms[:, None] + norms[None, :] - 2 * (X @ X.T)) / X.shape[1], 0))
    np.fill_diagonal(D, 0.)
    kmax = n // 2 + 10 if gait else n - 12   # a slow stance loop (battle idle) can take most of the clip for one cycle (§155)
    lag = np.array([np.inf] + [float((np.median if robust else np.mean)([D[i, i + k] for i in range(n - k)])) for k in range(1, min(kmax, n - 4))])
    def first_dip(lo, depth):
        return next((k for k in range(lo, len(lag) - 1)
                     if lag[k] <= lag[k - 1] and lag[k] <= lag[k + 1] and lag[k] < depth * np.max(lag[3:k + 1])), None)
    # A gait cycle is two steps (§147). Seen from the side the legs' outline after one step looks like the start, so the first dip
    # is a step and the cycle the deepest dip at 1.6-2.5x it. Seen from the front or back the swapped legs do not match, there is no
    # step dip, and the first clear dip is already the cycle. No fixed "short = step" threshold: a run's cycle (~18 frames) is
    # shorter than a walk's step dip would suggest.
    doubled = guessed = False
    if gait and side:
        st = first_dip(5, .85)
        if st is None or int(2.5 * st) + 1 >= len(lag):
            raise VideoError("LOOP", "no repeating cycle in the clip")
        lo = int(np.ceil(1.6 * st))
        k1, doubled = min(lo + int(np.argmin(lag[lo:int(2.5 * st) + 1])), len(lag) - 2), True
    else:
        k1 = first_dip(8, .75) if gait else first_dip(8, .75) or first_dip(8, .8)   # subtle breathing repeats less sharply
        if k1 is None and not gait:
            k1 = first_dip(8, 1.0)   # shallow idle dips still pass the later seam and animation gates
        if k1 is None and not gait:
            # One very slow breath can take nearly the whole clip: the lag curve climbs and then is still falling when the allowed range
            # ends, so it has no dip inside it. If the clip clearly comes back towards its start late in the range, that is the cycle.
            kt = min(range(len(lag) // 2, len(lag)), key=lambda k: lag[k])
            if lag[kt] < .6 * np.max(lag[3:]):
                k1 = kt
        guessed = False
        if k1 is None and not gait and len(lag) > 10:
            # No clear cycle: do not condemn the clip. Take the lag where it comes back closest to its start and let a person judge
            # the result (flagged as loop_guess, shown as a warning on the candidate).
            k1, guessed = 8 + int(np.argmin(lag[8:-1])), True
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

    A = (rgba[..., 3] > 0).reshape(n, -1).astype(np.float32)
    dm = np.sqrt(((A - np.median(A, axis=0)) ** 2).mean(-1))   # how far each frame's silhouette is from the clip's usual one (colour shimmer ignored)

    def score(s, Pi=Pi):
        nx = [D[s + k, s + Pi + k] for k in range(Pi) if s + Pi + k < n]
        return D[s, s + Pi] + (float(np.mean(nx)) if len(nx) >= Pi // 2 else 9.)

    def window(Pi):   # the best start for this period: it closes well, repeats, and holds no stray action (a frame far from the usual pose)
        ss = range(n - Pi)
        return min(((score(s, Pi) + W_STRAY * float(np.mean(dm[s:s + Pi])), s) for s in ss), default=(np.inf, 0))
    s = min(range(n - Pi), key=lambda s: score(s) + (W_STRAY * float(np.mean(dm[s:s + Pi])) if robust else 0))
    if robust and not guessed:
        # The model sometimes slips an extra action into a stance clip. A cycle that cannot be placed without one is given up for a
        # slightly shorter one (down to 70 %) whose best stretch is clean and still closes and repeats. Only an idle loop does this.
        best = (window(Pi)[0], Pi)
        for k in range(max(8, int(Pi * .7)), Pi):
            cst = window(k)[0]
            s2 = window(k)[1]
            if cst < .9 * best[0] and D[s2, s2 + k] <= max(CLOSE_OK, 1.5 * D[s, s + Pi]):   # and it must still close
                best = (cst, k)
        if best[1] != Pi:
            Pi = k1 = best[1]
            P = float(Pi)
            s = window(Pi)[1]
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
                 "seam_ratio": round(float(seam), 2), "loop_guess": guessed}


def video_to_frames(video: str | list[np.ndarray], frames: int = 8, loop: bool = True, gait: bool = False, side: bool = False,
                    thr: float = 90, ref: np.ndarray | None = None, loop_at: tuple[float, float] | None = None,
                    on_stage: Callable[[str], None] = lambda s: None, *,
                    use_pixel_pusher: bool = False) -> tuple[list[np.ndarray], dict]:
    """Return sampled RGBA frames on one shared grid, and measurements.

    When supplied, the adopted view's silhouette (`ref`) determines the output figure size.
    """
    on_stage("extract")
    ims = trim_bars(read_frames(video)) if isinstance(video, str) else video
    N = len(ims)
    if N < 48:
        raise VideoError("SHORT", f"only {N} frames in the video")
    c = ims[0]
    corners = np.array([c[4, 4], c[4, -5], c[-5, 4], c[-5, -5]]).astype(float)
    if np.abs(corners - np.median(corners, axis=0)).max() > 25:
        raise VideoError("BG", "the four corners are not one flat colour")
    bg = np.median(corners, axis=0) if isinstance(video, list) else np.median(
        np.concatenate([i[:40, :40].reshape(-1, 3) for i in ims[::8]]), axis=0).astype(float)
    masks = []
    for im in ims:
        d = np.linalg.norm(im.astype(float) - bg, axis=2)
        masks.append(_biggest(cv2.morphologyEx((d > thr).astype(np.uint8), cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))))
    ys, xs = np.nonzero(np.any(masks, axis=0))
    if not len(xs):
        raise VideoError("BG", "could not find a foreground figure")
    H0, W0 = c.shape[:2]
    box = (int(xs.min()) - 8, int(ys.min()) - 8, int(xs.max()) + 9, int(ys.max()) + 9)
    edge = max(0, -box[0], -box[1], box[2] - W0, box[3] - H0)
    if edge:   # the figure runs off the frame: keep it as a candidate (cut where the video cut it) so the user can look and decide
        ims = [cv2.copyMakeBorder(i, edge, edge, edge, edge, cv2.BORDER_CONSTANT, value=[int(v) for v in bg]) for i in ims]
        masks = [np.pad(m, edge) for m in masks]
        H0, W0 = H0 + 2 * edge, W0 + 2 * edge
        box = (box[0] + edge, box[1] + edge, box[2] + edge, box[3] + edge)

    on_stage("pixelize")
    k_res = H0 / 720   # the art block is as many video px as the frame is high: the search range is for a 720 px high frame
    if isinstance(video, list):
        # A three-view layout can have coarser pixel blocks than the old portrait preset.
        x0, y0, x1, y1 = box
        profiles = [edge_profiles(im[y0:y1, x0:x1].astype(np.float32)) for im in ims[::8]]
        native = fit_period([np.mean(axis, axis=0) for axis in zip(*profiles)], max(1.7, 3.5 * k_res), max(4.5, 12 * k_res))
    else:
        native = detect_scale(ims, box, 4.0 * k_res, 5.6 * k_res)
    s = native

    def grid(s):
        px, py = fit_phase(ims[::4], box, s)   # ONE grid for the whole clip
        X0, Y0 = box[0] + px, box[1] + py
        W, H = int((box[2] - X0) / s), int((box[3] - Y0) / s)
        xc, yc = X0 + (np.arange(W) + .5) * s, Y0 + (np.arange(H) + .5) * s
        return (px, py), (xc, yc), *_sample(ims, masks, xc, yc, s * .3)
    (px, py), (xc, yc), cols, als = grid(s)
    size_k = size_iou = None
    if ref is not None and ref.any():   # the generator draws the figure a little bigger or smaller each clip: match the adopted view
        size_k, size_iou = match_scale(als, ref)
        if abs(size_k - 1) >= .02:      # read the video on a grid that size_k times wider: the figure comes out at the view's size
            s = round(native * size_k, 3)
            (px, py), (xc, yc), cols, als = grid(s)
        # The head overlap can be fooled (a side view's hair, a bigger head), and the result then stands visibly taller or shorter than the
        # view (a walk came out 15 % too tall, §386). The median height over the clip is steady even in a gait (it is the figure the gate
        # G6_size reads too), so scale the reading grid until it is the view's height.
        rh = int(ref.any(1).sum())
        for _ in range(2):
            hs = [int(a.any(1).sum()) for a in als if a.any()]
            med = float(np.median(hs)) if hs else 0.
            if not rh or not med or abs(med / rh - 1) < (.04 if not gait else .035):
                break
            size_k = round(size_k * med / rh, 3)
            s = round(native * size_k, 3)
            (px, py), (xc, yc), cols, als = grid(s)

    H, W = als.shape[1:]
    rgba = _rgba(cols, als)

    on_stage("loop")
    if loop and loop_at:   # the user chose the cycle by hand: start frame and length, nothing is searched
        n = len(rgba)
        P = float(min(max(loop_at[1], 8.0), n - 2))
        c = int(min(max(round(loop_at[0]), 0), max(n - 2 - int(P), 0)))
        al = rgba[..., 3:] / 255.
        X = np.concatenate([rgba[..., :3] * al / 255., al], -1).reshape(n, -1)
        end = min(int(round(c + P)), n - 1)
        idx = [int(round(c + k * P / frames)) for k in range(frames)]
        linfo = {"period": round(P, 2), "start": c, "manual": True, "loop_guess": False, "seam_ratio": 0.,
                 "closure": round(float(np.sqrt(((X[c] - X[end]) ** 2).mean())), 4)}
    elif loop:
        idx, linfo = pick_loop(rgba, frames, gait, side)
    else:   # a one-shot motion: evenly over the clip once the generator has settled (no cycle to find), or over the stretch the user picked
        a, b = int(N * .1), N - 1
        if loop_at:   # a hand-picked stretch is honoured for one-shot clips too: first frame at its start, last frame at its end
            a = int(min(max(round(loop_at[0]), 0), N - 2))
            b = int(min(max(round(loop_at[0] + loop_at[1]), a + 1), N - 1))
        idx, linfo = [int(round(a + k * (b - a) / max(frames - 1, 1))) for k in range(frames)], ({"manual": True, "start": a, "period": b - a} if loop_at else {})
    info = {"frames": N, "size": [W, H], "scale": s, "native_scale": native, "size_match": size_k, "size_overlap": size_iou,
            "phase": [round(px, 2), round(py, 2)], "edge_clipped": bool(edge), "picked": idx, **linfo}
    # Geometry and loop selection use the original grid fit. Key only the chosen
    # source frames so the matte cannot shift the grid or change the selected poses.
    if obs_key.supports(bg):
        keyed = [obs_key.key_frame(ims[i], bg) for i in idx]
        clean_frames = [frame for frame, _ in keyed]
        alpha_maps = [alpha for _, alpha in keyed]
        picked = _rgba(*_sample(clean_frames, alpha_maps, xc, yc, s * .3))
        pusher_masks = [a >= obs_key.FOREGROUND_SAMPLE_ALPHA for a in alpha_maps]
        info["chroma_key_method"] = "obs"
    else:
        picked = rgba[idx]
        clean_frames = [ims[i] for i in idx]
        pusher_masks = [masks[i] for i in idx]
        info["chroma_key_method"] = "rgb-distance"
    opaque = picked[..., 3] > 0
    picked[opaque, :3] = _merge_near_colours(picked[opaque, :3])
    if use_pixel_pusher:
        try:
            pixel_pusher.recolour(picked, clean_frames, pusher_masks,
                                  (box[0] + px, box[1] + py), s)
        except pixel_pusher.PixelPusherError as exc:
            raise VideoError("PIXEL_PUSHER", str(exc)) from exc
        info["colour_sampler"] = "pixel-pusher"
    return list(picked), info
