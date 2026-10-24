"""Add / refresh the G8 gait gate on every existing walk / idle candidate (their reports predate G8), then list the verdict per
approved clip and how many alternatives each cell has.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_regate8.py [--write]
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, ".")
from pixelpipe.imaging.gait import g8_gait  # noqa: E402
from pixelpipe.imaging.gates import gate_profile, LOCOMOTION, ONESHOT  # noqa: E402
from pixelpipe.workbench import get_workbench  # noqa: E402

if __name__ == "__main__":
    write = "--write" in sys.argv
    wb = get_workbench("echo")
    for s in wb.db.all("SELECT id, character_id, clip, direction FROM specs WHERE clip IN ('walk', 'run', 'idle') ORDER BY character_id, clip, direction"):
        cdef = wb.spec(s["id"])["clip_def"]; prof = gate_profile(cdef)
        res = []
        for c in wb.list_candidates(s["id"]):
            rep = c["report"]
            if c["status"] not in ("pending", "approved") or not rep or "gates" not in rep:
                continue
            fs = sorted((Path(c["conv_dir"]) / "frames").glob("*.png"))
            order = c.get("play_order") or list(range(1, len(fs) + 1))
            if len(fs) < max(order):
                continue
            frames = [np.asarray(Image.open(f).convert("RGBA")) for f in fs]
            v, d = g8_gait(frames, order, s["direction"] in ("n", "s"), wb.p.gates, prof == LOCOMOTION)
            res.append((c["id"], c["status"], v, d["fails"], d["warns"]))
            if write:
                rep["gates"]["G8_gait"] = {"verdict": v, **d}
                vs = [g["verdict"] for g in rep["gates"].values()]
                rep["overall"] = "fail" if "fail" in vs else ("warn" if "warn" in vs else "pass")
                wb.db.update("candidates", c["id"], report=rep)
        ap = [r for r in res if r[1] == "approved"]
        ok = sum(1 for r in res if r[2] != "fail")
        print(f"{s['character_id']:18}{s['clip']:5}{s['direction']} approved={ap[0][2:] if ap else None} cands={len(res)} non-fail={ok}")
