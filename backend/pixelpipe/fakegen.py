"""Offline stand-in for the Codex image generator (same job as `generation.generate`).

Lets the whole loop (draw -> queue -> convert -> gates -> review -> approve -> export) run
without Codex and without quota: in tests, in cloud sessions and when developing the UI.
It does NOT say anything about prompt quality or real hit rates; those need real draws.

Modes (env `PIXELPIPE_FAKE_GENERATION`):
- `synthetic` (or `1`): draws a procedural pixel-art sheet that follows the prompt's layout,
  frame count, chroma key and direction. Quality is cycled through `PROFILES` so the
  gacha has good and bad candidates, like the real thing.
- `replay`: hands out the `raw_*.png` files of a recorded run folder tree
  (`PIXELPIPE_REPLAY_DIR`, produced by `PIXELPIPE_RECORD_DIR` on a machine with Codex),
  round-robin.

Profiles (env `PIXELPIPE_FAKE_PROFILE`, comma list, default = built-in rotation):
good, shuffled, half_step, oversize, residue, merged, error.
"""
from __future__ import annotations

import hashlib
import itertools
import json
import os
import re
import shutil
import threading
from pathlib import Path

import numpy as np
from PIL import Image

ROTATION = ["good", "shuffled", "half_step", "good", "oversize", "residue", "good", "merged"]
PROFILES = {"good", "shuffled", "half_step", "oversize", "residue", "merged", "error"}

_counter = itertools.count()
_lock = threading.Lock()
_replay_i = itertools.count()


def mode() -> str | None:
    v = os.environ.get("PIXELPIPE_FAKE_GENERATION", "").strip().lower()
    if not v or v in ("0", "false", "no"):
        return None
    return "replay" if v == "replay" else "synthetic"


def enabled() -> bool:
    return mode() is not None


def _profile(seed: int) -> str:
    wanted = [p.strip() for p in os.environ.get("PIXELPIPE_FAKE_PROFILE", "").split(",") if p.strip()]
    wanted = [p for p in wanted if p in PROFILES] or ROTATION
    return wanted[seed % len(wanted)]


# --- reading the compiled prompt (see prompts.DEFAULT_TEMPLATE) --------------------------
def parse_prompt(prompt: str) -> dict:
    m = re.search(r"(\d+) frames", prompt)
    frames = int(m.group(1)) if m else 1   # a single still view names no frame count
    m = re.search(r"(\d+) columns x (\d+) rows", prompt)
    cols, rows = map(int, m.groups()) if m else (1, 1)
    key = re.search(r"solid flat \w+ #([0-9A-Fa-f]{6})", prompt)  # not a palette colour from the bible
    low = prompt.lower()
    if "back / north" in low:
        direction = "n"
    elif "facing right" in low:
        direction = "e"
    elif "facing left" in low:
        direction = "w"
    else:
        direction = "s"
    kind = "cycle" if re.search(r"(walk|run) cycle|movement loop", low) else "breathe" if "breathing" in low else "swing"
    aspect = re.search(r"roughly (\d+):(\d+)", prompt)
    return {"frames": frames, "cols": cols, "rows": rows,
            "key": tuple(int(key.group(1)[i:i + 2], 16) for i in (0, 2, 4)) if key else (255, 0, 255),
            "direction": direction, "kind": kind,
            "aspect": tuple(map(int, aspect.groups())) if aspect else (3, 2)}


# --- drawing -----------------------------------------------------------------------
OUTLINE = (34, 28, 40)
LIFT, STRIDE = 8, 3  # leg lift / stride amplitude in native px at the reference height


def _palette(seed_text: str) -> dict:
    h = int(hashlib.sha1(seed_text.encode()).hexdigest(), 16)
    pick = lambda n: (h >> (n * 8)) & 0xFF  # noqa: E731
    return {
        "skin": (226, 178, 140), "hair": (60 + pick(0) % 90, 40 + pick(1) % 50, 30 + pick(2) % 40),
        "shirt": (90 + pick(3) % 120, 90 + pick(4) % 120, 110 + pick(5) % 120),
        "pants": (50 + pick(6) % 60, 56 + pick(7) % 60, 90 + pick(8) % 60),
        "boots": (88, 60, 44), "cape": (170, 50, 56),
    }


def _rect(img: np.ndarray, x0: int, y0: int, x1: int, y1: int, col) -> None:
    H, W = img.shape[:2]
    x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, W), min(y1, H)
    if x1 > x0 and y1 > y0:
        img[y0:y1, x0:x1] = col


