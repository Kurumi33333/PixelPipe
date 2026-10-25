"""Sample the pose-guide mocap of every humanoid motion from the Quaternius Universal Animation Library (CC0).

walk_ual.json was made the same way (Walk_Loop, 8 samples at t = i * duration / 8). Loops are sampled evenly over one cycle;
one-shot clips evenly from the first to the last key (or over the window given). Output: backend/pixelpipe/imaging/data/<motion>_ual.json.

    python extract.py            # all motions
"""
import json
from pathlib import Path

import numpy as np

import fk
import glb

OUT = Path(__file__).resolve().parents[2] / "backend" / "pixelpipe" / "imaging" / "data"
BONES = {"hipL": "DEF-thigh.L", "kneeL": "DEF-shin.L", "ankleL": "DEF-foot.L", "toeL": "DEF-toe.L",
         "shL": "DEF-upper_arm.L", "elbowL": "DEF-forearm.L", "handL": "DEF-hand.L",
         "hipR": "DEF-thigh.R", "kneeR": "DEF-shin.R", "ankleR": "DEF-foot.R", "toeR": "DEF-toe.R",
         "shR": "DEF-upper_arm.R", "elbowR": "DEF-forearm.R", "handR": "DEF-hand.R",
         "pelvis": "DEF-hips", "chest": "DEF-spine.003", "neck": "DEF-neck", "head": "DEF-head"}
# motion -> (library clip, frames, loop, optional (start, end) window in seconds)
MOTIONS = {
    "idle": ("Idle_Loop", 6, True, None),
    "run": ("Jog_Fwd_Loop", 8, True, None),
    "battle_idle": ("Sword_Idle", 6, True, None),
    "attack": ("Sword_Attack", 8, False, None),
    "hurt": ("Hit_Chest", 3, False, None),
    "dash": ("Sprint_Loop", 4, True, None),
}


def times(dur: float, n: int, loop: bool, window) -> list[float]:
    a, b = window or (0.0, dur)
    return [a + (b - a) * i / n for i in range(n)] if loop else list(np.linspace(a, b, n))


def main(only=None):
    js, b = glb.load(fk.P)
    for motion, (clip, n, loop, window) in MOTIONS.items():
        if only and motion not in only:
            continue
        ts = times(fk.duration(js, b, clip), n, loop, window)
        frames = []
        for t in ts:
            p = fk.sample(js, b, clip, t)
            frames.append({k: [round(float(x), 4) for x in p[bone]] for k, bone in BONES.items()})
        (OUT / f"{motion}_ual.json").write_text(json.dumps({"source": f"Quaternius Universal Animation Library Standard, {clip} (CC0)",
                                                            "times": [round(float(t), 4) for t in ts], "loop": loop, "frames": frames}), encoding="utf-8")
        print(motion, clip, [round(float(t), 3) for t in ts])


if __name__ == "__main__":
    import sys
    main(sys.argv[1:] or None)
