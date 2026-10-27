"""Temporal colour stabilisation for small loops (idle): the model re-shades the same pixels a little differently in every frame, which
shows as colour shimmer. A pixel whose colour is close to the colour it has in most frames takes that colour; real motion (large
colour differences) is left alone. The shape (alpha) is never touched, and no frame is patched from another (§81: a frame is one
whole pose). What still changes afterwards is motion, or frames the model drew anew: the redraw share measures it (G11, §79)."""
import numpy as np

SNAP = 80   # summed |dR|+|dG|+|dB| below which a pixel follows the temporal median


def redraw_share(frames: list[np.ndarray]) -> float:
    """Mean share of the body's pixels that differ between consecutive frames of the loop, taken on stabilised frames. A breathing
    idle changes ~10%; a sheet whose every frame was drawn anew changes ~40%."""
    v = []
    for a, b in zip(frames, frames[1:] + frames[:1]):
        oa, ob = a[..., 3] > 0, b[..., 3] > 0
        both = oa | ob
        if both.any():
            d = (oa != ob) | ((np.abs(a[..., :3].astype(int) - b[..., :3]).sum(-1) > 0) & both)
            v.append(float(d[both].mean()))
    return float(np.mean(v)) if v else 0.0


def stabilize(frames: list[np.ndarray], thr: int = SNAP) -> tuple[list[np.ndarray], float]:
    """Returns the stabilised frames and the share of opaque pixels that were snapped."""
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
    return list(out.astype(np.uint8)), float(snap.sum() / opaque.sum())
