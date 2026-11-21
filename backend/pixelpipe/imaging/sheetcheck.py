"""Design-sheet size consistency (handbook §59): views share a size and baseline.

The model's own sense of size is not reliable, so the sheet is measured after drawing and, when it has exactly the expected
views, re-laid out: every figure scaled to the median height, feet on one baseline, evenly spaced. What cannot be fixed that way
(a view far off the others) is reported as `warn` / `fail` so the reviewer redraws it.
"""
from __future__ import annotations

import numpy as np
from PIL import Image

from .convert import chroma_mask, detect_sprites

WARN, FAIL = 0.06, 0.15   # height spread (max-min over median) of the raw sheet


def view_boxes(sheet: Image.Image, key: tuple[int, int, int]) -> list[tuple[int, int, int, int]]:
    boxes = detect_sprites(~chroma_mask(np.asarray(sheet.convert("RGB")).astype(int), key))
    height = max((y1 - y0 for _, y0, _, y1 in boxes), default=0)
    return sorted((box for box in boxes if box[3] - box[1] >= height * .5), key=lambda box: box[0])


def check_sheet(sheet: Image.Image, key: tuple[int, int, int], views: int = 4) -> tuple[dict, Image.Image | None]:
    """(report, normalised sheet or None). The report always says what was found."""
    boxes = view_boxes(sheet, key)
    if len(boxes) != views:
        return {"verdict": "fail", "views": len(boxes), "note": f"找到 {len(boxes)} 个视角，应为 {views} 个"}, None
    hs = [int(y1 - y0) for _, y0, _, y1 in boxes]
    med = float(np.median(hs))
    spread = float((max(hs) - min(hs)) / med)
    feet = [int(y1) for _, _, _, y1 in boxes]
    verdict = "fail" if spread > FAIL else "warn" if spread > WARN else "pass"
    report = {"verdict": verdict, "views": views, "heights": hs, "height_spread": round(spread, 3),
              "feet_spread": round(float((max(feet) - min(feet)) / med), 3)}
    if verdict != "pass":
        report["note"] = f"{views} 个视角身高相差 {round(spread * 100)}%，已按中位身高统一，请核对"
    return report, normalise(sheet, boxes, key, med)


def snap_background(img: Image.Image, key: tuple[int, int, int]) -> Image.Image:
    """The model's background is only near the key colour (about 6 levels off, with noise). A figure cut out of it and pasted on a
    canvas of the exact key would sit in a visible block of the slightly different colour, so first make every background pixel
    exactly the key; the figure's own pixels (edges included, they are outside the chroma mask) stay as drawn."""
    rgb = np.asarray(img.convert("RGB")).astype(int)
    out = np.where(chroma_mask(rgb, key)[..., None], np.array(key), rgb).astype(np.uint8)
    return Image.fromarray(out, "RGB")


def normalise(sheet: Image.Image, boxes, key: tuple[int, int, int], height: float) -> Image.Image:
    """Cut each figure, scale it to `height`, put them side by side on a shared baseline."""
    pad = max(8, int(height * 0.12))
    sheet = snap_background(sheet, key)
    figs = []
    for x0, y0, x1, y1 in boxes:
        crop = sheet.crop((x0, y0, x1, y1))
        f = height / (y1 - y0)
        size = (max(1, round((x1 - x0) * f)), round(height))
        figs.append(crop.resize(size, Image.Resampling.LANCZOS if f < 1 else Image.Resampling.BICUBIC))
    w = sum(f.width for f in figs) + pad * (len(figs) + 1)
    h = round(height) + pad * 2
    out = Image.new("RGB", (w, h), key)
    x = pad
    for f in figs:
        out.paste(f, (x, pad))
        x += f.width + pad
    return out


def split_views(sheet: Image.Image, key: tuple[int, int, int], views: int = 4) -> list[Image.Image]:
    """Cut a drawn row of `views` figures into one image each (§59.20), left to right. Every cut has the same canvas size with the
    feet on one baseline and is not rescaled, so the pixel grid stays as drawn. When the figures cannot be told apart the row is
    cut into equal columns instead (the static gates then report what is wrong)."""
    rgb_img = snap_background(sheet, key)
    boxes = detect_sprites(~chroma_mask(np.asarray(rgb_img).astype(int), key))
    if len(boxes) > views:
        boxes = sorted(boxes, key=lambda b: b[3] - b[1])[-views:]
    if len(boxes) != views:
        w = rgb_img.width // views
        return [rgb_img.crop((i * w, 0, (i + 1) * w, rgb_img.height)) for i in range(views)]
    boxes = sorted(boxes, key=lambda b: b[0])
    bw, bh = max(x1 - x0 for x0, _, x1, _ in boxes), max(y1 - y0 for _, y0, _, y1 in boxes)
    pad = max(8, int(bh * 0.25))
    out = []
    for x0, y0, x1, y1 in boxes:
        img = Image.new("RGB", (bw + 2 * pad, bh + 2 * pad), key)
        img.paste(rgb_img.crop((x0, y0, x1, y1)), (pad + (bw - (x1 - x0)) // 2, pad + bh - (y1 - y0)))
        out.append(img)
    return out