def _blob(img: np.ndarray, x0: int, y0: int, x1: int, y1: int, col) -> None:
    """Outlined rectangle with a darker lower edge so every block boundary has contrast."""
    _rect(img, x0 - 1, y0 - 1, x1 + 1, y1 + 1, OUTLINE)
    _rect(img, x0, y0, x1, y1, col)
    _rect(img, x0, y1 - 1, x1, y1, tuple(int(c * 0.78) for c in col))
    # 1px highlights on the top and left edges: edges at both parities, so the pixel grid
    # period can't be mistaken for a multiple of itself
    light = tuple(min(255, int(c * 1.25) + 12) for c in col)
    _rect(img, x0, y0, x1, y0 + 1, light)
    _rect(img, x0, y0 + 1, x0 + 1, y1 - 1, light)


def _tri(a: float) -> float:
    """Triangle wave in [-1, 1] with period 2*pi: evenly spaced poses -> even frame-to-frame steps."""
    return 2.0 / np.pi * np.arcsin(np.sin(a))


def draw_native(pal: dict, height: int, direction: str, phase: float, kind: str, half_step: bool = False,
                frames: int = 8) -> np.ndarray:
    """One frame at native resolution (RGBA, transparent background). `phase` in [0, 1)."""
    s = height / 58.0
    n = lambda v: int(round(v * s))  # noqa: E731
    na = lambda v: int(round(v * max(s, 1.138)))  # noqa: E731  motion amplitude: small sprites still need visible steps
    W, H = n(46), height + 2
    img = np.zeros((H, W, 3), np.uint8)
    mask = np.zeros((H, W), bool)
    cx = W // 2
    ang = 2 * np.pi * phase + np.pi / frames  # sample half a step off the wave's extremes
    swing = _tri(ang)
    stride = int(round(_tri(ang + np.pi / 2) * na(STRIDE))) if kind == "cycle" else 0
    if half_step:
        swing = abs(swing)  # only one side ever moves: the "半步/单侧" failure
    bob = 0
    if kind == "breathe":
        bob = int(round((_tri(ang) + 1) / 2 * n(5)))  # knees flex, feet stay planted
        swing = 0.0
    elif kind == "swing":
        swing = phase * 2.0  # progressive raise, not a loop
        stride = int(round(phase * n(8)))  # lunge forward over the clip

    foot = H - 1  # feet baseline, same in every frame
    leg_len, torso, head = n(24), n(18), n(18)
    lift_l = int(round(max(0.0, swing) * na(LIFT))) if kind == "cycle" else 0
    lift_r = int(round(max(0.0, -swing) * na(LIFT))) if kind == "cycle" else 0
    hip_y = foot - leg_len + 1 + (bob if kind == "breathe" else 0)
    side = direction in ("e", "w")
    sgn = 1 if direction != "w" else -1

    # the leg stepping toward the viewer is lit brighter, the other one darker: a continuous
    # cue that keeps frame-to-frame steps even without extra silhouette change
    lean = _tri(ang + np.pi / 2) if kind == "cycle" else 0.0
    kl, kr = 1 + 0.35 * lean, 0.82 * (1 - 0.35 * lean)
    lit = lambda c, k: tuple(int(min(255, max(0, v * k))) for v in c)  # noqa: E731
    if side:
        dx = stride if kind == "cycle" else 0
        _blob(img, cx - n(4) - dx, hip_y, cx + n(1) - dx, foot + 1 - lift_l, lit(pal["pants"], kl))
        _blob(img, cx - n(1) + dx, hip_y, cx + n(4) + dx, foot + 1 - lift_r, lit(pal["pants"], kr))
        _blob(img, cx - n(5) - dx, foot - n(3) - lift_l, cx + n(2) - dx + sgn, foot + 1 - lift_l, lit(pal["boots"], kl))
        _blob(img, cx - n(2) + dx, foot - n(3) - lift_r, cx + n(5) + dx + sgn, foot + 1 - lift_r, lit(pal["boots"], kr))
    else:
        _blob(img, cx - n(8), hip_y, cx - n(2), foot + 1 - lift_l, lit(pal["pants"], kl))
        _blob(img, cx + n(2), hip_y, cx + n(8), foot + 1 - lift_r, lit(pal["pants"], kr))
        _blob(img, cx - n(9) + stride, foot - n(3) - lift_l, cx - n(1) + stride, foot + 1 - lift_l, lit(pal["boots"], kl))
        _blob(img, cx + n(1) - stride, foot - n(3) - lift_r, cx + n(9) - stride, foot + 1 - lift_r, lit(pal["boots"], kr))

    ty = hip_y - torso
    if direction == "n":
        _blob(img, cx - n(10), ty - 1, cx + n(10), hip_y + 1, pal["cape"])
    else:
        _blob(img, cx - n(9), ty, cx + n(9), hip_y + 1, pal["shirt"])
    arm_y = ty + n(2)
    if kind == "swing":
        ay = arm_y - int(round(min(swing, 1.0) * n(12)))
        _blob(img, cx + n(9), ay, cx + n(13), ay + n(12), pal["skin"])
        _blob(img, cx - n(13), arm_y, cx - n(9), arm_y + n(12), pal["skin"])
    else:
        al = int(round(-swing * n(5))) if kind == "cycle" else 0
        ar = -al
        _blob(img, cx - n(14), arm_y + al, cx - n(9), arm_y + n(12) + al, pal["skin"])
        _blob(img, cx + n(9), arm_y + ar, cx + n(14), arm_y + n(12) + ar, pal["skin"])

    hy = ty - head + n(2)
    _blob(img, cx - n(9), hy, cx + n(9), hy + head, pal["skin"] if direction != "n" else pal["hair"])
    if direction != "n":
        _rect(img, cx - n(9), hy, cx + n(9), hy + n(6), pal["hair"])
        ex = [cx - n(5), cx + n(2)] if not side else [cx + sgn * n(3) - n(1)]
        for x in ex:
            _rect(img, x, hy + n(9), x + n(3), hy + n(12), OUTLINE)
    mask[(img != 0).any(axis=2)] = True
    out = np.zeros((H, W, 4), np.uint8)
    out[..., :3], out[..., 3] = img, mask * 255
    return out


