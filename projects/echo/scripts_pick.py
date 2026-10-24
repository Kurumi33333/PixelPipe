"""Approve the best pending walk / idle candidate per direction for the given characters, then export to Unity.
Best = no failed gate other than size first, then the drawn height closest to the anchor clip's (without an anchor: the plaza NPCs' ~80 px, the child ~68 px),
then frame steadiness.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_pick.py beastfolk_fox villager_baker ... [--dry] [--min-id=N]
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench  # noqa: E402

TARGET = {"villager_child": 68}
RANK = {"pass": 0, "warn": 1, "fail": 2}


def height(conv_dir: str) -> int:
    hs = []
    for f in sorted((Path(conv_dir) / "frames").glob("*.png")):
        rows = np.where((np.asarray(Image.open(f).convert("RGBA"))[..., 3] > 127).any(1))[0]
        if len(rows):
            hs.append(rows[-1] - rows[0] + 1)
    return int(np.median(hs)) if hs else 0


if __name__ == "__main__":
    dry = "--dry" in sys.argv
    min_id = next((int(a[9:]) for a in sys.argv if a.startswith("--min-id=")), 0)   # only candidates drawn from this id on
    wb = get_workbench("echo")
    for cid in [a for a in sys.argv[1:] if not a.startswith("--")]:
        specs = wb.db.all("SELECT id, clip, direction FROM specs WHERE character_id = ? AND clip IN ('walk', 'idle') ORDER BY id", cid)
        anchor = wb.character(cid)["anchor_candidate_id"]
        pool = {s["id"]: [c for c in wb.list_candidates(s["id"]) if c["status"] in ("pending", "approved") and c["report"] and "overall" in c["report"]
                          and (c["id"] >= min_id or c["id"] == anchor)] for s in specs}
        hs = {c["id"]: height(c["conv_dir"]) for cs in pool.values() for c in cs}
        # one drawn height for the whole character (clips are scaled to one world height, so this keeps one pixel density):
        # the height every direction can get closest to, pulled towards the plaza NPCs' size
        base = TARGET.get(cid, 80)
        # with an anchor the anchor's height is the character's height (G7 checks the same ratio)
        target = hs.get(anchor) or min(range(base - 12, base + 25), key=lambda t: sum(min((abs(hs[c["id"]] - t) for c in cs), default=0) for cs in pool.values()) + abs(t - base) * 0.5)
        print("TARGET", cid, target)
        for s in specs:
            cands = pool[s["id"]]
            if not cands:
                print("NONE", cid, s["clip"], s["direction"]); continue
            scored = []
            for c in cands:
                h = hs[c["id"]]
                step = (c["report"].get("order") or {}).get("mean_step", 99)
                # size is normalised in Unity (EchoKeepHeight), so the other gates' hard fails rank first, then likeness to the anchor
                other = max((RANK.get(g["verdict"], 0) for k, g in c["report"]["gates"].items() if k not in ("G6_size", "G7_identity")), default=0)
                same = RANK.get(c["report"]["gates"].get("G7_identity", {}).get("verdict"), 0)   # closest to the anchor first
                g8 = RANK.get(c["report"]["gates"].get("G8_gait", {}).get("verdict"), 0)   # a broken gait (approve() refuses it) ranks last
                scored.append((g8 == 2, other == 2, same, abs(h - target) // 8, other, step, c["id"], h, c["report"]["overall"], c["status"]))
            scored.sort()
            best = scored[0]
            print("PICK", cid, s["clip"], s["direction"], "cand", best[6], "h", best[7], best[8], "| all:", [(x[6], x[7], x[8]) for x in scored], flush=True)
            if not dry and best[9] != "approved":
                try:
                    wb.approve(best[6], approved_by="claude")
                except ValueError as e:
                    print("REDRAW NEEDED", cid, s["clip"], s["direction"], e)
    if not dry:
        r = wb.export_unity(Path("../game/EchoDemo/Assets/Echo/Characters"))
        print("exported", len(r["written"]), "skipped", len(r["skipped"]))
