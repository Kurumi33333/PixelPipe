"""Compare each frame's source size vs recovered native size: is the effective
scale (source px per native px) the same for every frame and both axes?"""
import sys

import numpy as np
from PIL import Image

from process import detect_sprites
from process_v2 import magenta_mask, native_sprite

rgb = np.asarray(Image.open(sys.argv[1]).convert("RGB")).astype(int)
fg = ~magenta_mask(rgb)
print("frame  src_w src_h  nat_w nat_h  sx(px/blk) sy(px/blk)  aspect_src aspect_nat")
for n, (x0, y0, x1, y1) in enumerate(detect_sprites(fg), 1):
    pad = 4
    sl = (slice(max(y0 - pad, 0), y1 + pad), slice(max(x0 - pad, 0), x1 + pad))
    col, a, _ = native_sprite(rgb[sl], fg[sl])
    ys, xs = np.nonzero(a)
    nw, nh = xs.max() - xs.min() + 1, ys.max() - ys.min() + 1
    sw, sh = x1 - x0, y1 - y0
    print(
        f"{n:5d}  {sw:5d} {sh:5d}  {nw:5d} {nh:5d}  {sw / nw:10.2f} {sh / nh:10.2f}"
        f"  {sw / sh:10.3f} {nw / nh:10.3f}"
    )
