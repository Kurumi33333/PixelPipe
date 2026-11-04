"""Pose guide sheets: a grey 3D mannequin walking, drawn by a tiny orthographic renderer (no Blender needed).

The earlier hand-drawn stick-figure guide (spikes/03-guided-gen/guides.py) was wrong: detached arms, a foot "lifted" in 2D instead of
a leg swinging through, front view only. This builds the pose from a real kinematic chain (hip, knee, shoulder, elbow), turns it to
the four game directions and projects it with the game's camera pitch, so every direction has consistent, correct poses.

Units: the mannequin is 1.0 tall (feet at 0), a chibi build (head ~ a quarter of the height). Amplitudes follow handbook §6.6: small.
"""
from __future__ import annotations

import math

import numpy as np
from PIL import Image, ImageDraw

MAGENTA = (255, 0, 255)
PITCH = math.radians(28)               # the game camera looks down this much (three-quarter top-down)
YAW = {"s": 0.0, "e": 90.0, "n": 180.0, "w": -90.0}   # which way the mannequin faces; s = towards the camera
FRAMES = ["contact_L", "down_L", "pass_R", "up_R", "contact_R", "down_R", "pass_L", "up_L"]

# degrees; small on purpose (a pixel-art step is a few pixels)
THIGH, KNEE, ARM, ELBOW = 17.0, 34.0, 16.0, 14.0


def _rot_y(p, yaw):
    c, s = math.cos(yaw), math.sin(yaw)
    return (p[0] * c + p[2] * s, p[1], -p[0] * s + p[2] * c)


REST_YAW = 18.0              # degrees the capture's idle stance faces off its forward axis (shoulders)
AMP_Z, AMP_Y = 0.65, 0.8      # a chibi pixel-art step is smaller than a real one: scale stride / lift / bob down from the mocap


GUIDE_SUFFIXES = ("_legs", "_limbs", "_body", "_render")   # how much of the mannequin a guide shows; the rest of the name is the motion


def motion_of(name: str) -> str:
    """'walk_legs' -> 'walk', 'battle_idle' -> 'battle_idle'."""
    for suf in GUIDE_SUFFIXES:
        if name.endswith(suf):
            return name[: -len(suf)]
    return name


def motion_frames(motion: str) -> int | None:
    """How many samples the motion's capture holds (None: no capture for it)."""
    import json
    from pathlib import Path
    f = Path(__file__).parent / "data" / f"{motion}_ual.json"
    return len(json.loads(f.read_text(encoding="utf-8"))["frames"]) if f.exists() else None


def _mocap(frame: int, n: int, motion: str = "walk") -> dict | None:
    """Joints of a real motion (Quaternius Universal Animation Library, CC0; sampled by backend/scripts/motionpack/extract.py), normalised
    to height 1. Walk: 8 samples per loop, stride and bob scaled down for a chibi step. Other motions: their own frame count,
    centred on the mean hip position so the guide stays in its cell."""
    import json
    from pathlib import Path
    f = Path(__file__).parent / "data" / f"{motion}_ual.json"
    if not f.exists():
        return None
    fr = json.loads(f.read_text(encoding="utf-8"))["frames"]
    if len(fr) != n:
        return None
    allp = np.array([list(v) for fm in fr for v in fm.values()])
    H = float(allp[:, 1].max() - 0.0) + 0.12                                # head top
    j = {k: np.array(v, float) for k, v in fr[frame % n].items()}
    if motion == "walk":
        hipz = np.mean([fm["pelvis"][2] for fm in fr])
        for k in j:
            j[k][2] = hipz + (j[k][2] - hipz) * AMP_Z
        ymean = np.mean([fm["pelvis"][1] for fm in fr])
        for k in j:
            j[k][1] = j[k][1] if k in ("ankleL", "ankleR", "toeL", "toeR") else ymean + (j[k][1] - ymean) * AMP_Y
    else:
        cx, cz = np.mean([fm["pelvis"][0] for fm in fr]), np.mean([fm["pelvis"][2] for fm in fr])
        for k in j:   # the library's rest stance is turned REST_YAW to one side: turn it back to face the direction drawn
            j[k] = np.array(_rot_y(j[k] - np.array([cx, 0, cz]), math.radians(REST_YAW)))
    for k in j:
        j[k] = j[k] / H
    low = min(j["toeL"][1], j["toeR"][1], j["ankleL"][1] - 0.02, j["ankleR"][1] - 0.02, j["head"][1] - 0.13)   # head: a roll turns it lowest
    for k in j:
        j[k] = j[k] - np.array([0, low, 0])
    fwd = np.array([0.0, 0.0, 1.0])
    if motion != "walk":   # the nose marks where the upper body faces: attacks and hits turn it
        across = j["shL"] - j["shR"]
        f = np.cross(across, [0.0, 1.0, 0.0])
        fwd = f / (np.linalg.norm(f) or 1.0)
    j["nose"] = j["head"] + np.array([0, -0.01, 0]) + 0.12 * fwd
    j["head"] = j["head"] + np.array([0, 0.04, 0])
    return j