def _upscale(native: np.ndarray, period: float) -> np.ndarray:
    """Non-integer nearest-neighbour upscale: what a model's 'pixel art' looks like."""
    h, w = native.shape[:2]
    H, W = int(h * period), int(w * period)
    yi = np.minimum((np.arange(H) / period).astype(int), h - 1)
    xi = np.minimum((np.arange(W) / period).astype(int), w - 1)
    return native[yi][:, xi]


def render_prop(prompt: str, seed: int, native_height: int = 70, period: float = 6.0) -> Image.Image:
    """A blocky tree-like prop (trunk + crown, outlined) on the chroma background: stands in for an env_prop draw."""
    m = re.search(r"solid flat \w+ #([0-9A-Fa-f]{6})", prompt)
    key = tuple(int(m.group(1)[i:i + 2], 16) for i in (0, 2, 4)) if m else (255, 0, 255)
    h = native_height
    w = int(h * 0.8)
    img = np.zeros((h, w, 3), np.uint8)
    cx = w // 2
    _blob(img, cx - 4, h * 6 // 10, cx + 4, h - 1, (110, 76, 52))
    _blob(img, 3, 3, w - 3, h * 65 // 100, (60 + seed % 5 * 8, 140, 70))
    _blob(img, 9, 9, w - 12, h // 4, (96, 176, 96))
    mask = (img != 0).any(axis=2)
    up = _upscale(np.dstack([img, mask * 255]).astype(np.uint8), period)
    H, W = 1024, 1536
    bg = np.empty((H, W, 3), np.uint8)
    bg[:] = key
    y0, x0 = (H - up.shape[0]) // 2, (W - up.shape[1]) // 2
    mm = up[..., 3] > 0
    bg[y0:y0 + up.shape[0], x0:x0 + up.shape[1]][mm] = up[..., :3][mm]
    return Image.fromarray(bg, "RGB")


def render_sheet(prompt: str, seed: int, profile: str, native_height: int = 66, period: float = 5.4) -> Image.Image:
    if "environment prop" in prompt:
        return render_prop(prompt, seed)
    spec = parse_prompt(prompt)
    ar = spec["aspect"]
    cw_, ch_ = (1536, 1536 * ar[1] // ar[0]) if ar[0] else (1536, 1024)
    W, H = spec["cols"] * (cw_ // spec["cols"]), spec["rows"] * (ch_ // spec["rows"])
    rng = np.random.default_rng(seed)
    bg = np.empty((H, W, 3), np.uint8)
    bg[:] = spec["key"]
    bg = np.clip(bg.astype(int) + rng.integers(-4, 5, bg.shape), 0, 255).astype(np.uint8)

    n = spec["frames"]
    height = int(native_height * (1.3 if profile == "oversize" else 1.0))
    pal = _palette(prompt.split("Character:")[-1].split(".")[0])
    frames = []
    for i in range(n):
        t = i / n
        frames.append(draw_native(pal, height, spec["direction"], t, spec["kind"],
                                  half_step=profile == "half_step", frames=n))
    if profile == "shuffled":
        order = list(rng.permutation(n))
        frames = [frames[k] for k in order]

    cell_w, cell_h = W // spec["cols"], H // spec["rows"]
    for i, f in enumerate(frames):
        up = _upscale(f, period)
        r, c = divmod(i, spec["cols"])
        x0 = c * cell_w + (cell_w - up.shape[1]) // 2
        y1 = (r + 1) * cell_h - max(8, int(cell_h * 0.06))
        if profile == "merged" and i == 0:
            x0 = c * cell_w + cell_w - up.shape[1] // 2  # straddles the cell edge -> G2 fails
        y0 = y1 - up.shape[0]
        sub = (slice(max(y0, 0), min(y1, H)), slice(max(x0, 0), min(x0 + up.shape[1], W)))
        a = up[sub[0].start - y0: sub[0].stop - y0, sub[1].start - x0: sub[1].stop - x0]
        m = a[..., 3] > 0
        bg[sub][m] = a[..., :3][m]
    if profile == "residue":  # stray marks in the empty top of every cell: G1 residue
        for i in range(n):
            r, c = divmod(i, spec["cols"])
            x, y = c * cell_w + cell_w // 2 - 12, r * cell_h + 18
            bg[y:y + 24, x:x + 24] = (40, 36, 48)
    return Image.fromarray(bg, "RGB")


# --- the adapter entry point (same contract as generation.generate) ---------------------------
def generate(prompt: str, images: list[Path], run_dir: Path, timeout: int, workdir: Path,
             native_height: int = 66) -> dict:
    run_dir.mkdir(parents=True, exist_ok=True)
    (run_dir / "prompt.md").write_text(prompt, encoding="utf-8")
    if mode() == "replay":
        meta = _replay(run_dir)
    else:
        with _lock:
            seed = next(_counter)
        profile = _profile(seed)
        if profile == "error":
            meta = {"status": "failed", "returncode": 1, "elapsed_s": 0.0, "thread_id": None, "images": [],
                    "commands_attempted": 0, "quota_before": None, "quota_after": None, "fake": True, "profile": profile}
        else:
            dst = run_dir / "raw_1.png"
            render_sheet(prompt, seed, profile, native_height).save(dst)
            meta = {"status": "done", "returncode": 0, "elapsed_s": 0.0, "thread_id": f"fake-{seed}",
                    "images": [str(dst)], "commands_attempted": 0, "quota_before": None, "quota_after": None,
                    "fake": True, "profile": profile}
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    return meta


def generate_sheet(prompt: str, run_dir: Path, figures: int = 4) -> dict:
    """Offline stand-in for a row of figures on the chroma background."""
    run_dir.mkdir(parents=True, exist_ok=True)
    (run_dir / "prompt.md").write_text(prompt, encoding="utf-8")
    with _lock:
        seed = next(_counter)
    img = np.zeros((1024, 1536, 3), np.uint8)
    img[:] = parse_prompt(prompt)["key"]
    for i in range(figures):
        x0 = round((i + 0.5) * img.shape[1] / figures) - 100
        _rect(img, x0 + 40, 250, x0 + 160, 370, (217, 160, 102))   # head
        _rect(img, x0 + 20, 370, x0 + 180, 620, (43, 58, 103))     # cloak
        _rect(img, x0 + 50, 620, x0 + 150, 700, (58, 42, 34))      # boots
    dst = run_dir / "raw_1.png"
    Image.fromarray(img, "RGB").save(dst)
    meta = {"status": "done", "returncode": 0, "elapsed_s": 0.0, "thread_id": f"fake-sheet-{seed}", "images": [str(dst)],
            "commands_attempted": 0, "quota_before": None, "quota_after": None, "fake": True}
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    return meta


def _replay(run_dir: Path) -> dict:
    root = Path(os.environ.get("PIXELPIPE_REPLAY_DIR", ""))
    pool = sorted(root.rglob("raw_*.png")) if root.is_dir() else []
    if not pool:
        raise RuntimeError("PIXELPIPE_REPLAY_DIR has no raw_*.png recordings")
    src = pool[next(_replay_i) % len(pool)]
    dst = run_dir / "raw_1.png"
    shutil.copy(src, dst)
    return {"status": "done", "returncode": 0, "elapsed_s": 0.0, "thread_id": f"replay-{src.parent.name}",
            "images": [str(dst)], "commands_attempted": 0, "quota_before": None, "quota_after": None,
            "fake": True, "replay_of": str(src)}


def record(run_dir: Path, meta: dict) -> None:
    """Copy a real run (prompt, events, meta, raw images) into PIXELPIPE_RECORD_DIR so it can
    be committed as a fixture and replayed elsewhere."""
    target = os.environ.get("PIXELPIPE_RECORD_DIR")
    if not target or not meta.get("images"):
        return
    dst = Path(target) / run_dir.name
    dst.mkdir(parents=True, exist_ok=True)
    for name in ("prompt.md", "meta.json", "events.jsonl", "stderr.txt"):
        if (run_dir / name).exists():
            shutil.copy(run_dir / name, dst / name)
    for img in meta["images"]:
        shutil.copy(img, dst / Path(img).name)
