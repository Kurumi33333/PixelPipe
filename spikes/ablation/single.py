"""Condition G: one image per frame. Base = an approved smith frame placed where the guide's figure stands; guide = that frame's legs.
    cd backend && .venv/Scripts/python ../spikes/ablation/single.py --reps=1"""
import sys, concurrent.futures as cf
from pathlib import Path
sys.path.insert(0, ".")
import numpy as np
from PIL import Image
from pixelpipe.workbench import get_workbench
from pixelpipe.imaging.poseguide import draw_cell, pose_text_side
from pixelpipe import generation
HERE = Path(__file__).resolve().parent
CELL = (768, 1024)
PROMPT = """Call your built-in image generation tool exactly ONCE, then reply "done" and stop.
The generated image may not be shown back to you; that is expected. Do NOT call the tool again, do NOT retry.
Do NOT run any shell commands, do NOT read, write, copy or move any files.

Image content: ONE pixel-art character for a 2D game, a single walk-cycle frame.
- The FIRST attached image is the character (a blacksmith), already drawn in the right pixel-art style, facing right. The SECOND attached image is a leg guide: only the two legs and feet (dark and light grey) of the pose this frame must have.
- Redraw the character from the first image in exactly the same place, same size, same pixel style, same palette. Keep the head, hair, beard, shirt, apron and boots design identical. Change ONLY the legs, feet and arms: this frame's pose (the character faces right; "nearest" means the side of the body closest to the viewer): {legs}. The leg guide shows the same legs.
- The guide's legs are only a reference: do not draw their grey colour or outline.
- Background: solid flat magenta #FF00FF everywhere, no shadows, no text, no border. Image aspect: portrait, 3:4. Exactly one character, centered, same position as in the first image."""

def base_image(wb):
    cand = wb.candidate(485); d = Path(cand["conv_dir"]) / "frames"
    f = Image.open(sorted(d.glob("*.png"))[2]).convert("RGBA")   # frame 3: legs together = easiest neutral pose
    H = int(CELL[1] * 0.56 / 0.56 * 0.56 * 1.0)
    h = int(CELL[1] * 0.56); w = int(f.width * h / f.height)
    f = f.resize((w, h), Image.NEAREST)
    im = Image.new("RGB", CELL, (255, 0, 255)); im.paste(f, ((CELL[0] - w) // 2, int(CELL[1] * 0.90) - h), f)
    p = HERE / "single_base.png"; im.save(p); return p

def run(wb, base, i, rep):
    out = HERE / "runs_single2" / f"G_{i + 1}_{rep}"
    if (out / "raw_1.png").exists(): return i, "cached"
    gp = HERE / f"single_guide_{i + 1}.png"
    draw_cell(i, "e", CELL, 0.56, 8, legs_only=True).save(gp)
    prompt = PROMPT.format(legs=pose_text_side("e")[i])
    meta = generation.generate(prompt, [base, gp], out, wb.p.gen["timeout_s"], Path(".").resolve().parent)
    return i, meta["status"]

if __name__ == "__main__":
    reps = next((int(a[7:]) for a in sys.argv if a.startswith("--reps=")), 1)
    wb = get_workbench("echo"); base = base_image(wb)
    with cf.ThreadPoolExecutor(8) as ex:
        for f in cf.as_completed([ex.submit(run, wb, base, i, r) for r in range(1, reps + 1) for i in range(8)]): print(*f.result(), flush=True)
    print("done")
