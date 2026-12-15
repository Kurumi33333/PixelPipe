"""Quality gates (handbook §14), ported from spikes/03-guided-gen/{gates,cycle_check}.py.

Each gate returns (verdict, details) with verdict in pass / warn / fail. Thresholds come
from the project's `gates` config; asset classes can skip gates (e.g. flyers skip G4).
"""
from __future__ import annotations

import itertools

import numpy as np
from PIL import Image, ImageFilter

from .convert import Conversion
from .gait import g8_gait, g9_pose


def _v(ok: bool, warn: bool = False) -> str:
    return "pass" if ok else ("warn" if warn else "fail")


# --- on the raw sheet -------------------------------------------------------------
def g1_background(rgb: np.ndarray, bg: np.ndarray, boxes) -> tuple[str, dict]:
    h, w = bg.shape
    band = np.zeros((h, w), bool)
    band[:12], band[-12:], band[:, :12], band[:, -12:] = True, True, True, True
    border = float(bg[band].mean())
    bg_std = float(rgb[bg].std(axis=0).mean()) if bg.any() else 0.0
    outside = np.ones((h, w), bool)
    for x0, y0, x1, y1 in boxes:
        outside[max(y0 - 8, 0): y1 + 8, max(x0 - 8, 0): x1 + 8] = False
    residue = float((~bg)[outside].mean())
    ok = border > 0.99 and bg_std < 12 and residue < 0.002
    return _v(ok, warn=border > 0.97), {"border_key": round(border, 4), "bg_std": round(bg_std, 2), "residue": round(residue, 5)}


