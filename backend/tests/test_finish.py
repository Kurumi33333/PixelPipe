"""The finish pass: one shared palette, no specks, one shared outline colour, hard alpha."""
import numpy as np
from PIL import Image

from pixelpipe.imaging.convert import convert_sheet
from pixelpipe.imaging.finish import finish_frames, frames_palette

KEY = (255, 0, 255)
BLOCK = 3
BASE = (90, 140, 200)
SPECK = (30, 220, 40)


def _opaque(f: np.ndarray) -> np.ndarray:
    return f[..., 3] >= 128


def _colors(frames: list[np.ndarray]) -> np.ndarray:
    cols = [np.unique(f[..., :3][_opaque(f)], axis=0) for f in frames if _opaque(f).any()]
    return np.unique(np.concatenate(cols), axis=0)


def _edges(f: np.ndarray) -> np.ndarray:
    """Opaque pixels with a transparent 4-neighbour (outside the frame counts as transparent)."""
    mask = _opaque(f)
    m = np.pad(mask, 1, constant_values=False)
    interior = m[:-2, 1:-1] & m[2:, 1:-1] & m[1:-1, :-2] & m[1:-1, 2:]
    return mask & ~interior


def _speck_frames() -> list[np.ndarray]:
    """Two 20x20 blocks whose colour drifts per frame, one isolated speck of another colour, noisy patches."""
    rng = np.random.default_rng(7)
    frames = []
    for k in range(2):
        f = np.zeros((20, 20, 4), np.uint8)
        f[4:16, 4:16, :3] = np.array(BASE, int) + np.array([k * 9, -k * 4, k * 3])
        f[4:16, 4:16, 3] = 255
        f[12, 12, :3] = SPECK                   # isolated: its four neighbours are all the block colour
        f[6:9, 6:9, :3] = rng.integers(0, 255, (3, 3, 3)).astype(np.uint8)   # colours for the merge to fold
        f[10, 1, :] = (250, 20, 20, 255)        # a lone pixel: three neighbours are transparent, so not a speck
        frames.append(f)
    return frames


def test_finish_merges_the_frames_to_one_small_palette():
    frames = _speck_frames()
    assert len(_colors(frames)) > 4
    out = finish_frames(frames, max_colors=4)

    assert len(_colors(out)) <= 4   # the outline reuses the darkest of the merged colours
    assert all(f.dtype == np.uint8 and f.shape == (20, 20, 4) for f in out)


def test_finish_keeps_a_locked_palette_and_does_not_grow_it():
    frames = _speck_frames()
    palette = np.array([[10, 10, 10], [200, 60, 40], [60, 160, 90], [95, 140, 200]], np.uint8)
    out = finish_frames(frames, max_colors=2, palette=palette)   # a locked palette is never merged

    used = {tuple(int(v) for v in c) for c in _colors(out)}
    assert used <= {tuple(int(v) for v in c) for c in palette}


def test_finish_removes_isolated_specks():
    frames = _speck_frames()
    palette = np.array([[10, 10, 10], [95, 140, 200], [200, 60, 40], SPECK], np.uint8)  # the speck colour is in the palette
    out = finish_frames(frames, max_colors=6, palette=palette, despeckle=True)

    for f in out:
        assert (f[12, 12, :3] == f[11, 12, :3]).all()
        assert (f[12, 12, :3] == f[13, 12, :3]).all()
        assert (f[12, 12, :3] == f[12, 11, :3]).all()
        assert (f[12, 12, :3] == f[12, 13, :3]).all()
        assert tuple(f[12, 12, :3]) != SPECK
        assert f[12, 12, 3] == 255


def test_finish_preserves_single_pixel_details_by_default():
    frames = _speck_frames()
    palette = np.array([[10, 10, 10], [95, 140, 200], [200, 60, 40], SPECK], np.uint8)
    out = finish_frames(frames, max_colors=6, palette=palette)

    for f in out:
        assert tuple(f[12, 12, :3]) == SPECK
        assert f[12, 12, 3] == 255


