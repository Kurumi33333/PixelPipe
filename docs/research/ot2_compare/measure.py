"""Measure our screenshots with the same metrics as the OT2 reference set (see ../ot2_gap_analysis.md).

    python docs/research/ot2_compare/measure.py <shots_dir> [tag]

Prints per-shot metrics next to the OT2 range from metrics.json and writes <tag>_side_by_side.png.
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

HERE = Path(__file__).parent
SHOTS = ["plaza_0", "village_1", "steps_0", "meadow_0"]
KEYS = ["lum", "contrast", "sat", "dark", "bright", "warm"]


def metrics(im: Image.Image) -> dict:
    a = np.asarray(im).astype(float) / 255; r, g, b = a[..., 0], a[..., 1], a[..., 2]
    L = 0.2126 * r + 0.7152 * g + 0.0722 * b; mx = a.max(2); mn = a.min(2)
    S = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-6), 0)
    lap = np.asarray(im.convert("L").filter(ImageFilter.FIND_EDGES)).astype(float)
    bands = [float(lap[i * 90:(i + 1) * 90].var()) for i in range(5)]; m = max(bands)
    return dict(lum=round(L.mean(), 3), contrast=round(L.std(), 3), sat=round(S.mean(), 3), dark=round((L < 0.12).mean(), 3),
                bright=round((L > 0.8).mean(), 3), warm=round((r - b).mean(), 3), sharp_profile=[round(x / m, 2) for x in bands])


def main(shots: str, tag: str = "now") -> None:
    ref = json.loads((HERE / "metrics.json").read_text())
    ot = {k: v for k, v in ref.items() if k.startswith("ot2")}
    print("OT2 range:", {k: (min(v[k] for v in ot.values()), max(v[k] for v in ot.values())) for k in KEYS},
          "bottom sharpness:", [v["sharp_profile"][-1] for v in ot.values()])
    out, ims = {}, []
    for s in SHOTS:
        im = Image.open(Path(shots) / f"{s}.png").convert("RGB").resize((800, 450), Image.LANCZOS)
        ims.append(im); out[s] = metrics(im); print(s, out[s])
    avg = {k: round(float(np.mean([v[k] for v in out.values()])), 3) for k in KEYS}
    print("ours avg:", avg, "bottom sharpness:", [v["sharp_profile"][-1] for v in out.values()])
    (HERE / f"metrics_{tag}.json").write_text(json.dumps(out, indent=1))
    sheet = Image.new("RGB", (1600, 1800), (20, 20, 20))
    for i, n in enumerate(list(ot)):
        sheet.paste(Image.open(HERE / f"{n}.png"), (0, i * 450))
    for i, im in enumerate(ims):
        sheet.paste(im, (800, i * 450))
    sheet.save(HERE / f"{tag}_side_by_side.png")


if __name__ == "__main__":
    main(*sys.argv[1:3])
