"""V3 (video frames as motion reference, direct prompt) applied to other characters.
    python others.py --n=2"""
import sys, concurrent.futures as cf
from pathlib import Path
sys.path.insert(0, "../../backend")
from pixelpipe.workbench import get_workbench
from pixelpipe.prompts import compile_prompt
from pixelpipe import generation
HERE = Path(__file__).resolve().parent
CHARS = ["human_mage", "human_knight", "villager_gran", "villager_child", "beastfolk_fox"]
REF = HERE.parent.parent / "projects/echo/guides/video_walk_e_4x2.png"
MOTION = ("\n- Motion reference: the LAST attached image is a grid of 8 real video frames of a different man walking to the right (same cells, same order). "
          "In each cell copy exactly his pose: which leg is forward, foot positions, arm swing, torso lean. Draw the character from the design sheet, with ITS OWN "
          "proportions, size, face, outfit and pixel-art style; the head, face, hair and clothes stay the same drawing in every cell. "
          "Do not copy the reference man's looks, clothes or realistic rendering.")

def run(wb, cid, k):
    out = HERE / "runs_others" / f"{cid}_{k}"
    if (out / "raw_1.png").exists(): return cid, k, "cached"
    s = wb.spec(269); ch = wb.character(cid); cdef = {**s["clip_def"]}
    ref = wb._sheet_ref(cid)
    spec = compile_prompt(wb.p, ch, cdef, "e", [], reference=True, block_px=6)
    prompt = spec + MOTION
    meta = generation.generate(prompt, [ref, REF], out, 1500, Path(".").resolve().parent)
    return cid, k, meta["status"]

if __name__ == "__main__":
    n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 2)
    wb = get_workbench("echo")
    jobs = [(c, k) for k in range(1, n + 1) for c in CHARS]
    with cf.ThreadPoolExecutor(6) as ex:
        for f in cf.as_completed([ex.submit(run, wb, c, k) for c, k in jobs]): print(*f.result(), flush=True)
    print("done")
