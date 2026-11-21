"""The still views of one character share one palette and one height (HANDBOOK §63)."""
import numpy as np
from PIL import Image

from pixelpipe.imaging.convert import build_palette, convert_sheet, oklab, shared_look

KEY = (255, 0, 255)


def _figure(h: int, body: tuple[int, int, int]) -> Image.Image:
    a = np.zeros((160, 100, 3), np.uint8)
    a[:] = KEY
    a[10:10 + h, 30:70] = body
    a[10:10 + h // 4, 40:60] = (200, 160, 120)
    return Image.fromarray(a)


def test_oklab_merges_near_identical_darks():
    px = np.array([(20, 20, 20)] * 40 + [(22, 21, 20)] * 40 + [(200, 40, 40)] * 40, np.uint8)
    pal = build_palette(px, 2)
    assert len(pal) == 2 and any(abs(int(c[0]) - 200) < 5 for c in pal)   # the two darks became one, the red stayed
    assert oklab(np.array([255, 255, 255]))[0] > 0.99


def test_views_share_palette_and_height():
    sheets = [_figure(120, (90, 60, 40)), _figure(100, (94, 62, 41)), _figure(110, (88, 58, 38))]
    look = shared_look(sheets, KEY, 8)
    outs = [convert_sheet(s, KEY, 1, 8, single=True, palette=np.array(look["palette"]), fit_height=look["height"]) for s in sheets]
    cols = [set(map(tuple, c.frames[0][c.frames[0][..., 3] > 0][:, :3])) for c in outs]
    assert len(set().union(*cols)) <= 8
    hs = [c.native_sizes[0][1] for c in outs]
    assert max(hs) - min(hs) <= 2


def test_views_regrid_to_game_height():
    """§341: a view drawn at any block size is re-gridded to the class height, not stretched."""
    sheets = [_figure(120, (90, 60, 40)), _figure(150, (94, 62, 41))]
    look = shared_look(sheets, KEY, 8, scale_to=64)
    assert look["height"] == 64
    for s in sheets:
        c = convert_sheet(s, KEY, 1, 8, single=True, palette=np.array(look["palette"]), fit_height=64, scale_to=64)
        assert abs(c.native_sizes[0][1] - 64) <= 2


def test_wide_side_views_keep_all_pixels_in_the_class_cell():
    sprite = np.full((24, 36, 3), KEY, np.uint8)
    sprite[3:12, 4:11] = (200, 160, 120)
    sprite[10:18, 7:25] = (90, 60, 40)
    sprite[12:16, 24:32] = (90, 60, 40)
    sprite[17:21, 8:11] = sprite[17:21, 21:24] = (90, 60, 40)
    for pixels in (sprite, sprite[:, ::-1]):
        sheet = Image.fromarray(pixels).resize((144, 96), Image.Resampling.NEAREST)
        unrestricted = convert_sheet(sheet, KEY, 1, single=True, scale_to=18, fit_height=18)
        fitted = convert_sheet(sheet, KEY, 1, class_cell=(32, 24), single=True, scale_to=18, fit_height=18)
        assert fitted.cell == (32, 24) and fitted.fits_class_cell
        original = Image.fromarray(unrestricted.frames[0])
        result = Image.fromarray(fitted.frames[0])
        assert np.array_equal(np.asarray(result.crop(result.getbbox())), np.asarray(original.crop(original.getbbox())))


def test_green_screen_preserves_bright_magenta_on_the_sprite():
    green = (0, 255, 0)
    accent = (236, 35, 217)
    art = Image.new("RGB", (28, 32), green)
    art.paste((80, 33, 118), (7, 4, 21, 28))
    art.paste(accent, (10, 9, 18, 16))
    sheet = art.resize((112, 128), Image.Resampling.NEAREST)
    frame = convert_sheet(sheet, green, 1, single=True, fit_height=24, scale_to=24).frames[0]
    assert np.any((frame == (*accent, 255)).all(axis=-1))
    assert not np.any((frame == (*green, 255)).all(axis=-1))
