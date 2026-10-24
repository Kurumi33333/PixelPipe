"""Condition H: no pose text from us. Codex studies the guide itself, writes its own per-cell analysis, then writes its own image prompt.
    cd backend && .venv/Scripts/python ../spikes/ablation/selfunderstand.py --n=3"""
import sys, concurrent.futures as cf
from pathlib import Path
sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench
from pixelpipe.prompts import compile_prompt
from pixelpipe.imaging.poseguide import guide_path
from pixelpipe import generation
HERE = Path(__file__).resolve().parent
TASK = """You will make a pixel-art walk-cycle sprite sheet. Image 1 is the character's design sheet. Image 2 is a pose guide laid out exactly like the output grid (4 columns x 2 rows, 8 cells, read left-to-right, top row first): in every cell it shows the pose that frame must have ({what}).

Step 1 (do not skip, do it before drawing): study image 2 very carefully, cell by cell. For each of the 8 cells write down, in your own words, exactly what the figure is doing: where each leg and each foot is (which one is nearer to the camera, which one is ahead in the walking direction, which foot is lifted, how far apart the feet are){arms}. Then check the 8 cells together as one continuous walk cycle (how each cell turns into the next, and the last into the first) and note anything you must watch out for.

Step 2: call your image generation tool exactly ONCE with a prompt that you write yourself from your analysis, so that every cell of the output reproduces the guide's pose of that cell, drawn with the character from image 1 (the head, face, hair, beard, shirt and apron must be the very same drawing in every cell; only legs{armsw} change). Your tool prompt must also carry the sheet specification below. Do NOT run shell commands, do NOT read or write files, do NOT call the tool twice. After the image, reply "done".

Sheet specification (copy it into your tool prompt):
{spec}
"""
def build(wb, cond):
    s = wb.spec(269); ch = wb.character(s["character_id"]); cdef = {**s["clip_def"]}
    ref = wb._sheet_ref(s["character_id"]); cols, rows = wb.p.sheet_layout(8); canvas = tuple(wb.p.gen["canvas"])
    spec = compile_prompt(wb.p, ch, cdef, "e", [], reference=True, block_px=6)
    spec = spec.split("\n", 3)[3] if spec.startswith("Call your") else spec
    spec = "\n".join(l for l in spec.splitlines() if not l.startswith(("Call your", "The generated image", "Do NOT run")))
    if cond == "H1_legs":
        g = guide_path(wb.p.root, "walk_legs", "e", canvas, cols, rows, 8)
        return TASK.format(what="only the two legs and feet, dark and light grey, no body", arms="", armsw="", spec=spec), [ref, g]
    if cond in ("V2_video", "V3_video_direct"):
        g = HERE.parent.parent / "projects/echo/guides/video_walk_e_4x2.png"
        what = "real video frames of a different man walking: copy ONLY his pose (legs, feet, arms, torso lean, head height), not his looks, proportions, outfit or art style"
        if cond == "V3_video_direct":
            sp = spec + "\n- Motion reference: the LAST attached image is a grid of 8 real video frames of a different man walking to the right (same cells, same order). In each cell copy exactly his pose: which leg is forward, foot positions, arm swing, torso lean. Draw the character from the design sheet, with ITS OWN proportions, face, outfit and pixel-art style; the head, face, hair, beard, shirt and apron stay the same drawing in every cell. Do not copy the reference man's looks or realistic rendering."
            return "Call your built-in image generation tool exactly ONCE, then reply done. Do not run shell commands or read/write files.\n\n" + sp, [ref, g]
        return TASK.format(what=what, arms=" and each arm", armsw=" and arms", spec=spec), [ref, g]
    if cond == "H4_body":
        g = guide_path(wb.p.root, "walk_body", "e", canvas, cols, rows, 8)
        return TASK.format(what="a grey figure with a head (the nose bump shows the facing direction), a torso, two arms and two legs, a darker and a lighter grey for the two sides of the body", arms=" and each arm", armsw=" and arms", spec=spec), [ref, g]
    if cond == "H5_limbs_side":
        g = guide_path(wb.p.root, "walk_limbs", "e", canvas, cols, rows, 8)
        t = TASK.format(what="the two legs and the two arms as grey bars, a darker and a lighter grey for the two sides of the body; no head, no torso", arms=" and each arm", armsw=" and arms", spec=spec)
        return t.replace("Step 2:", "Important: every cell is a pure SIDE view of the character facing right, in every cell, also when the legs pass each other and the limbs overlap: the body never turns toward the viewer, the shoulders and torso keep the same width and shape.\n\nStep 2:"), [ref, g]
    if cond == "H3_limbs":
        g = guide_path(wb.p.root, "walk_limbs", "e", canvas, cols, rows, 8)
        return TASK.format(what="the two legs and the two arms as grey bars, a darker and a lighter grey for the two sides of the body; no head, no torso", arms=" and each arm", armsw=" and arms", spec=spec), [ref, g]
    g = guide_path(wb.p.root, "walk", "e", canvas, cols, rows, 8)
    return TASK.format(what="a grey mannequin", arms=" and each arm", armsw=" and arms", spec=spec), [ref, g]

def run(wb, cond, k):
    out = HERE / "runs_self" / f"{cond}_{k}"
    if (out / "raw_1.png").exists(): return cond, k, "cached"
    prompt, refs = build(wb, cond)
    meta = generation.generate(prompt, refs, out, 1500, Path(".").resolve().parent, codex_args=["-m", "gpt-6-luna", "-c", 'model_reasoning_effort="xhigh"'])
    return cond, k, meta["status"]

if __name__ == "__main__":
    n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 3)
    conds = next((a[8:].split(",") for a in sys.argv if a.startswith("--conds=")), ["H1_legs", "H2_full"])
    wb = get_workbench("echo")
    jobs = [(c, k) for k in range(1, n + 1) for c in conds]
    with cf.ThreadPoolExecutor(6) as ex:
        for f in cf.as_completed([ex.submit(run, wb, c, k) for c, k in jobs]): print(*f.result(), flush=True)
    print("done")