def skeleton(frame: int, n: int = 8, motion: str = "walk") -> dict:
    """Joint positions (x right, y up, z forward) for frame `frame` of `n` of the motion; walk frame 0 = left foot forward contact.
    Only walk has a hand-built fallback when there is no capture."""
    m = _mocap(frame, n, motion)
    if m is not None:
        return m
    if motion != "walk":
        raise ValueError(f"no pose capture for {motion!r} with {n} frames")
    phi = math.radians(90 + 360 * frame / n)             # phi=90: left leg furthest forward; phi=0/180: passing
    aL, aR = THIGH * math.sin(phi), -THIGH * math.sin(phi)   # thigh angle, + = forward
    # a leg swings forward (cos>0 for the left leg) with the knee bent, and is straight while it carries the weight
    kL, kR = KNEE * max(0.0, math.cos(phi)) ** 1.2, KNEE * max(0.0, -math.cos(phi)) ** 1.2
    bL, bR = -ARM * math.sin(phi), ARM * math.sin(phi)       # arms swing against the legs
    r = math.radians
    hipy, hipx, thigh_l, shin_l, foot_l = 0.40, 0.065, 0.20, 0.20, 0.07
    j = {}
    for side, sx, a, k in (("L", 1, aL, kL), ("R", -1, aR, kR)):
        hip = np.array([sx * hipx, hipy, 0.0])
        knee = hip + thigh_l * np.array([0, -math.cos(r(a)), math.sin(r(a))])
        ank = knee + shin_l * np.array([0, -math.cos(r(a - k)), math.sin(r(a - k))])
        toe = ank + foot_l * np.array([0, -0.15, 1.0])
        j[f"hip{side}"], j[f"knee{side}"], j[f"ankle{side}"], j[f"toe{side}"] = hip, knee, ank, toe
    lowest = min(j["toeL"][1], j["toeR"][1], j["ankleL"][1] - 0.02, j["ankleR"][1] - 0.02)
    for key in j:
        j[key] = j[key] - np.array([0, lowest, 0])           # whatever foot is lower stands on the ground: the body bobs by itself
    base = j["hipL"][1]
    sh_y = base + 0.30
    for side, sx, b in (("L", 1, bL), ("R", -1, bR)):
        sh = np.array([sx * 0.15, sh_y, 0.0])
        up_l, fo_l = 0.15, 0.14
        elb = sh + up_l * np.array([0, -math.cos(r(b)), math.sin(r(b))])
        hand = elb + fo_l * np.array([0, -math.cos(r(b + ELBOW + abs(b) * 0.5)), math.sin(r(b + ELBOW + abs(b) * 0.5))])
        j[f"sh{side}"], j[f"elbow{side}"], j[f"hand{side}"] = sh, elb, hand
    j["pelvis"] = np.array([0, base, 0.0])
    j["chest"] = np.array([0, sh_y - 0.02, 0.0])
    j["neck"] = np.array([0, sh_y + 0.04, 0.0])
    j["head"] = np.array([0, sh_y + 0.04 + 0.115, 0.0])
    j["nose"] = j["head"] + np.array([0, -0.01, 0.12])
    return j


# (a, b, radius, shade): the shade separates left/right limbs a little so a crossing leg stays readable
LIMBS = [("hipL", "kneeL", 0.045, 150), ("kneeL", "ankleL", 0.04, 150), ("ankleL", "toeL", 0.035, 150),
         ("hipR", "kneeR", 0.045, 110), ("kneeR", "ankleR", 0.04, 110), ("ankleR", "toeR", 0.035, 110),
         ("shL", "elbowL", 0.035, 160), ("elbowL", "handL", 0.032, 160), ("shR", "elbowR", 0.035, 100), ("elbowR", "handR", 0.032, 100),
         ("pelvis", "chest", 0.085, 135)]


