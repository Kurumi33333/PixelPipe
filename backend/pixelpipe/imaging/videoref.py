"""Motion reference from a generated walk video (Google Flow etc.).

A video of the character walking in place on a flat background is split into frames; the walk period is found from the
self-similarity of the (colour) silhouette, one cycle is sampled at `n` even phases starting where the loop closes best, the
background is keyed out and the frames are laid out like the output grid (magenta background). That grid is the motion
reference handed to the image model; it is also directly convertible into a candidate (`direct`).
"""
from __future__ import annotations

from pathlib import Path

import numpy as np
from PIL import Image

MAGENTA = (255, 0, 255)
MAX_FRAMES = 900


def read_frames(video: Path, max_frames: int = MAX_FRAMES) -> tuple[list[np.ndarray], float]:
    import cv2

    cap = cv2.VideoCapture(str(video))
    if not cap.isOpened():
        raise ValueError(f"cannot open video: {video}")
    fps = cap.get(cv2.CAP_PROP_FPS) or 24.0
    out = []
    while len(out) < max_frames:
        ok, f = cap.read()
        if not ok:
            break
        out.append(cv2.cvtColor(f, cv2.COLOR_BGR2RGB))
    cap.release()
    if len(out) < 12:
        raise ValueError("video too short (need at least 12 frames)")
    return out, float(fps)


