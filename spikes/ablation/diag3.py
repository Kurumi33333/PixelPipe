import sys
sys.path.insert(0, "../../backend")
import numpy as np
from pathlib import Path
from PIL import Image, ImageDraw
from pixelpipe.workbench import get_workbench
from pixelpipe.imaging.convert import convert_sheet
HERE = Path(__file__).parent; PRE = HERE.parent.parent / "previews"
wb = get_workbench("echo"); s = wb.spec(269)
cls = {}
CH = ["human_mage", "human_knight", "villager_gran", "villager_child", "beastfolk_fox"]
S = 3; num = 0
for cid in CH:
    rows = []
    for k in (1, 2):
        num += 1
        sheet = Image.open(HERE / "runs_others" / f"{cid}_{k}" / "raw_1.png")
        conv = convert_sheet(sheet, wb.p.chroma_rgb(), 8, wb.p.art["palette_colors"], None, equalize=True)
        fr = conv.frames; rows.append((num, fr))
        W = max(f.shape[1] for f in fr); H = max(f.shape[0] for f in fr); G = 4; out = []
        for f in fr:
            bg = Image.new("RGBA", (W * G, H * G), (70, 70, 80, 255)); fi = Image.fromarray(f, "RGBA").resize((f.shape[1] * G, f.shape[0] * G), Image.NEAREST)
            bg.alpha_composite(fi, ((W - f.shape[1]) * G // 2, (H - f.shape[0]) * G)); out.append(bg.convert("RGB"))
        out[0].save(PRE / f"O{num:02d}_{cid}_{k}.gif", save_all=True, append_images=out[1:], duration=110, loop=0)
    H = max(f.shape[0] for _, fr in rows for f in fr); W = max(f.shape[1] for _, fr in rows for f in fr)
    im = Image.new("RGB", (8 * (W * S + 4), 2 * (H * S + 4)), (60, 60, 70))
    for j, (n, fr) in enumerate(rows):
        for i, f in enumerate(fr):
            fi = Image.fromarray(f, "RGBA").resize((f.shape[1] * S, f.shape[0] * S), Image.NEAREST)
            im.paste(fi, (i * (W * S + 4) + (W * S - fi.width) // 2, j * (H * S + 4) + (H - f.shape[0]) * S), fi)
        ImageDraw.Draw(im).text((2, 2 + j * (H * S + 4)), f"#{n}", fill=(255, 255, 0))
    im.save(PRE / f"others_{cid}.png"); print(cid, im.size)
