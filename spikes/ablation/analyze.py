"""Measure the ablation sheets: upper-body rigidity, leg compliance per frame vs the mocap skeleton, continuity, size.

    cd backend && .venv/Scripts/python ../spikes/ablation/analyze.py
"""
import sys, json
from pathlib import Path
import numpy as np
from PIL import Image
sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench
from pixelpipe.imaging.convert import convert_sheet
from pixelpipe.imaging.gait import gait_metrics
from pixelpipe.imaging.poseguide import skeleton

HERE = Path(__file__).resolve().parent
wb = get_workbench("echo")
cls = wb.p.cls(wb.character(wb.spec(269)["character_id"])["asset_class"])
SK = [skeleton(i, 8) for i in range(8)]
# expected stride width and mean foot position (forward = +x for the east view), in body-height units
EXP_W = np.array([max(s["toeL"][2], s["toeR"][2]) - min(s["ankleL"][2], s["ankleR"][2]) for s in SK])
EXP_C = np.array([(max(s["toeL"][2], s["toeR"][2]) + min(s["ankleL"][2], s["ankleR"][2])) / 2 - s["pelvis"][2] for s in SK])


def corr(a, b):
    a, b = a - a.mean(), b - b.mean()
    d = np.sqrt((a * a).sum() * (b * b).sum())
    return float((a * b).sum() / d) if d > 1e-9 else 0.0


def head_cx(m, top, hh):
    return float(np.median(np.nonzero(m[top: top + hh])[1]))


def analyse(raw: Path):
    sheet = Image.open(raw)
    conv = convert_sheet(sheet, wb.p.chroma_rgb(), 8, cls.get("palette_colors") or wb.p.art["palette_colors"],
                         tuple(cls["cell"]) if cls.get("cell") else None, equalize=True, target_height=105.5)
    fr = conv.frames
    ms = [f[..., 3] > 127 for f in fr]
    boxes = []
    W, Hh, C, UP = [], [], [], []
    for m in ms:
        ys, xs = np.nonzero(m)
        t, b = ys.min(), ys.max(); h = b - t + 1
        cx = head_cx(m, t, max(4, int(h * 0.26)))
        band = m[b - int(h * 0.20): b + 1]
        bx = np.nonzero(band)[1]
        W.append((bx.max() - bx.min() + 1) / h); C.append(((bx.max() + bx.min()) / 2 - cx) / h)
        # upper body: top 55% of the silhouette, centred on the head column
        up = m[t: t + int(h * 0.55)]
        sh = int(round(cx))
        UP.append((up, sh))
        Hh.append(h)
    # upper-body rigidity: IoU of each frame's upper silhouette (head-centred) against the median silhouette
    Wd = 120
    stack = []
    for up, sh in UP:
        canvas = np.zeros((int(np.median(Hh) * 0.55) + 4, Wd), bool)
        h_, w_ = up.shape
        for y in range(min(h_, canvas.shape[0])):
            xs = np.nonzero(up[y])[0]
            for x in xs:
                xx = x - sh + Wd // 2
                if 0 <= xx < Wd:
                    canvas[y, xx] = True
        stack.append(canvas)
    med = np.median(np.stack(stack).astype(float), axis=0) > 0.5
    ious = [float((s & med).sum() / max((s | med).sum(), 1)) for s in stack]
    W, C = np.array(W), np.array(C)
    gm = gait_metrics(fr, list(range(1, 9)), False)
    zw = (W - W.mean()) / max(W.std(), 1e-9); ze = (EXP_W - EXP_W.mean()) / EXP_W.std()
    dev = np.abs(zw - ze)
    return {"h": conv.raw_height, "up_iou_min": min(ious), "up_iou_mean": float(np.mean(ious)), "head_diff": gm["head_diff"],
            "r_width": corr(W, EXP_W), "r_center": corr(C, EXP_C), "bad_w": int((dev > 1.2).sum()), "amp_ratio": float(np.ptp(W) / np.ptp(EXP_W)),
            "max_step": gm["max_step"], "glitch": gm["glitch"], "area_dev": gm["area_dev"], "leg_amp": gm["leg_amp"], "frames": fr, "Warr": W, "Carr": C, "ious": np.array(ious)}


