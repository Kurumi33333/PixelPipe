"""Render guide: the frames of a real motion drawn as a grey shaded 3D figure (handbook §217).

The model is not asked to read a stick figure; it repaints a picture that already holds the right pose. The figure is the Quaternius
Universal Animation Library mannequin (CC0), skinned in numpy and filled triangle by triangle (painter's order), one cell per frame.
The library is not versioned (backend/scripts/motionpack/README.md); it is read from `x/` there, or unzipped from `ual.zip` beside it.
"""
from __future__ import annotations

import json
import struct
import zipfile
from functools import lru_cache
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

PACK = Path(__file__).resolve().parents[2] / "scripts" / "motionpack"
GLB = PACK / "x" / "Animation Library[Standard]" / "Godot" / "AnimationLibrary_Godot_Standard.glb"
# motion -> (library clip, or [(clip, samples)] played one after another with the first key of each later clip dropped; frames; loop).
# The same table as backend/scripts/motionpack/extract.py, so the picture and the capture the checks use sample the same moments.
MOTIONS = {
    "walk": ("Walk_Loop", 8, True), "run": ("Jog_Fwd_Loop", 8, True), "idle": ("Idle_Loop", 6, True),
    "battle_idle": ("Sword_Idle", 6, True), "attack": ("Sword_Attack", 8, False), "hurt": ("Hit_Chest", 3, False),
    "dash": ("Roll", 6, False), "charge": ("Spell_Simple_Idle_Loop", 6, True), "interact": ("Interact", 6, False),
    "cast": ([("Spell_Simple_Enter", 4), ("Spell_Simple_Exit", 3)], 6, False),
    "attack_bare": ([("Punch_Jab", 4), ("Punch_Cross", 5)], 8, False),
}
PROPORTIONS = {
    "hero4": {"leg_scale": 0.755, "torso_scale": 0.70, "head_scale": 1.875},
    "chibi35": {"leg_scale": 0.589, "torso_scale": 0.70, "head_scale": 1.945},
    "chibi3": {"leg_scale": 0.50, "torso_scale": 0.72, "head_scale": 2.3},   # head 0.34H, legs 0.27H: the hand-pixeled lineup
}
SS = 2                      # supersampling of each cell
LIGHT = np.array([0.5, 0.6, 0.6]) / np.linalg.norm([0.5, 0.6, 0.6])


def supported(motion: str) -> bool:
    return motion in MOTIONS


def _glb_path() -> Path:
    if not GLB.is_file():
        zp = PACK / "ual.zip"
        if not zp.is_file():
            raise FileNotFoundError(f"the animation library is missing: put {GLB.relative_to(PACK.parents[1])} (or ual.zip) there, see backend/scripts/motionpack/README.md")
        with zipfile.ZipFile(zp) as z:
            z.extractall(PACK / "x")
    return GLB


def _load(path: Path):
    b = path.read_bytes()
    o, js, bin_ = 12, None, None
    while o < len(b):
        n, t = struct.unpack("<II", b[o:o + 8])
        d = b[o + 8:o + 8 + n]
        o += 8 + n
        if t == 0x4E4F534A:
            js = json.loads(d)
        elif t == 0x004E4942:
            bin_ = d
    return js, bin_


def _acc(js, bin_, i):
    a = js["accessors"][i]
    bv = js["bufferViews"][a["bufferView"]]
    n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
    dt = {5126: np.float32, 5123: np.uint16, 5125: np.uint32, 5121: np.uint8}[a["componentType"]]
    return np.frombuffer(bin_, dt, a["count"] * n, bv.get("byteOffset", 0) + a.get("byteOffset", 0)).reshape(a["count"], n)


