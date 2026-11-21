import numpy as np
from PIL import Image

from pixelpipe.imaging.convert import CHARACTER_ROWS, convert_sheet

KEY = (255, 0, 255)
BLOCK = 3


def _tall_sheet() -> Image.Image:
    """Four 140-row figures drawn on a 3px grid, with fixed random block colours."""
    rows, frame_width = 140, 180
    image = Image.new("RGB", (frame_width * 4, (rows + 8) * BLOCK), KEY)
    colors = np.array([
        (42, 88, 150), (150, 82, 44), (72, 142, 76),
        (214, 174, 72), (112, 70, 128), (196, 198, 205),
    ], dtype=np.uint8)
    rng = np.random.default_rng(417)
    y_offset = 4 * BLOCK

    for frame in range(4):
        x_offset = frame * frame_width
        for y in range(rows):
            if y < 30:
                spans = [(17, 35)]
            elif y < 105:
                spans = [(8, 44)]
            else:
                spans = [(10, 24), (28, 42)]
            if 38 <= y < 75:
                spans.extend([(2, 8), (44, 50)])

            for x0, x1 in spans:
                for x in range(x0, x1):
                    color = tuple(int(c) for c in colors[rng.integers(len(colors))])
                    image.paste(
                        color,
                        (x_offset + x * BLOCK, y_offset + y * BLOCK,
                         x_offset + (x + 1) * BLOCK, y_offset + (y + 1) * BLOCK),
                    )
    return image


def _opaque_height(frame: np.ndarray) -> int:
    ys = np.flatnonzero(frame[..., 3].any(axis=1))
    return int(ys[-1] - ys[0] + 1) if len(ys) else 0


def test_convert_sheet_coarsens_tall_sprites_on_the_source_grid():
    conv = convert_sheet(_tall_sheet(), KEY, 4)

    assert len(conv.frames) == 4
    assert all(40 <= _opaque_height(frame) <= 56 for frame in conv.frames)
    assert conv.raw_height is not None and conv.raw_height > CHARACTER_ROWS * 1.15
    assert any(note.startswith("coarse grid to 48 rows (grid x") for note in conv.notes)
    assert conv.block_px[0] > BLOCK and conv.block_px[1] > BLOCK


def test_convert_sheet_does_not_upscale_sprites_under_the_row_threshold():
    conv = convert_sheet(_tall_sheet(), KEY, 4, rows=122)

    assert conv.native_sizes[0][1] == 140
    assert max(abs(px - BLOCK) for px in conv.block_px) < 0.05
    assert not any(note.startswith("coarse grid") for note in conv.notes)


def test_scale_to_takes_precedence_over_rows():
    sheet = _tall_sheet()
    default_rows = convert_sheet(sheet, KEY, 4, scale_to=80)
    tiny_rows = convert_sheet(sheet, KEY, 4, scale_to=80, rows=1)

    assert tiny_rows.native_sizes == default_rows.native_sizes
    assert tiny_rows.block_px == default_rows.block_px
    assert tiny_rows.notes == default_rows.notes
    assert all(np.array_equal(a, b) for a, b in zip(tiny_rows.frames, default_rows.frames))
