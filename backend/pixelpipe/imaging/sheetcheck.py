"""Design-sheet size consistency (handbook §59): the four views must be the same size on one baseline.

The model's own sense of size is not reliable, so the sheet is measured after drawing and, when it has exactly the expected
views, re-laid out: every figure scaled to the median height, feet on one baseline, evenly spaced. What cannot be fixed that way
(a view far off the others) is reported as `warn` / `fail` so the reviewer redraws it.
"""
from __future__ import annotations

import numpy as np
from PIL import Image

from .convert import chroma_mask, detect_sprites

WARN, FAIL = 0.06, 0.15   # height spread (max-min over median) of the raw sheet


def check_sheet(sheet: Image.Image, key: tuple[int, int, int], views: int = 4) -> tuple[dict, Image.Image | None]:
    """(report, normalised sheet or None). The report always says what was found."""
    rgb = np.asarray(sheet.convert("RGB")).astype(int)
    fg = ~chroma_mask(rgb, key)
    boxes = detect_sprites(fg)
    if len(boxes) > views:   # small leftovers (a palette strip, stray marks) are not views: keep the tallest, in reading order
        boxes = sorted(sorted(boxes, key=lambda b: b[3] - b[1])[-views:], key=lambda b: b[0])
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
        report["note"] = f"四个视角身高相差 {round(spread * 100)}%，已按中位身高统一，请核对"
    return report, normalise(sheet, boxes, key, med)


def normalise(sheet: Image.Image, boxes, key: tuple[int, int, int], height: float) -> Image.Image:
    """Cut each figure, scale it to `height`, put them side by side on a shared baseline."""
    pad = max(8, int(height * 0.12))
    figs = []
    for x0, y0, x1, y1 in boxes:
        crop = sheet.convert("RGB").crop((x0, y0, x1, y1))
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
