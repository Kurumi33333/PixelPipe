"""Colour-coded mannequin video frames (Flow) as a generic motion guide, applied to several characters.
    python mann.py --n=2"""
import sys, concurrent.futures as cf
from pathlib import Path
sys.path.insert(0, "../../backend")
from pixelpipe.workbench import get_workbench
from pixelpipe.prompts import compile_prompt
from pixelpipe import generation
HERE = Path(__file__).resolve().parent
CHARS = ["villager_smith", "human_knight", "villager_gran", "human_mage", "villager_child"]
REF = HERE.parent.parent / "projects/echo/guides/mannequin_walk_e_4x2.png"
MOTION = ("\n- Motion reference: the LAST attached image is a grid of 8 frames of a wooden mannequin walking to the right (same cells, same order), "
          "colour coded: the arm nearest to the camera is RED, the leg nearest to the camera is ORANGE, the arm on the far side is BLUE, the leg on the far side is CYAN. "
          "In each cell copy exactly the mannequin's pose: which leg is forward (use the colours to tell the near and the far leg apart), where each foot is, "
          "how far each arm swings forward or back, the torso lean. Draw the character from the design sheet in every cell, with ITS OWN proportions, size, face, outfit, "
          "carried items and pixel-art style; the near arm and near leg of the character do what the red arm and orange leg do, the far arm and far leg do what the blue arm and cyan leg do "
          "(an arm holding an item still swings with the steps). The character always stays in pure side profile facing right, and the torso keeps the same width in every cell. "
          "Do NOT draw the mannequin, its colours or its wooden look.")


def run(wb, cid, k):
    out = HERE / "runs_mann" / f"{cid}_{k}"
    if (out / "raw_1.png").exists(): return cid, k, "cached"
    s = wb.spec(269); ch = wb.character(cid); cdef = {**s["clip_def"]}
    ref = wb._sheet_ref(cid)
    spec = compile_prompt(wb.p, ch, cdef, "e", [], reference=True, block_px=6)
    meta = generation.generate(spec + MOTION, [ref, REF], out, 1500, Path(".").resolve().parent)
    return cid, k, meta["status"]


if __name__ == "__main__":
    n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 2)
    wb = get_workbench("echo")
    jobs = [(c, k) for k in range(1, n + 1) for c in CHARS]
    with cf.ThreadPoolExecutor(6) as ex:
        for f in cf.as_completed([ex.submit(run, wb, c, k) for c, k in jobs]): print(*f.result(), flush=True)
    print("done")