# _limbs / _body guides colour the sides (§95): the character's LEFT arm and leg blue, the RIGHT ones orange, so a model can tell
# the legs apart where they cross and see which arm goes with which leg. Neither colour is near the magenta chroma key.
SIDE_RGB = {"L": (40, 110, 235), "R": (245, 140, 20)}
GROUND_LINE, GROUND_SHADOW = (225, 225, 225), (95, 40, 95)   # §105: the floor under the feet (a plum shadow, far from the magenta key)


def project(p, yaw_deg: float):
    x, y, z = _rot_y(p, math.radians(yaw_deg))
    return x, y * math.cos(PITCH) - z * math.sin(PITCH), z * math.cos(PITCH) + y * math.sin(PITCH)   # screen x, screen up, depth (+ = nearer)


ARM_AMP = 0.7   # upper-arm swing (rad) in _limbs / _body walk guides; 0.55 was drawn as arms hanging still (§95)


def swing_arms(j: dict, frame: int, n: int, amp: float) -> dict:
    """Replace the arms by a swing of +-amp rad (upper arm) in opposition to the legs: an arm goes forward while the opposite leg does."""
    rng = max(abs(skeleton(i, n)["ankleL"][2] - skeleton(i, n)["ankleR"][2]) for i in range(n)) or 1.0
    d = (j["ankleL"][2] - j["ankleR"][2]) / rng          # +1: left foot forward
    out = dict(j)
    for side, sign in (("L", -1.0), ("R", 1.0)):         # the left arm goes forward when the RIGHT foot does
        sh = j["sh" + side]; l1 = math.dist(sh, j["elbow" + side]); l2 = math.dist(j["elbow" + side], j["hand" + side])
        th = amp * sign * d
        el = (sh[0], sh[1] - l1 * math.cos(th), sh[2] + l1 * math.sin(th))
        th2 = th + 0.12 + 0.55 * max(th, 0.0)           # the forearm bends forward, more on the forward swing
        out["elbow" + side] = el
        out["hand" + side] = (sh[0], el[1] - l2 * math.cos(th2), el[2] + l2 * math.sin(th2))
    return out


def draw_cell(frame: int, direction: str, size=(384, 512), height_frac: float = 0.56, n: int = 8, legs_only: bool = False,
              limbs: bool = False, arm_amp: float = ARM_AMP, body: bool = False, motion: str = "walk") -> Image.Image:
    w, h = size
    img = Image.new("RGB", size, MAGENTA)
    d = ImageDraw.Draw(img)
    j = skeleton(frame, n, motion)
    if limbs and motion == "walk":   # arms swing in opposition to the legs, wide enough to read at sprite size (the capture's own arm swing is tiny)
        j = swing_arms(j, frame, n, arm_amp)
    scale = h * height_frac
    ox, oy = w / 2, h * 0.90                                   # feet baseline
    yaw = YAW[direction]
    pr = {k: project(v, yaw) for k, v in j.items()}

    def pt(k):
        x, up, _ = pr[k]
        return ox + x * scale, oy - up * scale

    if limbs:   # the ground (§105): a flat shadow under the body and a thin line through the feet, so a lifted heel or a planted foot reads
        gx = pt("pelvis")[0]
        d.line([w * 0.1, oy, w * 0.9, oy], fill=GROUND_LINE, width=3)
        d.ellipse([gx - 0.30 * scale, oy - 0.055 * scale, gx + 0.30 * scale, oy + 0.055 * scale], fill=GROUND_SHADOW)
    prims = []
    for a, b, rad, shade in (LIMBS[:10] if limbs else LIMBS[:6] if legs_only else LIMBS):
        prims.append(((pr[a][2] + pr[b][2]) / 2, "limb", a, b, rad, shade))
    if limbs:
        prims.append(((pr["pelvis"][2] + pr["chest"][2]) / 2, "limb", "pelvis", "chest", 0.085 if body else 0.02, 130))
    if body or not (legs_only or limbs):
        prims.append((pr["head"][2], "head", "head", None, 0.125, 175))
    for _depth, kind, a, b, rad, shade in sorted(prims, key=lambda t: t[0]):
        col = (shade, shade, shade)
        if limbs and kind == "limb" and a[-1] in SIDE_RGB and a != "pelvis":
            col = SIDE_RGB[a[-1]]
        edge = (60, 60, 60)
        if kind == "limb":
            (x0, y0), (x1, y1) = pt(a), pt(b)
            rr = rad * scale
            d.line([x0, y0, x1, y1], fill=edge, width=int(rr * 2 + 4))
            d.ellipse([x0 - rr - 2, y0 - rr - 2, x0 + rr + 2, y0 + rr + 2], fill=edge)
            d.ellipse([x1 - rr - 2, y1 - rr - 2, x1 + rr + 2, y1 + rr + 2], fill=edge)
            d.line([x0, y0, x1, y1], fill=col, width=int(rr * 2))
            d.ellipse([x0 - rr, y0 - rr, x0 + rr, y0 + rr], fill=col)
            d.ellipse([x1 - rr, y1 - rr, x1 + rr, y1 + rr], fill=col)
            if limbs and a != "pelvis":   # a dark ring on each joint (hip / shoulder, knee / elbow, ankle / wrist) cuts the limb into its segments
                for jx, jy in ((x0, y0), (x1, y1)):
                    d.ellipse([jx - rr * 0.8, jy - rr * 0.8, jx + rr * 0.8, jy + rr * 0.8], outline=edge, width=3)
        else:
            cx, cy = pt("head"); rr = rad * scale
            d.ellipse([cx - rr - 2, cy - rr - 2, cx + rr + 2, cy + rr + 2], fill=edge)
            d.ellipse([cx - rr, cy - rr, cx + rr, cy + rr], fill=col)
            nx, ny = pt("nose"); nd = pr["nose"][2] - pr["head"][2]
            if nd > -0.02:                                     # the nose bump marks which way the head faces (hidden when facing away)
                d.ellipse([nx - 7, ny - 7, nx + 7, ny + 7], fill=(215, 215, 215), outline=edge)
    return img


