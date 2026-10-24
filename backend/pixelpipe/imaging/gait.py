"""G8 gait: continuity checks along the playback order of a walk/run loop.

G5 only sees a blurred leg-region difference, so it passes cycles whose legs barely move, frames that are a one-off glitch
between two good neighbours, a head that bobs 4px, or a limb that vanishes for a frame. These metrics look at the
silhouette itself (alpha mask, after the converter has aligned frames to a shared baseline).
"""
from __future__ import annotations

import numpy as np


def _masks(frames):
    return [(f[..., 3] > 127) for f in frames]


def _iou_dist(a: np.ndarray, b: np.ndarray) -> float:
    h, w = max(a.shape[0], b.shape[0]), max(a.shape[1], b.shape[1])
    pa = np.zeros((h, w), bool); pa[: a.shape[0], : a.shape[1]] = a
    pb = np.zeros((h, w), bool); pb[: b.shape[0], : b.shape[1]] = b
    u = (pa | pb).sum()
    return 1.0 - float((pa & pb).sum()) / u if u else 0.0


def _bbox(m):
    ys, xs = np.nonzero(m)
    return ys.min(), ys.max(), xs.min(), xs.max()


def _head(f: np.ndarray, m: np.ndarray, box, H: float):
    """Head crop (top 26% of the body, centred on the head) as RGB-on-black plus its mask, for rigid-part comparison."""
    top, bot = box[0], box[1]
    hh = max(4, int(H * 0.26)); hw = int(H * 0.6)
    rows = m[top: top + hh]
    cx = int(np.median(np.nonzero(rows)[1]))
    y0, x0 = top, cx - hw // 2
    pad = np.zeros((hh, hw, 4), np.uint8)
    sub = f[y0: y0 + hh, max(x0, 0): x0 + hw]
    pad[: sub.shape[0], (max(x0, 0) - x0): (max(x0, 0) - x0) + sub.shape[1]] = sub
    return pad


def gait_metrics(frames, order: list[int], front_view: bool) -> dict:
    """`order` is 1-based playback order. Every number is scale-free (relative to sprite height)."""
    ms = _masks([frames[i - 1] for i in order])
    n = len(ms)
    box = [_bbox(m) for m in ms]
    hts = np.array([b[1] - b[0] + 1 for b in box], float)
    H = float(np.median(hts))
    D = np.array([[_iou_dist(ms[i], ms[j]) for j in range(n)] for i in range(n)])
    step = [D[i, (i + 1) % n] for i in range(n)]
    # a glitch frame: far from both neighbours although the neighbours are close to each other
    glitch = max(min(D[i, (i - 1) % n], D[i, (i + 1) % n]) / (D[(i - 1) % n, (i + 1) % n] + 0.12) for i in range(n))
    tops = np.array([b[0] for b in box], float)
    bob = float(np.ptp(tops) / H)
    bob_jump = float(max(abs(tops[i] - tops[(i + 1) % n]) for i in range(n)) / H)
    area = np.array([m.sum() for m in ms], float)
    area_dev = float(np.max(np.abs(area / np.median(area) - 1)))
    # legs: lower 38% of the body
    spread, lift = [], []
    for m, b in zip(ms, box):
        top, bot = b[0], b[1]
        h = bot - top + 1
        band = m[int(top + h * 0.62): bot + 1]
        ys, xs = np.nonzero(band)
        spread.append((xs.max() - xs.min() + 1) / H if len(xs) else 0.0)
        cx = np.median(np.nonzero(m[top: top + max(1, int(h * 0.3))])[1])
        l, r = ys[xs < cx], ys[xs >= cx]
        lift.append(((r.mean() - l.mean()) / H) if len(l) and len(r) else 0.0)
    spread, lift = np.array(spread), np.array(lift)
    # leg sweep: front/back views show the two feet trading height; side views show the stride opening and closing
    sig = lift if front_view else spread
    leg_amp = float(np.ptp(sig))
    # how many times the leg signal peaks per loop (a walk has two steps)
    d = sig - sig.mean()
    peaks = sum(1 for i in range(n) if d[i] > d[(i - 1) % n] and d[i] >= d[(i + 1) % n] and abs(d[i]) > 0.25 * max(np.abs(d).max(), 1e-9)) if leg_amp > 0 else 0
    # the head is rigid: its pixels should repeat from frame to frame (a face redrawn per frame flickers / changes identity)
    heads = [_head(frames[i - 1], m, b, H) for i, m, b in zip(order, ms, box)]
    hm = [h[..., 3] > 127 for h in heads]
    med = np.median(np.stack([h[..., :3] * (h[..., 3:4] > 127) for h in heads]).astype(float), axis=0)
    hd = []
    for h, k in zip(heads, hm):
        a = h[..., :3].astype(float) * (h[..., 3:4] > 127)
        hd.append(float(np.abs(a - med).mean() / 255 * 10))
    head_diff = max(hd)
    head_w = np.array([k.any(0).sum() for k in hm], float)
    head_w_cv = float(np.ptp(head_w) / max(np.median(head_w), 1))
    return {"head_diff": round(head_diff, 3), "head_w": round(head_w_cv, 3), "max_step": round(float(max(step)), 3), "mean_step": round(float(np.mean(step)), 3), "glitch": round(float(glitch), 2),
            "bob": round(bob, 3), "bob_jump": round(bob_jump, 3), "area_dev": round(area_dev, 3), "leg_amp": round(leg_amp, 3),
            "leg_peaks": int(peaks)}


