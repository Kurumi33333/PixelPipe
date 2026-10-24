import sys
sys.path.insert(0, ".")
import numpy as np
from pathlib import Path
from PIL import Image, ImageDraw
import analyze as A
HERE = Path(__file__).parent
names = sys.argv[2:]; out = sys.argv[1]
rs = []
for n in names:
    r = A.analyse(HERE / "runs_self" / n / "raw_1.png"); rs.append((n, r))
    print(n, "up_iou", round(r["up_iou_min"],2), "W", np.round(r["Warr"],2), "arm", round(A.arm_score(r["frames"])[0],2) if isinstance(A.arm_score(r["frames"]),tuple) else A.arm_score(r["frames"]))
S = 3
g = Image.open(HERE.parent.parent / "projects/echo/guides" / ("video_walk_e_4x2.png" if "V" == names[0][0] else ("walk_body_e_4x2.png" if "body" in names[0] else "walk_limbs_e_4x2.png"))).convert("RGB")
cw, ch = g.width // 4, g.height // 2
gs = [g.crop(((i % 4) * cw, (i // 4) * ch, (i % 4 + 1) * cw, (i // 4 + 1) * ch)).crop((0, 130, cw, 500)).resize((100, 96)) for i in range(8)]
H = max(f.shape[0] for _, r in rs for f in r["frames"]); Wd = max(f.shape[1] for _, r in rs for f in r["frames"])
cell = (max(Wd * S, 100) + 4, H * S + 4)
im = Image.new("RGB", (8 * cell[0], 96 + len(rs) * cell[1]), (60, 60, 70))
for i, t in enumerate(gs): im.paste(t, (i * cell[0], 0))
for j, (n, r) in enumerate(rs):
    for i, f in enumerate(r["frames"]):
        fi = Image.fromarray(f, "RGBA").resize((f.shape[1] * S, f.shape[0] * S), Image.NEAREST)
        im.paste(fi, (i * cell[0], 96 + j * cell[1] + (H - f.shape[0]) * S), fi)
    ImageDraw.Draw(im).text((2, 98 + j * cell[1]), n, fill=(255, 255, 0))
im.save(out); print(im.size)