def sheet(direction: str, canvas=(1536, 1024), cols=4, rows=2, n: int = 8, legs_only: bool = False, limbs: bool = False, body: bool = False,
          motion: str = "walk") -> Image.Image:
    cw, ch = canvas[0] // cols, canvas[1] // rows
    out = Image.new("RGB", canvas, MAGENTA)
    for i in range(n):
        out.paste(draw_cell(i, direction, (cw, ch), n=n, legs_only=legs_only, limbs=limbs, body=body, motion=motion), ((i % cols) * cw, (i // cols) * ch))
    return out


# Proportion of the 3D guide figure (render3d.PROPORTIONS). The raw mannequin has ~50% legs and a small head, and generated characters copy it (stilts).
RENDER_PROPORTION = "hero4"


def guide_path(root, name: str, direction: str, canvas=(1536, 1024), cols=4, rows=2, frames: int = 8, fill: float = 0.86):
    """The guide sheet for a clip + direction, written under <project>/guides/ the first time it is asked for."""
    from pathlib import Path

    tag = f"_{RENDER_PROPORTION}" if name.endswith("_render") and RENDER_PROPORTION else ""   # a retargeted figure never reuses an old cached guide
    f = Path(root) / "guides" / f"{name}_{direction}_{cols}x{rows}{tag}{"" if fill == 0.86 else f"_f{fill:.2f}"}.png"
    if not f.exists():
        f.parent.mkdir(parents=True, exist_ok=True)
        if name.endswith("_render"):   # a shaded 3D figure of the real motion (§217), not the mannequin drawing
            from . import render3d

            render3d.sheet(motion_of(name), direction, canvas, cols, rows, frames, MAGENTA, proportion=RENDER_PROPORTION, fill=fill).save(f)
            return f
        sheet(direction, canvas, cols, rows, frames, legs_only=name.endswith("_legs"), limbs=name.endswith(("_limbs", "_body")), body=name.endswith("_body"),
              motion=motion_of(name)).save(f)
    return f


def pose_text(n: int = 8, legs_only: bool = False, swing: bool = False, arm_amp: float = ARM_AMP) -> list[str]:
    """One sentence per frame saying what the legs, arms and body do (from the same joints as the guide, so words and picture agree).
    Sides are the character's own left / right. `swing`: the guide draws the widened arm swing and the side colours (_limbs / _body),
    so the words use both: 'the left (BLUE) foot'."""
    sk = [swing_arms(skeleton(i, n), i, n, arm_amp) if swing else skeleton(i, n) for i in range(n)]
    side = {"left": "left (BLUE)", "right": "right (ORANGE)"} if swing else {"left": "left", "right": "right"}
    pel_y = [s["pelvis"][1] for s in sk]
    lo, hi = min(pel_y), max(pel_y)
    out = []
    for s in sk:
        zl, zr = s["ankleL"][2] - s["pelvis"][2], s["ankleR"][2] - s["pelvis"][2]
        d = zl - zr
        if abs(d) < 0.05:
            legs = "both feet close together under the body (passing step)"
        else:
            fwd, back = ("left", "right") if d > 0 else ("right", "left")
            legs = f"the {side[fwd]} foot is {'far ' if abs(d) > 0.14 else ''}forward and the {side[back]} foot is {'far ' if abs(d) > 0.14 else ''}behind"
        ly, ry = s["ankleL"][1], s["ankleR"][1]
        lift = ""
        if abs(ly - ry) > 0.07:
            lift = f", the {side['left' if ly > ry else 'right']} heel is lifted off the ground"
        hl, hr = s["handL"][2], s["handR"][2]
        arms = ("both arms pass the hips, close to the body" if abs(hl - hr) < 0.05
                else f"the {side['left' if hl > hr else 'right']} arm swings forward and the {side['right' if hl > hr else 'left']} arm back")
        py = s["pelvis"][1]
        body = "body at its highest" if py >= hi - 0.01 * (hi - lo + 1e-9) - 1e-9 and hi - lo > 1e-6 and py > lo + 0.8 * (hi - lo) else ("body at its lowest" if py < lo + 0.2 * (hi - lo) else "body mid height")
        out.append(f"{legs}{lift}" if legs_only else f"{legs}{lift}; {arms}; {body}")
    return out


def side_truth(direction: str = "e", n: int = 8) -> list[dict]:
    """Per frame, for a side view: which leg / arm (the one NEAR the camera or the FAR one) is ahead in the facing direction.
    'Left' and 'right' mean nothing to a model looking at a profile; near / far does."""
    face = 1 if direction == "e" else -1
    out = []
    for i in range(n):
        s = skeleton(i, n)
        pr = {k: project(v, YAW[direction]) for k, v in s.items()}
        near = "L" if pr["ankleL"][2] > pr["ankleR"][2] else "R"
        far = "R" if near == "L" else "L"
        gap = abs(pr["ankleL"][0] - pr["ankleR"][0])
        lead = "near" if face * (pr["ankle" + near][0] - pr["ankle" + far][0]) > 0 else "far"
        arm = "near" if face * (pr["hand" + near][0] - pr["hand" + far][0]) > 0 else "far"
        out.append({"gap": float(gap), "leg_forward": lead if gap > 0.07 else None, "arm_forward": arm if abs(pr["handL"][0] - pr["handR"][0]) > 0.03 else None})
    return out


def pose_text_side(direction: str = "e", n: int = 8) -> list[str]:
    out = []
    for t in side_truth(direction, n):
        if t["leg_forward"]:
            lead = t["leg_forward"]
            legs = ("the leg NEAREST to the viewer steps FORWARD (its foot is ahead, in the facing direction) and the FARTHER leg is BEHIND" if lead == "near"
                    else "the leg FARTHEST from the viewer steps FORWARD (its foot is ahead, in the facing direction) and the NEARER leg is BEHIND")
            legs += ", the feet far apart"
        else:
            legs = "both feet close together under the body (passing step)"
        if t["arm_forward"]:
            a = t["arm_forward"]
            arms = f"the arm NEAREST to the viewer swings {'FORWARD' if a == 'near' else 'BACK'} and the farther arm swings {'BACK' if a == 'near' else 'FORWARD'}"
        else:
            arms = "both arms hang near the sides"
        out.append(f"{legs}; {arms}")
    return out


def expected_signals(direction: str, n: int = 8) -> dict:
    """What a correct drawing must show per frame (used to check a drawn frame against the guide): head height and the screen-space
    spread / left-right height difference of the two feet, relative to the mannequin's own height."""
    yaw = YAW[direction]
    sig = {"head_up": [], "foot_dx": [], "foot_dy": [], "stride": []}
    for i in range(n):
        j = skeleton(i, n)
        pr = {k: project(v, yaw) for k, v in j.items()}
        sig["head_up"].append(round(pr["head"][1], 4))
        sig["foot_dx"].append(round(pr["ankleL"][0] - pr["ankleR"][0], 4))
        sig["foot_dy"].append(round(pr["ankleL"][1] - pr["ankleR"][1], 4))
        sig["stride"].append(round(abs(pr["ankleL"][0] - pr["ankleR"][0]) + abs(pr["ankleL"][1] - pr["ankleR"][1]), 4))
    return sig