def test_finish_outline_is_one_shared_palette_colour():
    frames = _speck_frames()
    out = finish_frames(frames, max_colors=6)

    seen = {tuple(int(v) for v in px) for f in out for px in f[..., :3][_edges(f)]}
    assert len(seen) == 1                       # one colour for every outline pixel of every frame
    outline = np.array(next(iter(seen)), np.uint8)
    used = _colors(out)
    assert any((outline == c).all() for c in used)      # a palette colour: the palette did not grow
    assert (outline == frames_palette(out)[-1]).all()   # and the darkest one


def test_finish_alpha_is_binary():
    frames = _speck_frames()
    frames[0][0, 0, :] = (120, 120, 160, 96)    # soft alpha, below the threshold: dropped
    frames[0][0, 1, :] = (120, 120, 160, 200)   # soft alpha, above it: kept
    out = finish_frames(frames, max_colors=6)

    for f in out:
        assert set(np.unique(f[..., 3]).tolist()) <= {0, 255}
    assert out[0][0, 0, 3] == 0
    assert out[0][0, 1, 3] == 255


def test_finish_does_not_touch_the_input_frames():
    frames = _speck_frames()
    keep = [f.copy() for f in frames]
    finish_frames(frames, max_colors=4)
    assert all(np.array_equal(a, b) for a, b in zip(frames, keep))


def _sheet() -> Image.Image:
    """Four small figures drawn on a 3px grid (30 native rows), chroma background."""
    rows, frame_width, gap = 30, 120, 9
    image = Image.new("RGB", (4 * (frame_width + gap), rows * BLOCK + 2 * gap), KEY)
    colors = np.array([(40, 90, 160), (150, 80, 50), (70, 140, 80), (200, 180, 90), (110, 70, 130)], np.uint8)
    rng = np.random.default_rng(23)
    for frame in range(4):
        x_offset = frame * (frame_width + gap) + gap
        for y in range(rows):
            if y < 8:
                spans = [(10, 26)]
            elif y < 18:
                spans = [(6, 30), (2, 6), (30, 34)]
            else:
                spans = [(7, 14), (18, 25)]
            for x0, x1 in spans:
                for x in range(x0, x1):
                    image.paste(tuple(int(c) for c in colors[rng.integers(len(colors))]),
                                (x_offset + x * BLOCK, gap + y * BLOCK, x_offset + (x + 1) * BLOCK, gap + (y + 1) * BLOCK))
    return image


def test_convert_sheet_finishes_animation_frames():
    conv = convert_sheet(_sheet(), KEY, 4, colors=8)

    assert len(conv.frames) == 4
    assert any(note.startswith("finish: ") for note in conv.notes)
    used = _colors(conv.frames)
    assert len(used) <= 8                                       # the outline reuses a palette colour
    assert {tuple(int(v) for v in c) for c in conv.palette} == {tuple(int(v) for v in c) for c in used}
    assert any(note == f"finish: {len(used)} colours" for note in conv.notes)
    for f in conv.frames:
        assert f.dtype == np.uint8 and set(np.unique(f[..., 3]).tolist()) <= {0, 255}
        assert len({tuple(int(v) for v in px) for px in f[..., :3][_edges(f)]}) == 1   # one outline colour


def test_convert_sheet_still_converts_and_snaps_to_the_locked_palette():
    palette = np.array([[12, 12, 12], [48, 96, 168], [152, 84, 52], [72, 140, 80], [204, 184, 92]], np.uint8)
    conv = convert_sheet(_sheet(), KEY, 4, colors=8, palette=palette)

    used = {tuple(int(v) for v in c) for c in _colors(conv.frames)}
    assert used and used <= {tuple(int(v) for v in c) for c in palette}
    assert {tuple(int(v) for v in c) for c in conv.palette} == used
    assert any(note.startswith("finish: ") for note in conv.notes)
