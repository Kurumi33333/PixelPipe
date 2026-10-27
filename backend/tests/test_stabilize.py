"""Colour stabilising and the redraw gate (handbook §79, §81)."""
import numpy as np

from pixelpipe.imaging.convert import Conversion
from pixelpipe.imaging.gates import g11_redraw
from pixelpipe.imaging.stabilize import redraw_share, stabilize


def _sprite():
    f = np.zeros((40, 20, 4), np.uint8)
    f[5:38, 4:16] = (120, 80, 40, 255)
    return f


def _conv(frames):
    c = Conversion(frames=frames, cell=(20, 40), block_px=(4, 4), native_sizes=[], palette=np.zeros((1, 3)), boxes=[])
    c.redraw = redraw_share(stabilize(frames)[0])
    return c


def test_stabilize_never_touches_the_shape():
    frames = [_sprite() for _ in range(4)]
    frames[2][30:34, 16:18] = (40, 30, 20, 255)   # an arm swinging out in one frame
    out, _ = stabilize(frames)
    assert all((o[..., 3] == f[..., 3]).all() for o, f in zip(out, frames))


def test_redraw_gate_separates_breathing_from_redrawn_frames():
    rng = np.random.default_rng(2)
    calm = [_sprite() for _ in range(6)]
    for i, f in enumerate(calm):
        f[30:32, 4:4 + i] = (40, 30, 20, 255)
    redrawn = []
    for _ in range(6):
        f = _sprite()
        f[5:38, 4:16, :3] = rng.integers(0, 255, (33, 12, 3))
        redrawn.append(f)
    assert g11_redraw(_conv(calm), {})[0] == "pass"
    assert g11_redraw(_conv(redrawn), {})[0] == "fail"
