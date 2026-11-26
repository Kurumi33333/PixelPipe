"""CPU implementation of OBS's chroma distance, opacity curve and spill reduction.

Reference: https://github.com/obsproject/obs-studio/blob/master/plugins/obs-filters/data/chroma_key_filter.effect
"""
from __future__ import annotations

import cv2
import numpy as np

_CHROMA_RGB = np.array(
    [[-.100644, -.338572, .439216], [.439216, -.398942, -.040274]], dtype=np.float32,
)
_LUMA_RGB = np.array([.2126, .7152, .0722], dtype=np.float32)
_OFFSETS = ((1, .5), (-1, -.5), (.5, -1), (-.5, 1))
_SIMILARITY = .19
_SMOOTHNESS = .09
_SPILL = .30
FOREGROUND_SAMPLE_ALPHA = .42


def supports(background_bgr: np.ndarray) -> bool:
    """A neutral background has too little chroma separation for this keyer."""
    chroma = (background_bgr[::-1] / 255) @ _CHROMA_RGB.T
    return float(np.linalg.norm(chroma)) >= _SIMILARITY + _SMOOTHNESS


def key_frame(frame: np.ndarray, background_bgr: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Return despilled BGR and a soft alpha matte for one decoded frame."""
    rgb = frame[..., ::-1].astype(np.float32) / 255
    key = (background_bgr[::-1].astype(np.float32) / 255) @ _CHROMA_RGB.T
    yy, xx = np.indices(frame.shape[:2], dtype=np.float32)

    def distance(pixels: np.ndarray) -> np.ndarray:
        return np.linalg.norm(pixels @ _CHROMA_RGB.T - key, axis=-1)

    filtered = distance(rgb)
    for dx, dy in _OFFSETS:
        subpixel = cv2.remap(rgb, xx + dx, yy + dy, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
        filtered += 2 * distance(subpixel)
    delta = filtered / 9 - _SIMILARITY
    alpha = np.clip(delta / _SMOOTHNESS, 0, 1) ** 1.5
    colour_weight = (np.clip(delta / _SPILL, 0, 1) ** 1.5)[..., None]
    grey = (rgb @ _LUMA_RGB)[..., None]
    clean = grey + (rgb - grey) * colour_weight
    return np.rint(clean[..., ::-1] * 255).astype(np.uint8), alpha
