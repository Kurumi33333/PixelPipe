"""Keyframe stabilising and the redraw gate (handbook §79)."""
import numpy as np

from pixelpipe.imaging.convert import Conversion
from pixelpipe.imaging.gates import g11_redraw
from pixelpipe.imaging.stabilize import keyframe, redraw_share, stabilize


def _sprite(seed=0):
    f = np.zeros((40, 20, 4), np.uint8)
    f[5:38, 4:16] = (120, 80, 40, 255)
    return f


def test_scattered_shimmer_falls_back_to_the_key_but_motion_stays():
    frames = [_sprite()]
    for k in range(5):
        f = _sprite()
        f[6 + k:26:3, 5:16:3, :3] = (200, 160, 90)   # single-pixel shimmer, isolated pixels, above the flap
        f[30:34, 4:10, :3] = (40, 30, 20)       # a cloth flap moving: one 24-pixel region
        frames.append(f)
    out, _ = keyframe(frames)
    for f in out[1:]:
        assert (f[30:34, 4:10, :3] == (40, 30, 20)).all()
        rest = f.copy(); rest[30:34, 4:10] = frames[0][30:34, 4:10]
        assert (rest == frames[0]).all()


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
    cfg = {}
    calm_c = Conversion(frames=calm, cell=(20, 40), block_px=(4, 4), native_sizes=[], palette=np.zeros((1, 3)), boxes=[])
    calm_c.redraw = redraw_share(stabilize(calm)[0])
    red_c = Conversion(frames=redrawn, cell=(20, 40), block_px=(4, 4), native_sizes=[], palette=np.zeros((1, 3)), boxes=[])
    red_c.redraw = redraw_share(redrawn)
    assert g11_redraw(calm_c, cfg)[0] == "pass"
    assert g11_redraw(red_c, cfg)[0] == "fail"
