"""Temporal colour stabilisation for small loops (idle): the model re-shades the same pixels a little differently in every frame, which
shows as colour shimmer. A pixel whose colour is close to the colour it has in most frames takes that colour; real motion (large
colour differences) is left alone. The shape (alpha) is never touched."""
import numpy as np

SNAP = 80   # summed |dR|+|dG|+|dB| below which a pixel follows the temporal median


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