def _qmat(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def _slerp(a, b, t):
    d = np.dot(a, b)
    if d < 0:
        b, d = -b, -d
    if d > 0.9995:
        r = a + (b - a) * t
        return r / np.linalg.norm(r)
    th = np.arccos(d)
    return (np.sin((1 - t) * th) * a + np.sin(t * th) * b) / np.sin(th)


class _Rig:
    def __init__(self):
        self.js, self.b = _load(_glb_path())
        js, b = self.js, self.b
        prim = js["meshes"][0]["primitives"][0]
        skin = js["skins"][0]
        self.pos = _acc(js, b, prim["attributes"]["POSITION"]).astype(float)
        self.joints_of = _acc(js, b, prim["attributes"]["JOINTS_0"]).astype(int)
        self.weights = _acc(js, b, prim["attributes"]["WEIGHTS_0"]).astype(float)
        self.tris = _acc(js, b, prim["indices"]).reshape(-1, 3).astype(int)
        self.ibm = _acc(js, b, skin["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)
        self.joints = skin["joints"]
        self.node_indices = {n.get("name"): i for i, n in enumerate(js["nodes"])}
        self.joint_slots = {j: k for k, j in enumerate(self.joints)}
        self.parent = {c: i for i, n in enumerate(js["nodes"]) for c in n.get("children", [])}

    def duration(self, clip: str) -> float:
        anim = next(a for a in self.js["animations"] if a["name"] == clip)
        return max(_acc(self.js, self.b, s["input"])[-1, 0] for s in anim["samplers"])

    def pose(self, clip: str, t: float, *, proportion: str | None = None) -> np.ndarray:
        """Vertices of the figure at time t of a clip (y up, the figure faces +z)."""
        js, b = self.js, self.b
        anim = next(a for a in js["animations"] if a["name"] == clip)
        loc = {i: {"t": np.array(n.get("translation", [0, 0, 0]), float), "r": np.array(n.get("rotation", [0, 0, 0, 1]), float),
                   "s": np.array(n.get("scale", [1, 1, 1]), float)} for i, n in enumerate(js["nodes"])}
        for ch in anim["channels"]:
            s = anim["samplers"][ch["sampler"]]
            ts, vs = _acc(js, b, s["input"])[:, 0], _acc(js, b, s["output"])
            tt = min(t, ts[-1])
            k = max(0, min(len(ts) - 2, np.searchsorted(ts, tt, "right") - 1))
            f = (tt - ts[k]) / (ts[k + 1] - ts[k]) if ts[k + 1] > ts[k] else 0
            path, node = ch["target"]["path"], ch["target"]["node"]
            if path == "rotation":
                loc[node]["r"] = _slerp(vs[k], vs[k + 1], f)
            elif path == "translation":
                loc[node]["t"] = vs[k] * (1 - f) + vs[k + 1] * f
        if proportion is not None:
            try:
                scales = PROPORTIONS[proportion]
            except KeyError:
                raise ValueError(f"unknown proportion {proportion!r}; choose one of {', '.join(PROPORTIONS)}") from None
            leg = scales["leg_scale"]
            # The root translations follow the thigh scale so the soles stay near the original floor.
            for name in ("root", "DEF-hips"):
                loc[self.node_indices[name]]["t"] *= leg
            # Scaling the thigh roots and first spine bone carries the full connected subtrees.
            for side in ("L", "R"):
                thigh = self.node_indices[f"DEF-thigh.{side}"]
                loc[thigh]["s"] *= leg
            spine = self.node_indices["DEF-spine.001"]
            loc[spine]["s"] *= scales["torso_scale"]
            head = self.node_indices["DEF-head"]
            loc[head]["s"] *= scales["head_scale"]
        world: dict[int, np.ndarray] = {}

        def w(i):
            if i not in world:
                m = np.eye(4)
                m[:3, :3] = _qmat(loc[i]["r"]) * loc[i]["s"]
                m[:3, 3] = loc[i]["t"]
                world[i] = (w(self.parent[i]) if i in self.parent else np.eye(4)) @ m
            return world[i]

        mats = np.stack([w(j) @ self.ibm[k] for k, j in enumerate(self.joints)])
        ph = np.concatenate([self.pos, np.ones((len(self.pos), 1))], 1)
        out = np.zeros((len(self.pos), 3))
        for c in range(4):
            out += self.weights[:, c:c + 1] * np.einsum("nij,nj->ni", mats[self.joints_of[:, c]], ph)[:, :3]
        return out


def rest_stats(proportion: str | None = None) -> dict[str, float]:
    """Measure height, head-height ratio and ground-to-crotch ratio in Idle_Loop at t=0."""
    rig = _rig()
    verts = rig.pose("Idle_Loop", 0.0, proportion=proportion)
    y = verts[:, 1]
    ground = float(y.min())
    height = float(y.max() - ground)

    def joint_weights(name: str) -> np.ndarray:
        slot = rig.joint_slots[rig.node_indices[name]]
        return np.sum(rig.weights * (rig.joints_of == slot), axis=1)

    head = y[joint_weights("DEF-head") >= 0.5]
    pelvis = y[joint_weights("DEF-hips") >= 0.5]
    if not len(head) or not len(pelvis):
        raise RuntimeError("could not measure head or crotch vertices from the skin weights")
    return {
        "height": height,
        "head_ratio": float((head.max() - head.min()) / height),
        "leg_ratio": float((pelvis.min() - ground) / height),
    }


@lru_cache(maxsize=1)
def _rig() -> _Rig:
    return _Rig()


# direction -> (image-right axis, sign, depth axis, sign of "nearer to the camera"); the figure faces +z, so the camera of "e" stands at -x
VIEWS = {"e": (2, 1, 0, -1), "w": (2, -1, 0, 1), "s": (0, 1, 2, 1), "n": (0, -1, 2, -1)}


def draw_cell(verts: np.ndarray, tris: np.ndarray, direction: str, size: tuple[int, int], box: tuple[float, float, float], bg=(255, 0, 255)) -> Image.Image:
    """One frame: the figure on `bg`, `box` = (ground y, units per pixel row, horizontal centre) fixed over the whole cycle."""
    cw, ch = size
    hx, hs, dz, ds = VIEWS[direction]
    ground, scale, cx = box
    px = ((verts[:, hx] * hs - cx) * scale + cw / 2) * SS
    py = (ch * 0.94 - (verts[:, 1] - ground) * scale) * SS
    depth = verts[:, dz][tris].mean(1) * ds                  # larger = nearer
    n = np.cross(verts[tris[:, 1]] - verts[tris[:, 0]], verts[tris[:, 2]] - verts[tris[:, 0]])
    n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-9
    shade = (np.clip(np.abs(n @ LIGHT), 0, 1) * 0.65 + 0.3) * 215
    img = np.empty((ch * SS, cw * SS, 3), np.uint8)
    img[:] = bg
    for t in np.argsort(depth):                              # far first
        pts = np.stack([px[tris[t]], py[tris[t]]], 1).astype(np.int32)
        c = int(shade[t])
        cv2.fillConvexPoly(img, pts, (c, c, c), cv2.LINE_8)
    return Image.fromarray(img).resize((cw, ch), Image.LANCZOS)


def keys_of(rig: _Rig, motion: str) -> list[tuple[str, float]]:
    """(clip, time) of every frame: a loop is sampled evenly over one cycle, a one-shot evenly from its first to its last key."""
    clip, n, loop = MOTIONS[motion]
    if isinstance(clip, list):
        return [(c, t) for i, (c, k) in enumerate(clip) for t in np.linspace(0, rig.duration(c), k)[1 if i else 0:]]
    dur = rig.duration(clip)
    return [(clip, dur * i / n) for i in range(n)] if loop else [(clip, t) for t in np.linspace(0, dur, n)]


def sheet(motion: str, direction: str, canvas=(1536, 1024), cols=4, rows=2, n: int = 8, bg=(255, 0, 255), *, proportion: str | None = None, fill: float = 0.86) -> Image.Image:
    """The frames of a motion as a grid sheet like the output (frame order left to right, top row first), figure in grey on `bg`.
    The scale and the ground are fixed over the whole clip; each frame is centred on its own figure, so a lunge or roll stays in its cell."""
    rig = _rig()
    keys = keys_of(rig, motion)
    if len(keys) != n:
        raise ValueError(f"{motion} has {len(keys)} frames, the clip asks for {n}")
    cw, ch = canvas[0] // cols, canvas[1] // rows
    frames = [rig.pose(c, t, proportion=proportion) for c, t in keys]
    hx, hs = VIEWS[direction][0], VIEWS[direction][1]
    lo_y = min(v[:, 1].min() for v in frames)
    hi_y = max(v[:, 1].max() for v in frames)
    centre = [(v[:, hx] * hs).min() / 2 + (v[:, hx] * hs).max() / 2 for v in frames]
    half = max(max((v[:, hx] * hs).max() - c, c - (v[:, hx] * hs).min()) for v, c in zip(frames, centre))
    scale = min(ch * fill / (hi_y - lo_y), cw * 0.46 / half)
    out = Image.new("RGB", canvas, bg)
    for i, (v, c) in enumerate(zip(frames, centre)):
        out.paste(draw_cell(v, rig.tris, direction, (cw, ch), (lo_y, scale, c), bg), ((i % cols) * cw, (i // cols) * ch))
    return out