def leg_series(frames, front_view: bool) -> np.ndarray:
    """Per frame, in the order given: front/back views -> signed left-right height difference of the feet; side views -> stride width.
    Both relative to the sprite's height."""
    ms = _masks(frames)
    out = []
    for m in ms:
        top, bot, _, _ = _bbox(m)
        h = bot - top + 1
        band = m[int(top + h * 0.62): bot + 1]
        ys, xs = np.nonzero(band)
        if front_view:
            cx = np.median(np.nonzero(m[top: top + max(1, int(h * 0.3))])[1])
            l, r = ys[xs < cx], ys[xs >= cx]
            out.append((r.mean() - l.mean()) / h if len(l) and len(r) else 0.0)
        else:
            out.append((xs.max() - xs.min() + 1) / h if len(xs) else 0.0)
    return np.array(out)


def g9_pose(frames, direction: str, expected: dict) -> tuple[str, dict]:
    """Does frame i show the pose the guide has for frame i? Correlates the drawn leg signal with the guide's, in generation order
    (|r| for front/back views: a mirrored cycle looks the same there). Also reports the best cyclic shift, so 'right poses, wrong order'
    is told apart from 'wrong poses'."""
    front = direction in ("s", "n")
    got = leg_series(frames, front)
    exp = np.array(expected["foot_dy"] if front else [abs(x) for x in expected["foot_dx"]], float)
    n = len(exp)

    def corr(a, b):
        a, b = a - a.mean(), b - b.mean()
        d = np.sqrt((a * a).sum() * (b * b).sum())
        return float((a * b).sum() / d) if d > 1e-9 else 0.0
    r0 = corr(got, exp)
    r0 = abs(r0) if front else r0
    shifts = [(abs(corr(np.roll(got, k), exp)) if front else corr(np.roll(got, k), exp)) for k in range(n)]
    best = int(np.argmax(shifts))
    # two steps per cycle: the leg signal must peak twice; a drawn series that moves less than 40% of the guide's is a shuffle in place
    amp_ratio = float(np.ptp(got) / max(np.ptp(exp), 1e-9))
    verdict = "pass" if r0 >= 0.6 else ("warn" if r0 >= 0.3 else "fail")
    # frame by frame: which cells deviate from the guide (both series z-scored; front views may be mirrored, so take the better sign)
    zg, ze = (got - got.mean()) / max(got.std(), 1e-9), (exp - exp.mean()) / max(exp.std(), 1e-9)
    sign = -1.0 if front and np.sum(zg * ze) < 0 else 1.0
    dev = np.abs(sign * zg - ze)
    bad = [int(i) + 1 for i in range(n) if dev[i] > 1.2]
    return verdict, {"r": round(r0, 3), "best_shift": best, "best_r": round(float(shifts[best]), 3), "amp_ratio": round(amp_ratio, 2),
                     "bad_frames": bad, "frame_dev": [round(float(x), 2) for x in dev]}


# bands = (warn above, fail above); calibrated on the 40 approved echo walk clips plus synthetic defects (handbook §30)
DEFAULT_BANDS = {"head_diff": (0.6, 1.0), "head_w": (0.08, 0.14), "glitch": (1.3, 2.0), "bob": (0.05, 0.08), "bob_jump": (0.035, 0.07),
                 "area_dev": (0.06, 0.10), "max_step": (0.25, 0.35), "leg_amp_min": (0.05, 0.02)}


def g8_gait(frames, order: list[int], front_view: bool, cfg: dict, locomotion: bool = True) -> tuple[str, dict]:
    m = gait_metrics(frames, order, front_view)
    b = {**DEFAULT_BANDS, **cfg.get("gait_bands", {})}
    fails, warns = [], []
    for k in ("head_diff", "head_w", "glitch", "bob", "bob_jump", "area_dev") + (("max_step",) if locomotion else ()):
        if m[k] > b[k][1]: fails.append(k)
        elif m[k] > b[k][0]: warns.append(k)
    lo_warn, lo_fail = b["leg_amp_min"]
    if locomotion and m["leg_amp"] < lo_fail: fails.append("leg_amp")
    elif locomotion and m["leg_amp"] < lo_warn: warns.append("leg_amp")
    if not locomotion:   # idle loops breathe and sway on purpose (heads, creatures): only worth a warning
        warns, fails = warns + fails, []
    verdict = "fail" if fails else ("warn" if warns else "pass")
    return verdict, {**m, "fails": fails, "warns": warns}
