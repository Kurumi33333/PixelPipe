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