def background(frames: list[np.ndarray]) -> tuple[np.ndarray, float]:
    """Flat background colour (median of a thin border over several frames) and a keying threshold."""
    px = []
    for f in frames[:: max(1, len(frames) // 8)]:
        b = 6
        px.append(np.concatenate([f[:b].reshape(-1, 3), f[-b:].reshape(-1, 3), f[:, :b].reshape(-1, 3), f[:, -b:].reshape(-1, 3)]))
    px = np.concatenate(px).astype(float)
    col = np.median(px, axis=0)
    spread = float(np.abs(px - col).sum(1).mean())
    return col, max(70.0, 5.0 * spread)


def foreground(f: np.ndarray, bg: np.ndarray, thr: float) -> np.ndarray:
    import cv2

    m = (np.abs(f.astype(float) - bg).sum(2) > thr).astype(np.uint8)
    m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    n, lab, stats, _ = cv2.connectedComponentsWithStats(m)
    if n > 2:   # keep the big blobs only (the figure, plus a hand or foot that is not connected), drop speckle
        keep = [i for i in range(1, n) if stats[i, cv2.CC_STAT_AREA] > 0.02 * stats[1:, cv2.CC_STAT_AREA].max()]
        m = np.isin(lab, keep).astype(np.uint8)
    return m.astype(bool)


def _box(m: np.ndarray):
    ys, xs = np.nonzero(m)
    return xs.min(), ys.min(), xs.max(), ys.max()


def find_period(frames, masks, boxes, fps: float) -> tuple[float, list]:
    import cv2

    hm = float(np.median([b[3] - b[1] for b in boxes]))
    feats = []
    for f, m, (x0, y0, x1, y1) in zip(frames, masks, boxes):
        top = m[y0: y0 + max(2, int(hm * 0.3))]
        cx = int(np.median(np.nonzero(top)[1])) if top.any() else (x0 + x1) // 2
        hw = int(hm * 0.5)
        pad = np.zeros((int(hm), 2 * hw, 3), np.uint8)
        ys0 = max(y1 - int(hm) + 1, 0)
        sub = f[ys0: y1 + 1, max(cx - hw, 0): cx + hw] * m[ys0: y1 + 1, max(cx - hw, 0): cx + hw, None]
        pad[int(hm) - sub.shape[0]:, : sub.shape[1]] = sub
        feats.append(cv2.resize(pad, (40, 80), interpolation=cv2.INTER_AREA).astype(np.float32))
    n = len(feats)
    lo, hi = max(6, int(fps * 0.35)), min(int(fps * 2.2), n // 2)
    if hi <= lo:
        raise ValueError("video too short for one walk cycle")
    d = {lag: float(np.mean([np.abs(feats[i] - feats[i + lag]).mean() for i in range(0, n - lag)])) for lag in range(lo, hi + 1)}
    best = min(d, key=d.get)
    # a half cycle also looks alike for a silhouette; the colour-coded / asymmetric figure makes the full cycle clearly better, but
    # when the double lag is about as good, prefer the shorter one only if it is not a half cycle of a bigger well-matching one
    p = float(best)
    if best - 1 in d and best + 1 in d:   # parabolic refinement
        a, b, c = d[best - 1], d[best], d[best + 1]
        den = a - 2 * b + c
        if den > 1e-9:
            p = best + 0.5 * (a - c) / den
    return p, feats


def extract_reference(video: Path, n: int = 8, canvas=(1536, 1024), cols: int = 4, rows: int = 2, char_frac: float = 0.5,
                      bottom_margin: float = 0.08) -> tuple[Image.Image, dict]:
    import cv2

    frames, fps = read_frames(video)
    bg, thr = background(frames)
    masks, boxes = [], []
    for f in frames:
        m = foreground(f, bg, thr)
        if not m.any():
            m[0, 0] = True
        masks.append(m)
        boxes.append(_box(m))
    period, feats = find_period(frames, masks, boxes, fps)
    N = len(frames)
    span = int(np.ceil(period))
    best, t0 = None, 0
    for t in range(0, max(1, N - span - 1)):
        s = sum(float(np.abs(feats[int(round(t + k * period / n))] - feats[min(int(round(t + k * period / n + period)), N - 1)]).mean())
                for k in range(n))
        if best is None or s < best:
            best, t0 = s, t
    idx = [min(int(round(t0 + k * period / n)), N - 1) for k in range(n)]

    hm = float(np.median([boxes[i][3] - boxes[i][1] for i in idx]))
    cw, ch = canvas[0] // cols, canvas[1] // rows
    scale = ch * char_frac / hm
    sheet = np.zeros((canvas[1], canvas[0], 3), np.uint8)
    sheet[:] = MAGENTA
    for k, i in enumerate(idx):
        f, m = frames[i], masks[i]
        x0, y0, x1, y1 = boxes[i]
        top = m[y0: y0 + max(2, int(hm * 0.3))]
        cx = int(np.median(np.nonzero(top)[1])) if top.any() else (x0 + x1) // 2
        sw, sh = int(cw / scale), int(hm)
        xa, ya = cx - sw // 2, y1 - sh + 1
        pad = max(0, -xa, -ya, xa + sw - f.shape[1])
        fp = cv2.copyMakeBorder(f, pad, pad, pad, pad, cv2.BORDER_REPLICATE)
        mp = cv2.copyMakeBorder(m.astype(np.uint8), pad, pad, pad, pad, cv2.BORDER_CONSTANT, value=0)
        crop = fp[ya + pad: ya + pad + sh, xa + pad: xa + pad + sw]
        mc = mp[ya + pad: ya + pad + sh, xa + pad: xa + pad + sw]
        tw, th = cw, int(sh * scale)
        crop = cv2.resize(crop, (tw, th), interpolation=cv2.INTER_AREA)
        mc = cv2.resize(mc.astype(np.float32), (tw, th), interpolation=cv2.INTER_AREA) > 0.5
        cell = np.zeros((ch, cw, 3), np.uint8)
        cell[:] = MAGENTA
        oy = ch - int(ch * bottom_margin) - th
        oy = max(oy, 0)
        reg = cell[oy: oy + th, :]
        reg[mc[: reg.shape[0]]] = crop[: reg.shape[0]][mc[: reg.shape[0]]]
        r, c = divmod(k, cols)
        sheet[r * ch:(r + 1) * ch, c * cw:(c + 1) * cw] = cell
    seam = float(np.mean([np.abs(feats[i] - feats[min(int(round(i + period)), N - 1)]).mean() for i in idx]))
    info = {"period": round(period, 2), "fps": round(fps, 2), "start": int(t0), "frames": idx, "n_video_frames": N, "seam": round(seam, 1),
            "background": [int(x) for x in bg]}
    return Image.fromarray(sheet, "RGB"), info


# --- first frame for the video model -----------------------------------------------------------------------
FLOW_BG = (255, 160, 210)
VIEW_INDEX = {"s": 0, "e": 2, "w": 2, "n": 3}   # design sheet: front, three-quarter, left side (faces left), back


def character_first_frame(sheet_path: Path, direction: str, chroma: tuple[int, int, int] | None = None, size=(1280, 720),
                          height_frac: float = 0.72) -> Image.Image:
    """The character's own design sheet cut down to one view on a flat pink background: the first frame handed to the video model.

    The background is whatever flat colour the sheet has (corner colour), the views are the tall figures left to right (props,
    portrait and swatches are shorter and dropped): front, [three-quarter,] side, back. Sheets draw the side view facing left."""
    im = Image.open(sheet_path).convert("RGB")
    a = np.asarray(im).astype(int)
    h, w = a.shape[:2]
    corners = np.concatenate([a[:8, :8].reshape(-1, 3), a[:8, -8:].reshape(-1, 3), a[-8:, :8].reshape(-1, 3), a[-8:, -8:].reshape(-1, 3)])
    bg = np.median(corners, axis=0)
    fg = np.abs(a - bg).sum(2) > 70
    cols = fg.any(0)
    runs, start = [], None
    for x, v in enumerate(cols):
        if v and start is None:
            start = x
        if not v and start is not None:
            runs.append([start, x]); start = None
    if start is not None:
        runs.append([start, len(cols)])
    gap = max(4, w // 120)
    merged = []
    for r in runs:
        if merged and r[0] - merged[-1][1] < gap:
            merged[-1][1] = r[1]
        else:
            merged.append(r)

    def height(r):
        ys = np.nonzero(fg[:, r[0]:r[1]].any(1))[0]
        return (ys.max() - ys.min() + 1) if len(ys) else 0

    hs = [height(r) for r in merged]
    tall = [r for r, hh in zip(merged, hs) if hh >= 0.6 * max(hs, default=1) and r[1] - r[0] > w // 40]
    if len(tall) >= 2:
        i = {"s": 0, "n": len(tall) - 1, "e": 2 if len(tall) >= 4 else min(1, len(tall) - 1)}
        i["w"] = i["e"]
        x0, x1 = tall[i[direction]]
    else:
        q = w // 4
        j = VIEW_INDEX[direction]
        x0, x1 = j * q, (j + 1) * q
    sub = fg[:, x0:x1]
    ys = np.nonzero(sub.any(1))[0]
    y0, y1 = (ys.min(), ys.max() + 1) if len(ys) else (0, h)
    xs = np.nonzero(sub.any(0))[0]
    xa, xb = (x0 + xs.min(), x0 + xs.max() + 1) if len(xs) else (x0, x1)
    view = im.crop((xa, y0, xb, y1)).convert("RGBA")
    view.putalpha(Image.fromarray((fg[y0:y1, xa:xb] * 255).astype(np.uint8), "L"))
    if direction == "e":
        view = view.transpose(Image.FLIP_LEFT_RIGHT)
    th = int(size[1] * height_frac)
    tw = max(1, int(view.width * th / view.height))
    view = view.resize((tw, th), Image.NEAREST)
    out = Image.new("RGBA", size, FLOW_BG + (255,))
    out.alpha_composite(view, ((size[0] - tw) // 2, size[1] - th - int(size[1] * 0.1)))
    return out.convert("RGB")
