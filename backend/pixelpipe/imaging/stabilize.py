"""Temporal stabilisation for small loops (idle): the model re-shades the same pixels a little differently in every frame, which
shows as colour shimmer. Two passes: a pixel whose colour is close to the colour it has in most frames takes that colour; then, as in
pyxelate's keyframes (§79), frame 1 is the key and a frame keeps only the regions that changed as a whole (real motion), small
scattered changes fall back to the key. What still changes after both passes is motion, or frames the model drew anew: the redraw
share measures it (G11, §79)."""
import cv2
import numpy as np

SNAP = 80       # summed |dR|+|dG|+|dB| below which a pixel follows the temporal median
KEY_DIFF = 60   # summed |dR|+|dG|+|dB| above which a pixel counts as changed against the key frame
MIN_BLOB = 12   # a changed region smaller than this (pixels, 8-connected) is shimmer, not motion


def _changed(a: np.ndarray, b: np.ndarray, thr: int = 0) -> np.ndarray:
    oa, ob = a[..., 3] > 0, b[..., 3] > 0
    return (oa != ob) | ((np.abs(a[..., :3].astype(int) - b[..., :3]).sum(-1) > thr) & (oa | ob))


def redraw_share(frames: list[np.ndarray]) -> float:
    """Mean share of the body's pixels that differ between consecutive frames of the loop, taken on stabilised frames. A breathing
    idle changes a few %; a sheet whose every frame was drawn anew changes ~40%."""
    v = []
    for a, b in zip(frames, frames[1:] + frames[:1]):
        both = (a[..., 3] > 0) | (b[..., 3] > 0)
        if both.any():
            v.append(float(_changed(a, b)[both].mean()))
    return float(np.mean(v)) if v else 0.0


def keyframe(frames: list[np.ndarray], thr: int = KEY_DIFF, min_blob: int = MIN_BLOB) -> tuple[list[np.ndarray], float]:
    """Frame 1 is the key: every other frame keeps only the changed regions of at least `min_blob` pixels. Returns the frames and
    the share of opaque pixels that fell back to the key."""
    base = frames[0]
    out, reverted, total = [base], 0, 0
    for f in frames[1:]:
        ch = _changed(base, f, thr)
        n, lab, stats, _ = cv2.connectedComponentsWithStats(ch.astype(np.uint8), connectivity=8)
        keep = np.isin(lab, [i for i in range(1, n) if stats[i, cv2.CC_STAT_AREA] >= min_blob])
        o = base.copy()
        o[keep] = f[keep]
        reverted += int((_changed(o, f) & (f[..., 3] > 0)).sum())
        total += int((f[..., 3] > 0).sum())
        out.append(o)
    return out, reverted / total if total else 0.0


def stabilize(frames: list[np.ndarray], thr: int = SNAP) -> tuple[list[np.ndarray], float]:
    """Returns the stabilised frames and the share of opaque pixels that were changed."""
    st = np.stack(frames).astype(int)
    rgb, opaque = st[..., :3], st[..., 3] > 0
    if len(frames) < 3 or not opaque.any():
        return list(frames), 0.0
    palette = np.unique(rgb[opaque], axis=0)
    median = np.median(rgb, axis=0)
    medq = palette[((median[..., None, :] - palette[None, None]) ** 2).sum(-1).argmin(-1)]   # median, back on the palette
    snap = opaque & (np.abs(rgb - medq).sum(-1) < thr) & (opaque.sum(0) >= len(frames) // 2)[None]
    out = st.copy()
    out[..., :3] = np.where(snap[..., None], medq[None], rgb)
    snapped = list(out.astype(np.uint8))
    keyed, _ = keyframe(snapped)
    changed = sum(int((_changed(a, b) & (b[..., 3] > 0)).sum()) for a, b in zip(keyed, frames))
    return keyed, changed / int(opaque.sum())