def g2_layout(shape, boxes, layout: tuple[int, int], expected: int) -> tuple[str, dict]:
    h, w = shape[:2]
    cols, rows = layout
    cw, ch = w / cols, h / rows
    cells, touching = set(), 0
    for x0, y0, x1, y1 in boxes:
        c, r = int(((x0 + x1) / 2) // cw), int(((y0 + y1) / 2) // ch)
        cells.add((r, c))
        if x0 < c * cw + 2 or x1 > (c + 1) * cw - 2 or y0 < r * ch + 2 or y1 > (r + 1) * ch - 2:
            touching += 1
    ok = len(boxes) == expected and len(cells) == expected and touching == 0
    return _v(ok), {"sprites": len(boxes), "cells": len(cells), "touching_edge": touching}


# --- on the conversion ---------------------------------------------------------------
def g3_grid(conv: Conversion) -> tuple[str, dict]:
    px, py = conv.block_px
    non_square = abs(px - py) / px
    sx = [(b[2] - b[0]) / n[0] for b, n in zip(conv.boxes, conv.native_sizes)]
    spread = (max(sx) - min(sx)) / float(np.mean(sx))
    # each axis is cut with its own fitted period (within +-3% of the joint one), so a drawing stretched by a few percent is already
    # squared up in the output; only a stretch near the fit's limit is left for the user to look at
    return _v(non_square < 0.05 and spread < 0.05, warn=non_square < 0.08), {
        "block_px": [round(px, 3), round(py, 3)], "non_square": round(non_square, 4), "x_scale_spread": round(spread, 4)}


def g4_baseline(frames, cfg: dict | None = None) -> tuple[str, dict]:
    feet, heads = [], []
    for f in frames:
        a = f[..., 3] > 0
        ys, xs = np.nonzero(a)
        feet.append(int(ys.max()))
        top = a[: ys.min() + max(1, int((ys.max() - ys.min()) * 0.3))]
        heads.append(float(np.nonzero(top)[1].mean()))
    fs, hs = max(feet) - min(feet), max(heads) - min(heads)
    (fp, fw), hp = (cfg or {}).get("baseline_feet", (1, 2)), (cfg or {}).get("baseline_head", 2)
    return _v(fs <= fp and hs <= hp, warn=fs <= fw), {"feet_spread": fs, "head_x_spread": round(hs, 2)}


def g10_frames(conv: Conversion, cfg: dict) -> tuple[str, dict]:
    """Per-frame audit (handbook §59): a frame drawn at another size or with far more / less body than its siblings is a bad frame.
    Height is the native height as drawn (before it was evened out); area is the number of body pixels in the final frame."""
    hs = np.array(conv.raw_heights or [h for _, h in conv.native_sizes], float)
    areas = np.array([(f[..., 3] > 0).sum() for f in conv.frames], float)
    if len(hs) < 3 or not areas.all():
        return "skip", {}
    hdev = np.abs(hs / np.median(hs) - 1)
    adev = np.abs(areas / np.median(areas) - 1)
    hw, hf = cfg.get("frame_height_dev", (0.06, 0.12))
    aw, af = cfg.get("frame_area_dev", (0.2, 0.35))
    bad = [i + 1 for i in range(len(hs)) if hdev[i] > hw or adev[i] > aw]
    worst = bool((hdev > hf).any() or (adev > af).any())
    return ("fail" if worst else "warn" if bad else "pass"), {
        "bad_frames": bad, "height_dev": round(float(hdev.max()), 3), "area_dev": round(float(adev.max()), 3)}


def g11_redraw(conv: Conversion, cfg: dict, timed: bool = False) -> tuple[str, dict]:
    """Loops (§79): an idle is the same drawing breathing, ~10% of the body changing between frames. When the model drew every frame
    anew (clothes, hair, belt redrawn each time) far more changes and the loop shakes; no smoothing can save that."""
    if conv.redraw is None:
        return "skip", {}
    w, f = cfg.get("redraw_share", (0.2, 0.28))
    v = "fail" if conv.redraw > f else "warn" if conv.redraw > w else "pass"
    if timed and v == "fail":   # a video is one continuous take: frames differ by real motion and compression, not by being drawn anew; a person decides
        v = "warn"
    return v, {"share": round(conv.redraw, 3), "warn_at": w, "fail_at": f, "video": timed}


def leg_signal(f: np.ndarray) -> np.ndarray:
    img = Image.fromarray(f, "RGBA")
    c = Image.new("RGBA", img.size, (0, 0, 0, 255))
    c.alpha_composite(img)
    return np.asarray(c.convert("L").crop((0, int(img.height * 0.62), img.width, img.height))
                      .filter(ImageFilter.GaussianBlur(1.2))).astype(float)


def step_matrix(frames) -> np.ndarray:
    L = [leg_signal(f) for f in frames]
    return np.array([[np.abs(a - b).mean() for b in L] for a in L])


def _steps(D, order):
    n = len(order)
    return [float(D[order[i], order[(i + 1) % n]]) for i in range(n)]


def side_signal(f: np.ndarray, y0f: float = 0.72, y1f: float = 1.0) -> float:
    """Signed left/right lower-body asymmetry: which foot is forward (front views)."""
    a = f[..., 3] > 0
    ys, xs = np.nonzero(a)
    top, bot = ys.min(), ys.max()
    h = bot - top + 1
    cx = np.median(xs[ys < top + h * 0.3])
    band = a[int(top + h * y0f): int(top + h * y1f) + 1]
    by, bx = np.nonzero(band)
    left, right = by[bx < cx], by[bx >= cx]
    return float(left.mean() - right.mean()) if len(left) and len(right) else 0.0


def _sign_changes(v, eps):
    s = [np.sign(x) for x in v if abs(x) > eps]
    return sum(1 for i in range(len(s)) if s[i] != s[(i + 1) % len(s)]) if len(s) >= 2 else 0


def cycle_complete(v, amp_min: float, dur_min: float) -> dict:
    pos, neg = max(v), -min(v)
    peak = max(pos, neg)
    if peak <= 0:
        return {"complete": False, "amp_balance": 0.0, "dur_balance": 0.0, "sign_changes": 0}
    eps = 0.3 * peak
    n_pos, n_neg = sum(x > eps for x in v), sum(x < -eps for x in v)
    amp = min(pos, neg) / peak
    dur = min(n_pos, n_neg) / max(n_pos, n_neg) if max(n_pos, n_neg) else 0.0
    sc = _sign_changes(v, eps)
    return {"complete": sc == 2 and amp >= amp_min and dur >= dur_min,
            "amp_balance": round(amp, 3), "dur_balance": round(dur, 3), "sign_changes": sc}


def suggest_order(frames, cfg: dict, use_cycle: bool = True, top_k: int = 200) -> dict:
    """Smoothest cyclic order (frame 1 fixed); among the top_k smoothest, prefer one that
    is a complete left/right cycle (handbook §14.3, G5b). Orders are 1-based."""
    n = len(frames)
    D = step_matrix(frames)
    ranked = sorted(((0,) + p for p in itertools.permutations(range(1, n))),
                    key=lambda o: (max(_steps(D, o)), sum(_steps(D, o))))
    v = [side_signal(f) for f in frames]
    chosen, cyc = ranked[0], None
    if use_cycle:
        for o in ranked[:top_k]:
            c = cycle_complete([v[i] for i in o], cfg["cycle_amp_balance"], cfg["cycle_dur_balance"])
            if c["complete"]:
                chosen, cyc = o, c
                break
    if cyc is None:
        cyc = cycle_complete([v[i] for i in chosen], cfg["cycle_amp_balance"], cfg["cycle_dur_balance"])
    s = _steps(D, chosen)
    return {"order": [i + 1 for i in chosen], "steps": [round(x, 1) for x in s],
            "mean_step": round(float(np.mean(s)), 2), "max_step": round(max(s), 2), "cycle": cyc,
            "original_steps": [round(x, 1) for x in _steps(D, list(range(n)))]}


# Gate profiles per clip kind. Locomotion is what the thresholds were calibrated on (§14);
# idle loops are subtle by nature (no "holds" check, no left/right cycle); one-shot actions
# (attack, hurt, dash) are sequences: frame order is never rearranged and only big jumps count.
LOCOMOTION, LOOP, ONESHOT = "locomotion", "loop", "oneshot"
PROFILE_BY_CLIP = {"walk": LOCOMOTION, "run": LOCOMOTION, "move": LOCOMOTION, "idle": LOOP, "battle_idle": LOOP}


def gate_profile(clip_def: dict) -> str:
    """`gate_profile` in the clip definition wins; else by clip name; else by loop flag."""
    return clip_def.get("gate_profile") or PROFILE_BY_CLIP.get(clip_def.get("base") or clip_def["clip"]) or (LOOP if clip_def.get("loop") else ONESHOT)


def sequence_order(frames) -> dict:
    """Keep generation order; steps are measured along the sequence, not around a loop."""
    D = step_matrix(frames)
    n = len(frames)
    s = [float(D[i, i + 1]) for i in range(n - 1)]
    return {"order": list(range(1, n + 1)), "steps": [round(x, 1) for x in s],
            "mean_step": round(float(np.mean(s)), 2) if s else 0.0, "max_step": round(max(s), 2) if s else 0.0,
            "cycle": {"complete": None, "amp_balance": 0.0, "dur_balance": 0.0, "sign_changes": 0}, "original_steps": [round(x, 1) for x in s]}


def cyclic_order(frames) -> dict:
    """Keep generation order; steps are measured around the loop (frame n back to frame 1)."""
    D = step_matrix(frames)
    n = len(frames)
    s = _steps(D, list(range(n)))
    cyc = cycle_complete([side_signal(f) for f in frames], 0.7, 0.6)
    return {"order": list(range(1, n + 1)), "steps": [round(x, 1) for x in s], "mean_step": round(float(np.mean(s)), 2),
            "max_step": round(max(s), 2), "cycle": cyc, "original_steps": [round(x, 1) for x in s]}


def g5_motion(order_info: dict, cfg: dict, profile: str = LOCOMOTION) -> tuple[str, dict]:
    s = order_info["steps"]
    if profile == ONESHOT:
        ok = bool(s) and max(s) <= cfg["smooth_max"]
        return _v(ok, warn=bool(s) and max(s) <= cfg["smooth_max"] * 1.3), {
            "mean_step": order_info["mean_step"], "max_step": order_info["max_step"], "holds_after_position": []}
    if profile == LOOP:
        min_loop_step = float(cfg.get("loop_min_step", 0.25))
        static = (not s) or (max(s) < min_loop_step)
        smooth = (not static) and np.mean(s) <= cfg["smooth_mean"] and max(s) <= cfg["smooth_max"]
        holds = list(range(1, len(s) + 1)) if static else []
        out = {"mean_step": order_info["mean_step"], "max_step": order_info["max_step"], "holds_after_position": holds}
        if static:
            out["static"] = True
        return _v(smooth, warn=not static), out
    hold = cfg["hold_step"]
    smooth = np.mean(s) <= cfg["smooth_mean"] and max(s) <= cfg["smooth_max"] and min(s) >= hold
    holds = [i + 1 for i, x in enumerate(s) if x < hold]
    return _v(smooth, warn=not holds), {"mean_step": order_info["mean_step"], "max_step": order_info["max_step"], "holds_after_position": holds}


def g5b_cycle(order_info: dict) -> tuple[str, dict]:
    c = order_info["cycle"]
    return _v(c["complete"], warn=c["amp_balance"] >= 0.6), c


def g6_size(conv: Conversion, cls: dict, own_height: float | None = None, *, final_size: bool = False) -> tuple[str, dict]:
    """Native height. With `own_height` (median of the character's approved clips) the yardstick is the character itself: clips
    drawn at another pixel density jump in size when the game switches between them. Otherwise the class band decides
    (pixel art is never rescaled)."""
    heights = [h for _, h in conv.native_sizes]
    band = cls.get("native_height_px")
    if not final_size and getattr(conv, "scaled_to", None):   # §74: the sheet was scaled to the game view's height; how far it had to be scaled is the test
        drawn = float(conv.raw_height or np.median(heights))
        scale = conv.scaled_to / drawn
        v = "pass" if abs(scale - 1) <= 0.15 else ("warn" if abs(scale - 1) <= 0.3 else "fail")
        return v, {"native_height": int(np.median(heights)), "drawn_height": int(drawn), "game_height": round(float(conv.scaled_to), 1),
                   "scale": round(float(scale), 3)}
    med = int(conv.raw_height if not final_size and getattr(conv, "raw_height", None) else np.median(heights))
    if own_height:
        dev = med / own_height - 1
        v = "pass" if abs(dev) <= 0.08 else ("warn" if abs(dev) <= 0.15 else "fail")
        return v, {"native_height": med, "own_height": round(float(own_height), 1), "dev": round(float(dev), 3), "band": band, "fits_class_cell": conv.fits_class_cell}
    if not band:
        return "pass", {"native_height": med}
    lo, hi = band
    ok = lo <= med <= hi and conv.fits_class_cell
    return _v(ok), {"native_height": med, "band": band, "fits_class_cell": conv.fits_class_cell}


def identity_from_frames(frames) -> dict:
    """A character's identity from its approved anchor clip: the colours it uses (already palette-snapped) and how much
    of the sprite each covers."""
    px = np.concatenate([f[..., :3][f[..., 3] > 127] for f in frames]).astype(int)
    cols, counts = np.unique(px, axis=0, return_counts=True)
    heights = [np.ptp(np.nonzero((f[..., 3] > 127).any(1))[0]) + 1 for f in frames if (f[..., 3] > 127).any()]
    return {"palette": cols, "hist": counts / counts.sum(), "height": float(np.median(heights))}


def _nearest(px: np.ndarray, pal: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    d = np.zeros((len(px), len(pal)))
    for k in range(0, len(px), 20000):   # chunked: (N, K) distances stay small
        d[k:k + 20000] = (((px[k:k + 20000, None, :] - pal[None]) ** 2).sum(-1))
    i = d.argmin(1)
    return i, np.sqrt(d[np.arange(len(px)), i])


def g7_identity(conv: Conversion, identity: dict | None, cfg: dict) -> tuple[str, dict]:
    """Same character as the anchor clip? Checks on the drawn pixels before palette snapping:
    off  = share of the sprite drawn in colours no anchor colour is close to (hue drift: hair or outfit recoloured);
    mix  = L1 distance between colour-coverage histograms (parts that grew, vanished or swapped colours; views differ,
           a back view shows more hair, so this band is wide);
    size = native height / the anchor's (a character drawn bigger or smaller has a different pixel density).
    Calibrated on the echo project: on-model clips off <= 0.04, recoloured hair 0.075-0.13, another character 0.3+."""
    if identity is None or conv.native_pixels is None or not len(conv.native_pixels):
        return "skip", {}
    pal = np.asarray(identity["palette"], int)
    from .convert import build_palette

    px = conv.native_pixels.astype(int)
    own = build_palette(px, len(conv.palette))                 # this sheet's own colours (conv.palette may be the locked one)
    oi, _ = _nearest(px, own)
    own_w = np.bincount(oi, minlength=len(own)) / len(oi)
    near, dist = _nearest(own, pal)
    off = float(own_w[dist > cfg.get("identity_color_dist", 24)].sum())
    hist = np.bincount(near[oi], minlength=len(pal)) / len(oi)
    mix = float(np.abs(hist - np.asarray(identity["hist"])).sum())
    size = float(np.median([h for _, h in conv.native_sizes]) / identity["height"]) if identity.get("height") else 1.0
    bands = {"off": cfg.get("identity_off", (0.05, 0.12)), "mix": cfg.get("identity_mix", (0.75, 1.05)),
             "size": cfg.get("identity_size", (0.1, 0.22))}
    vals = {"off": off, "mix": mix, "size": abs(size - 1)}
    verdict = "fail" if any(vals[k] > bands[k][1] for k in vals) else ("warn" if any(vals[k] > bands[k][0] for k in vals) else "pass")
    return verdict, {"off": round(off, 3), "mix": round(mix, 3), "size": round(size, 2)}


def run_static(sheet: Image.Image, conv: Conversion, project, cls: dict, size_band: bool = True, own_height: float | None = None) -> dict:
    """Gates for a single static prop (environment asset): clean background, square pixel grid, size band. A character view is a
    reference drawn big (the four-view row), not a game frame, so it skips the size band (`size_band=False`)."""
    from .convert import chroma_mask

    rgb = np.asarray(sheet.convert("RGB")).astype(int)
    bg = chroma_mask(rgb, project.chroma_rgb())
    gates = {"G1_background": g1_background(rgb, bg, conv.boxes), "G3_grid": g3_grid(conv)}
    if size_band or own_height:
        gates["G6_size"] = g6_size(conv, cls, own_height, final_size=bool(own_height))
    verdicts = [v for v, _ in gates.values()]
    overall = "fail" if "fail" in verdicts else ("warn" if "warn" in verdicts else "pass")
    order = {"order": [1], "steps": [], "mean_step": 0.0, "max_step": 0.0, "cycle": {"complete": None}, "original_steps": []}
    return {"overall": overall, "gates": {k: {"verdict": v, **d} for k, (v, d) in gates.items()}, "order": order}


def run_all(sheet: Image.Image, conv: Conversion, project, cls: dict, layout, expected: int,
            front_view: bool = True, profile: str = LOCOMOTION, identity: dict | None = None,
            pose: tuple[str, dict] | None = None, own_height: float | None = None, timed: bool = False, ordered: bool = False) -> dict:
    """All gates for one candidate. Returns {'gates': {...}, 'order': {...}}. `timed`: the frames were cut from a video, in time order."""
    from .convert import chroma_mask

    rgb = np.asarray(sheet.convert("RGB")).astype(int)
    bg = chroma_mask(rgb, project.chroma_rgb())
    cfg = project.gates
    if timed:   # a video candidate: its own bands (§152)
        cfg = {**cfg, **cfg.get("video", {}), "gait_bands": {**cfg.get("gait_bands", {}), **cfg.get("video", {}).get("gait_bands", {})}}
    skip = set(cls.get("skip_gates", []))
    if profile == ONESHOT:
        order = sequence_order(conv.frames)
    elif pose is not None or timed or ordered:
        order = cyclic_order(conv.frames)
    else:
        order = suggest_order(conv.frames, cfg, use_cycle=profile == LOCOMOTION and front_view and "G5b_cycle" not in skip)
    gates = {
        "G1_background": g1_background(rgb, bg, conv.boxes),
        "G2_layout": g2_layout(rgb.shape, conv.boxes, layout, expected),
        "G3_grid": g3_grid(conv),
        "G4_baseline": g4_baseline(conv.frames, cfg),
        "G5_motion": g5_motion(order, cfg, profile),
        "G5b_cycle": g5b_cycle(order),
        "G6_size": g6_size(conv, cls, own_height),
        "G7_identity": g7_identity(conv, identity, cfg),
        "G9_pose": g9_pose(conv.frames, pose[0], pose[1]) if pose is not None else ("skip", {}),
        "G10_frames": g10_frames(conv, cfg),
        "G11_redraw": g11_redraw(conv, cfg, timed) if profile == LOOP else ("skip", {}),
        "G8_gait": g8_gait(conv.frames, order["order"], front_view, cfg, profile == LOCOMOTION) if profile != ONESHOT and cfg.get("gait", True) else ("skip", {}),
    }
    for k in list(gates):
        if k in skip or (k == "G5b_cycle" and (not front_view or profile != LOCOMOTION)):
            gates[k] = ("skip", {})
    verdicts = [v for v, _ in gates.values()]
    overall = "fail" if "fail" in verdicts else ("warn" if "warn" in verdicts else "pass")
    return {"overall": overall, "gates": {k: {"verdict": v, **d} for k, (v, d) in gates.items()}, "order": order}
