"""Ask Codex (gpt-6-luna xhigh) to read a leg/arm pose off an image, to see whether it understands the guide and whether the drawn frames comply."""
import subprocess, shutil, sys, json, re, concurrent.futures as cf
from pathlib import Path
HERE = Path(__file__).resolve().parent
codex = shutil.which("codex") or shutil.which("codex.cmd")

def ask(img, prompt, tag):
    out = HERE / "vlm" / f"{tag}.txt"; out.parent.mkdir(exist_ok=True)
    cmd = [codex, "exec", "-m", "gpt-6-luna", "-c", 'model_reasoning_effort="xhigh"', "-s", "read-only", "--skip-git-repo-check",
           "-C", str(HERE), "-i", str(img), "-o", str(out), "-"]
    subprocess.run(cmd, input=prompt, text=True, encoding="utf-8", capture_output=True, timeout=900)
    return out.read_text(encoding="utf-8") if out.exists() else ""

SIDE = ("The image shows ONE walking figure seen from the side, facing to the RIGHT of the image. Its two legs: one is nearer to the camera (drawn on top / in front "
        "of the other), one is farther. Answer with ONLY a JSON object: "
        '{{"leg_further_right":"near|far|equal","feet_gap":"wide|small|together","arm_further_right":"near|far|equal|unclear","near_leg_foot_lifted":true|false}}. '
        "leg_further_right = which leg's foot is further to the right of the image.")
if __name__ == "__main__":
    jobs = []
    for i in range(1, 9):
        jobs.append((HERE / "runs_single" / f"G_{i}_1" / "raw_1.png", SIDE, f"drawn_{i}"))
        jobs.append((HERE / f"single_guide_{i}.png", SIDE.replace("walking figure", "pair of grey legs (dark and light grey; there is no body)"), f"guide_{i}"))
    with cf.ThreadPoolExecutor(8) as ex:
        res = list(ex.map(lambda j: (j[2], ask(*j)), jobs))
    truth = json.load(open(HERE / "truth_e.json"))
    for tag, txt in sorted(res, key=lambda t: (t[0].split("_")[0], int(t[0].split("_")[1]))):
        print(tag, re.sub(r"\s+", " ", txt)[:200])
    print("TRUTH", [(t["frame"], t["leg_forward"], t["arm_forward"]) for t in truth])
