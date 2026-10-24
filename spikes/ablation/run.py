"""Ablation: which part of the pose guidance makes the image model follow the walk (or not)? Side view (spec 269), Codex.

    cd backend && .venv/Scripts/python ../spikes/ablation/run.py --n=3 [--conds=A,B,...] [--workers=6]
Raw sheets land in spikes/ablation/runs/<cond>_<k>/raw_1.png (no database, no gating); analyse.py measures them.
"""
import sys, concurrent.futures as cf
from pathlib import Path
sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench
from pixelpipe.prompts import compile_prompt
from pixelpipe.imaging.poseguide import guide_path, pose_text
from pixelpipe import generation

HERE = Path(__file__).resolve().parent
SPEC = 269


def build(wb, cond):
    s = wb.spec(SPEC)
    ch = wb.character(s["character_id"]); cdef = {**s["clip_def"]}
    ref = wb._sheet_ref(s["character_id"])
    cols, rows = wb.p.sheet_layout(cdef["frames"]); canvas = tuple(wb.p.gen["canvas"])
    def prompt(**kw):
        return compile_prompt(wb.p, ch, cdef, s["direction"], [], reference=ref is not None, block_px=6, **kw)
    legs = pose_text(8, legs_only=True)
    txt = "\n- Legs in each frame (the character's own left and right): " + " ".join(f"Frame {i + 1}: {t}." for i, t in enumerate(legs)) + "\n"
    def with_text(p):
        i = p.index("\n- Layout:")
        return p[:i] + txt.rstrip("\n") + p[i:]
    refs = [ref] if ref else []
    full = guide_path(wb.p.root, "walk", s["direction"], canvas, cols, rows, 8)
    lg = guide_path(wb.p.root, "walk_legs", s["direction"], canvas, cols, rows, 8)
    if cond == "A_none":
        return prompt(), refs
    if cond == "B_full":
        return prompt(pose_guide=True), refs + [full]
    if cond == "C_legs":
        return prompt(pose_guide=True, pose_legs=True), refs + [lg]
    if cond == "D_text":
        return with_text(prompt()), refs
    if cond == "E_legs_text":
        return prompt(pose_guide=True, pose_legs=True, pose_steps=legs), refs + [lg]
    if cond == "F_full_text":
        return prompt(pose_guide=True, pose_steps=pose_text(8)), refs + [full]
    raise SystemExit(cond)


def run_one(wb, cond, k):
    out = HERE / "runs" / f"{cond}_{k}"
    if (out / "raw_1.png").exists():
        return cond, k, "cached"
    prompt, refs = build(wb, cond)
    meta = generation.generate(prompt, refs, out, wb.p.gen["timeout_s"], Path(".").resolve().parent)
    return cond, k, meta["status"]


if __name__ == "__main__":
    n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 3)
    workers = next((int(a[10:]) for a in sys.argv if a.startswith("--workers=")), 6)
    conds = next((a[8:].split(",") for a in sys.argv if a.startswith("--conds=")), ["A_none", "B_full", "C_legs", "D_text", "E_legs_text", "F_full_text"])
    wb = get_workbench("echo")
    jobs = [(c, k) for k in range(1, n + 1) for c in conds]
    with cf.ThreadPoolExecutor(workers) as ex:
        for f in cf.as_completed([ex.submit(run_one, wb, c, k) for c, k in jobs]):
            print(*f.result(), flush=True)
    print("done")
