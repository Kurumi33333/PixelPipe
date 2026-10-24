import sys
sys.path.insert(0, ".")
from pathlib import Path
from PIL import Image
import analyze as A
HERE = Path(__file__).parent
for n in sys.argv[1:]:
    r = A.analyse(HERE / "runs_self" / n / "raw_1.png"); fr = r["frames"]
    W = max(f.shape[1] for f in fr); H = max(f.shape[0] for f in fr); S = 4
    out = []
    for f in fr:
        bg = Image.new("RGBA", (W * S, H * S), (70, 70, 80, 255))
        fi = Image.fromarray(f, "RGBA").resize((f.shape[1] * S, f.shape[0] * S), Image.NEAREST)
        bg.alpha_composite(fi, ((W - f.shape[1]) * S // 2, (H - f.shape[0]) * S)); out.append(bg.convert("RGB"))
    p = HERE.parent.parent / "previews" / f"{n}.gif"
    out[0].save(p, save_all=True, append_images=out[1:], duration=110, loop=0); print(p)