if __name__ == "__main__":
    rows = {}
    for d in sorted((HERE / "runs").glob("*_*")):
        raw = d / "raw_1.png"
        if not raw.exists():
            continue
        try:
            r = analyse(raw)
        except Exception as e:
            print(d.name, "ERR", e); continue
        cond = d.name.rsplit("_", 1)[0]
        rows.setdefault(cond, []).append((d.name, r))
    keys = ["h", "up_iou_min", "head_diff", "r_width", "r_center", "bad_w", "amp_ratio", "max_step", "glitch", "area_dev"]
    print("cond/run".ljust(18), *[k.rjust(10) for k in keys])
    for cond, lst in rows.items():
        for name, r in lst:
            print(name.ljust(18), *[f"{r[k]:10.3f}" for k in keys])
        print(("  MEAN " + cond).ljust(18), *[f"{np.mean([r[k] for _, r in lst]):10.3f}" for k in keys])
    # montage: one row per sheet
    allr = [(n, r) for lst in rows.values() for n, r in lst]
    if allr:
        H = max(f.shape[0] for _, r in allr for f in r["frames"]); Wd = max(f.shape[1] for _, r in allr for f in r["frames"])
        im = Image.new("RGBA", (8 * (Wd + 3), len(allr) * (H + 3)), (70, 70, 80, 255))
        for j, (_, r) in enumerate(allr):
            for i, f in enumerate(r["frames"]):
                im.alpha_composite(Image.fromarray(f, "RGBA"), (i * (Wd + 3) + (Wd - f.shape[1]) // 2, j * (H + 3) + H - f.shape[0]))
        im.save(HERE / "montage.png"); print("montage", im.size, [n for n, _ in allr])


def hand_series(frames):
    """Skin-coloured pixels (hands) in the torso band, relative to the head column, in sprite heights: (front-most x, rear-most x) per frame."""
    out = []
    for f in frames:
        m = f[..., 3] > 127
        ys, xs = np.nonzero(m); t, b = ys.min(), ys.max(); h = b - t + 1
        cx = np.median(np.nonzero(m[t: t + int(h * 0.26)])[1])
        rgb = f[..., :3].astype(int)
        skin = m & (rgb[..., 0] > 190) & (rgb[..., 1] > 110) & (rgb[..., 1] < 205) & (rgb[..., 2] > 60) & (rgb[..., 2] < 170) & ((rgb[..., 0] - rgb[..., 2]) > 60)
        band = np.zeros_like(skin); band[t + int(h * 0.36): t + int(h * 0.74)] = True
        yy, xx = np.nonzero(skin & band)
        if len(xx) == 0:
            out.append((np.nan, np.nan)); continue
        out.append(((xx.max() - cx) / h, (xx.min() - cx) / h))
    return np.array(out)


def expected_hands(n=8, amp=0.55):
    from pixelpipe.imaging.poseguide import swing_arms
    r = []
    for i in range(n):
        j = swing_arms(SK[i], i, n, amp)
        zs = [j["handL"][2] - j["pelvis"][2], j["handR"][2] - j["pelvis"][2]]
        r.append((max(zs), min(zs)))
    return np.array(r)


def arm_score(frames):
    h, e = hand_series(frames), expected_hands()
    ok = ~np.isnan(h).any(1)
    if ok.sum() < 5: return {"arm_r_front": 0.0, "arm_r_rear": 0.0, "arm_spread_ratio": 0.0}
    return {"arm_r_front": corr(h[ok, 0], e[ok, 0]), "arm_r_rear": corr(h[ok, 1], e[ok, 1]),
            "arm_spread_ratio": float(np.ptp(h[ok, 0] - h[ok, 1]) / max(np.ptp(e[:, 0] - e[:, 1]), 1e-9))}
