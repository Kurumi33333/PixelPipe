import sys, json, re, concurrent.futures as cf
sys.path.insert(0, "../spikes/ablation")
from vlm import ask, SIDE, HERE
jobs = [(HERE / "runs_single2" / f"G_{i}_{r}" / "raw_1.png", SIDE, f"d2_{i}_{r}") for i in range(1, 9) for r in (1, 2, 3) if (HERE / "runs_single2" / f"G_{i}_{r}" / "raw_1.png").exists()]
with cf.ThreadPoolExecutor(12) as ex:
    res = dict(ex.map(lambda j: (j[2], ask(*j)), jobs))
truth = json.load(open(HERE / "truth_e.json"))
out = {}
for tag, txt in res.items():
    m = re.search(r"\{.*\}", txt, re.S)
    try: out[tag] = json.loads(m.group(0))
    except Exception: out[tag] = None
json.dump(out, open(HERE / "vlm2.json", "w"))
for i in range(1, 9):
    t = truth[i - 1]; row = []
    for r in (1, 2, 3):
        o = out.get(f"d2_{i}_{r}")
        if not o: row.append("--"); continue
        lg = "." if t["feet_gap"] < 0.07 else ("L" if o["leg_further_right"] == t["leg_forward"] else "x")
        ar = "A" if o["arm_further_right"] == t["arm_forward"] else "x"
        row.append(lg + ar)
    print(i, t["leg_forward"], t["arm_forward"], row)
