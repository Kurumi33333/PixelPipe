"""Generated sheet -> native-resolution pixel frames.

Ported from spikes/02-slice-pixelize/process_v2.py (v3, handbook §7). Steps:
key out the chroma background, detect one sprite per cell, fit ONE shared square
pseudo-pixel grid for all frames (period shared, phase per frame), collapse each
block to one pixel, quantize with a shared merged palette, despeckle, then align
on head centre + feet and pad (never scale) into the asset class cell.
"""
from __future__ import annotations

from dataclasses import dataclass, field

import numpy as np
from PIL import Image

from .finish import finish_frames, frames_palette

CHARACTER_ROWS = 48


# --- background ----------------------------------------------------------------
def chroma_mask(rgb: np.ndarray, key: tuple[int, int, int]) -> np.ndarray:
    """True where the pixel is background. Magenta uses the hue rule validated in
    the spikes (robust to the model's noisy, slightly drifting magenta)."""
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    if key == (255, 0, 255):
        return (r - g > 90) & (b - g > 90) & (np.abs(r - b) < 70)
    if key == (255, 255, 255):
        import cv2

        white = (rgb.min(axis=2) >= 245).astype(np.uint8)
        # Flood the white margin from a one-pixel border, keeping enclosed white clothing and highlights.
        outer = np.pad(white, 1, constant_values=1)
        cv2.floodFill(outer, None, (0, 0), 2)
        return outer[1:-1, 1:-1] == 2
    return np.abs(rgb - np.array(key)).sum(axis=2) < 140


# --- sprite detection --------------------------------------------------------------
def _runs(mask_1d: np.ndarray, min_len: int) -> list[tuple[int, int]]:
    spans, start = [], None
    for i, v in enumerate(np.append(mask_1d, False)):
        if v and start is None:
            start = i
        elif not v and start is not None:
            if i - start >= min_len:
                spans.append((start, i))
            start = None
    return spans


def detect_sprites(fg: np.ndarray) -> list[tuple[int, int, int, int]]:
    """Bounding boxes (x0, y0, x1, y1) in reading order via row/column projections."""
    h, w = fg.shape
    boxes = []
    for y0, y1 in _runs(fg.sum(axis=1) > 2, min_len=h // 20):
        band = fg[y0:y1]
        for x0, x1 in _runs(band.sum(axis=0) > 2, min_len=w // 40):
            ys = np.where(band[:, x0:x1].any(axis=1))[0]
            boxes.append((x0, y0 + ys[0], x1, y0 + ys[-1] + 1))
    return boxes


# --- shared pseudo-pixel grid ---------------------------------------------------------
def edge_profiles(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    ex = np.abs(np.diff(rgb, axis=1)).sum(axis=2).sum(axis=0).astype(float)
    ey = np.abs(np.diff(rgb, axis=0)).sum(axis=2).sum(axis=1).astype(float)
    return ex, ey


def _cut_score(energy: np.ndarray, period: float, phase: float) -> float:
    # Mean (not sum) energy at the cuts, so extra cuts are never free (§7.2 pitfall 2).
    cuts = np.arange(phase, len(energy) - 1, period).astype(int)
    return energy[cuts].mean() / energy.mean()


def best_phase(energy: np.ndarray, period: float, step: float = 0.05) -> tuple[float, float]:
    phases = np.arange(0, period, step)
    scores = [_cut_score(energy, period, ph) for ph in phases]
    k = int(np.argmax(scores))
    return float(phases[k]), float(scores[k])


def fit_period(profiles: list[np.ndarray], lo=3.0, hi=12.0, step=0.01) -> float:
    """One period shared by all frames: coarse search, then refine around the best."""
    def score(p):
        return np.mean([best_phase(e, p, 0.1)[1] for e in profiles])

    coarse = np.arange(lo, hi, min(0.05, (hi - lo) / 10))
    best = float(coarse[int(np.argmax([score(p) for p in coarse]))])
    if hi - lo < 1.0:  # narrow refinement window: no harmonic check needed
        return best
    # Multiples of the true period hit only true edges too, so they score about as well;
    # prefer the smallest divisor that still scores close to the best (else we'd halve
    # the resolution).
    best_score = score(best)
    for k in (3, 2):
        cand = best / k
        # 0.85 (was 0.9): clean, high-contrast art scores the true period only ~0.9x of its
        # double, so 0.9 sat right on the edge (measured on benchmark, fz2 and synthetic sheets)
        # A divisor can land a few ulps below lo (for example 8.999999... / 3).
        if cand >= lo - 1e-9 and score(cand) >= 0.85 * best_score:
            best = cand
            break
    fine = np.arange(max(lo, best - 0.1), best + 0.1, step)
    return float(fine[int(np.argmax([score(p) for p in fine]))])


def native_sprite(rgb: np.ndarray, fg: np.ndarray, px: float, py: float, core: float = 0.6, snap: bool = False):
    """Collapse each block of a uniform px*py grid (phase fitted per frame) to one pixel. `snap`: a coarse low-res picture is only roughly on its grid
    (a model draws an eye or a mouth a third of a block off), so each block reads the quietest window within +-1/3 block of its nominal place."""
    ex, ey = edge_profiles(rgb)
    phx, _ = best_phase(ex, px)
    phy, _ = best_phase(ey, py)
    xs = np.arange(phx + 1 - px, rgb.shape[1] + px, px)
    ys = np.arange(phy + 1 - py, rgb.shape[0] + py, py)
    H, W = len(ys) - 1, len(xs) - 1
    out = np.zeros((H, W, 3), dtype=np.uint8)
    alpha = np.zeros((H, W), dtype=bool)
    m = (1 - core) / 2
    for j in range(H):
        y0, y1 = ys[j], ys[j + 1]
        Y0, Y1 = max(int(round(y0)), 0), min(int(round(y1)), rgb.shape[0])
        if Y1 <= Y0:
            continue
        iy0 = max(int(round(y0 + (y1 - y0) * m)), 0)
        iy1 = min(int(round(y1 - (y1 - y0) * m)), rgb.shape[0])
        for i in range(W):
            x0, x1 = xs[i], xs[i + 1]
            X0, X1 = max(int(round(x0)), 0), min(int(round(x1)), rgb.shape[1])
            if X1 <= X0:
                continue
            blk = fg[Y0:Y1, X0:X1]
            if blk.mean() < 0.5:
                continue
            alpha[j, i] = True
            ix0 = max(int(round(x0 + (x1 - x0) * m)), 0)
            ix1 = min(int(round(x1 - (x1 - x0) * m)), rgb.shape[1])
            sel = (slice(iy0, max(iy1, iy0 + 1)), slice(ix0, max(ix1, ix0 + 1)))
            core_px = rgb[sel][fg[sel]]
            if snap and len(core_px):
                cx, cy, hw, hh = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) * core / 2, (y1 - y0) * core / 2
                best = float(core_px.var(axis=0).sum())
                for dx in np.linspace(-(x1 - x0) / 3, (x1 - x0) / 3, 5):
                    for dy in np.linspace(-(y1 - y0) / 3, (y1 - y0) / 3, 5):
                        sx0, sx1, sy0, sy1 = int(round(cx + dx - hw)), int(round(cx + dx + hw)), int(round(cy + dy - hh)), int(round(cy + dy + hh))
                        if sx0 < 0 or sy0 < 0 or sx1 > rgb.shape[1] or sy1 > rgb.shape[0] or sx1 <= sx0 or sy1 <= sy0:
                            continue
                        w = rgb[sy0:sy1, sx0:sx1][fg[sy0:sy1, sx0:sx1]]
                        if len(w) >= 0.8 * (sx1 - sx0) * (sy1 - sy0) and (v := float(w.var(axis=0).sum())) < best:
                            best, core_px = v, w
            if not len(core_px):
                core_px = rgb[Y0:Y1, X0:X1][blk]
            out[j, i] = np.median(core_px, axis=0)
    ys_, xs_ = np.nonzero(alpha)
    if not len(ys_):
        return out, alpha
    crop = (slice(ys_.min(), ys_.max() + 1), slice(xs_.min(), xs_.max() + 1))
    return out[crop], alpha[crop]


def equalize_heights(natives: list[tuple[np.ndarray, np.ndarray]], dead_zone: float = 0.015, target: float | None = None):
    """Every frame is drawn on its own, so the character's size drifts from cell to cell (a few % is common). Resample each native
    sprite whose height is off the median by more than `dead_zone` to the edge of that band (nearest neighbour: pixels stay hard).
    A small bob is real motion and stays untouched. Returns the sprites and the scale applied to each."""
    hs = np.array([a.shape[0] for _, a in natives], float)
    med = float(target) if target else float(np.median(hs))
    out, scales = [], []
    for (col, a), h in zip(natives, hs):
        dev = h / med - 1
        if abs(dev) <= dead_zone:
            out.append((col, a)); scales.append(1.0); continue
        target = med * (1 + np.sign(dev) * dead_zone)
        f = target / h
        out.append(_resample(col, a, f)); scales.append(round(float(f), 3))
    return out, scales


def _resample(col: np.ndarray, a: np.ndarray, f: float) -> tuple[np.ndarray, np.ndarray]:
    """Nearest-neighbour rescale of one native sprite (colours and mask): pixels stay hard."""
    h, w = a.shape
    nh, nw = max(1, int(round(h * f))), max(1, int(round(w * f)))
    yi = np.minimum((np.arange(nh) / f).astype(int), h - 1)
    xi = np.minimum((np.arange(nw) / f).astype(int), w - 1)
    return col[yi][:, xi], a[yi][:, xi]


# --- palette -------------------------------------------------------------------------
def oklab(rgb: np.ndarray) -> np.ndarray:
    """sRGB (0-255, any leading shape) -> OKLab. Distances here follow what the eye sees, unlike weighted RGB (which treats
    twelve near-identical darks as twelve colours worth keeping)."""
    c = np.asarray(rgb, float) / 255.0
    lin = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    r, g, b = lin[..., 0], lin[..., 1], lin[..., 2]
    l = np.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
    m = np.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
    s = np.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
    return np.stack([0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                     1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                     0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s], -1)


def snap_to_palette(col: np.ndarray, palette: np.ndarray) -> np.ndarray:
    """Index of the perceptually nearest palette colour for every pixel of `col` (H, W, 3)."""
    pl = oklab(palette)
    return ((oklab(col)[..., None, :] - pl[None, None]) ** 2).sum(-1).argmin(-1)


def build_palette(pixels: np.ndarray, target: int, seed_colors: int = 128) -> np.ndarray:
    """Over-quantize, then merge the closest pair (population-weighted) until `target`
    colours remain, so rare but distinct colours survive (§7.2 pitfall 3)."""
    img = Image.fromarray(pixels.reshape(1, -1, 3).astype(np.uint8))
    q = img.quantize(colors=seed_colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    pal = np.array(q.getpalette()[: seed_colors * 3]).reshape(-1, 3).astype(float)
    # Pillow only returns the colours actually used (fewer than seed_colors for clean art).
    counts = np.bincount(np.asarray(q).ravel(), minlength=len(pal))[: len(pal)].astype(float)
    keep = counts > 0
    pal, counts = pal[keep], counts[keep]
    lab = oklab(pal)
    while len(pal) > target:
        d = ((lab[:, None] - lab[None]) ** 2).sum(-1)
        np.fill_diagonal(d, np.inf)
        i, j = np.unravel_index(d.argmin(), d.shape)
        tot = counts[i] + counts[j]
        pal[i] = (pal[i] * counts[i] + pal[j] * counts[j]) / tot
        lab[i] = oklab(pal[i])
        counts[i] = tot
        pal, counts, lab = np.delete(pal, j, 0), np.delete(counts, j), np.delete(lab, j, 0)
    return pal.round().astype(int)


def despeckle(idx: np.ndarray, alpha: np.ndarray) -> np.ndarray:
    out = idx.copy()
    H, W = idx.shape
    for y in range(1, H - 1):
        for x in range(1, W - 1):
            if not alpha[y, x]:
                continue
            nb = [(y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)]
            if not all(alpha[p] for p in nb):
                continue
            vals = [idx[p] for p in nb]
            if vals.count(vals[0]) == 4 and vals[0] != idx[y, x]:
                out[y, x] = vals[0]
    return out


# --- result ------------------------------------------------------------------------
@dataclass
class Conversion:
    frames: list[np.ndarray]             # RGBA uint8, generation order, all the same cell size
    cell: tuple[int, int]                # (w, h)
    block_px: tuple[float, float]
    native_sizes: list[tuple[int, int]]  # (w, h) per frame before padding
    palette: np.ndarray
    boxes: list[tuple[int, int, int, int]]
    fits_class_cell: bool = True
    notes: list[str] = field(default_factory=list)
    native_pixels: np.ndarray | None = None   # (N, 3) sprite colours before palette snapping (identity gate)
    raw_heights: list[int] | None = None      # native height of every frame as drawn, before any evening out (frame audit)
    raw_height: float | None = None           # median native height as drawn, before the size was evened out to the character's own
    scaled_to: float | None = None            # the height the whole sheet was scaled to (the adopted view's)
    redraw: float | None = None               # loops: share of pixels still changing between frames after stabilising (G11, §79)


def mirror_half(frames: list[np.ndarray]) -> list[np.ndarray]:
    """Second half of a front / back walk = the first half flipped left-right (a step with the other foot is the mirror image of the
    first), each flipped frame re-centred on the head column of its source. Guarantees a complete, symmetric step and no size drift
    between the halves."""
    n = len(frames)
    half = n // 2
    out = list(frames)
    for i in range(half):
        src = frames[i]
        flip = src[:, ::-1].copy()
        cx_src = _head_cx(src[..., 3] > 127)
        cx_flip = _head_cx(flip[..., 3] > 127)
        dx = int(round(cx_src - cx_flip))
        if dx:
            flip = np.roll(flip, dx, axis=1)
            if dx > 0:
                flip[:, :dx] = 0
            else:
                flip[:, dx:] = 0
        out[i + half] = flip
    return out


def _head_cx(a: np.ndarray) -> float:
    top = a[: max(1, int(a.shape[0] * 0.3))]
    cols = np.nonzero(top)[1]
    if not cols.size:   # no head pixels in the top band (empty or very short frame): fall back to the whole sprite, then the middle
        cols = np.nonzero(a)[1]
    return float(cols.mean()) if cols.size else a.shape[1] / 2


def motion_center_x(mask: np.ndarray) -> float:
    """Register the upper body without letting a head turn or arm swing set its position alone."""
    height = mask.shape[0]
    start = int(height * 0.38)
    end = max(start + 1, int(height * 0.58))
    cols = np.nonzero(mask[start:end])[1]
    head = _head_cx(mask)
    return (head + float(cols.mean())) / 2 if cols.size else head


def convert_sheet(
    sheet: Image.Image,
    key: tuple[int, int, int],
    expected_frames: int,
    colors: int = 32,
    class_cell: tuple[int, int] | None = None,
    single: bool = False,
    palette: np.ndarray | None = None,
    equalize: bool = False,
    target_height: float | None = None,
    fit_height: float | None = None,
    scale_to: float | None = None,
    rows: int | None = CHARACTER_ROWS,
    min_block: float | None = None,
    max_block: float | None = None,
    motion_layout: tuple[int, int] | None = None,
    min_native_height: float | None = None,
    square_x: bool = False,
) -> Conversion:
    """`palette` locks the colours: every pixel snaps to the character's identity palette (taken from its anchor clip)
    instead of a palette built from this sheet, so hue drift between draws cannot reach the frames."""
    rgb = np.asarray(sheet.convert("RGB")).astype(int)
    fg = ~chroma_mask(rgb, key)
    if single:  # one object that may have gaps (foliage, windows): bounding box of everything that is not background
        row_ids, cols = np.where(fg.sum(axis=1) > 2)[0], np.where(fg.sum(axis=0) > 2)[0]
        boxes = [(int(cols[0]), int(row_ids[0]), int(cols[-1]) + 1, int(row_ids[-1]) + 1)] if len(row_ids) and len(cols) else []
    else:
        boxes = detect_sprites(fg)
    if len(boxes) != expected_frames:
        raise ValueError(f"expected {expected_frames} sprites, detected {len(boxes)}")

    pad = 4
    slices = [(slice(max(y0 - pad, 0), y1 + pad), slice(max(x0 - pad, 0), x1 + pad)) for x0, y0, x1, y1 in boxes]
    profs = [edge_profiles(rgb[s]) for s in slices]
    # Pseudo-pixels are square: fit ONE period on both axes' profiles (robust against
    # one axis locking onto a multiple), then refine each axis within +-3%.
    # `min_block`: a class drawn on a very coarse grid (chunky low-res sprites, blocks well over 12 px) says so, or the search would settle on
    # half of the real period (every edge of a 20 px grid also lies on a 10 px grid) and read the figure at twice its true size.
    lo = min_block or (2.0 if single else 3.0)
    profiles = [p[0] for p in profs] + [p[1] for p in profs]
    med_h = float(np.median([y1 - y0 for _, y0, _, y1 in boxes]))
    hi = (max_block or lo * 2) if min_block else (max(12.0, med_h / 24.0) if (square_x or min_native_height) else 12.0)
    if min_native_height:
        hi = min(hi, max(lo + 0.5, med_h / min_native_height))
    notes: list[str] = []
    if square_x:
        px = fit_period([p[0] for p in profs], lo=lo, hi=hi, step=0.005)
        py = px
        snap = False
        notes.append("square x-locked pixel grid")
    else:
        joint = fit_period(profiles, lo=lo, hi=hi)
        if min_native_height:
            max_period = max(2.1, med_h / min_native_height)
            if joint > max_period:
                coarse = joint
                joint = fit_period(profiles, lo=2.0, hi=max_period)
                notes.append(f"rejected coarse motion grid: {coarse:.2f} -> {joint:.2f} px before resizing")
        px = fit_period([p[0] for p in profs], lo=joint * 0.97, hi=joint * 1.03, step=0.005)
        py = fit_period([p[1] for p in profs], lo=joint * 0.97, hi=joint * 1.03, step=0.005)
        snap = bool(min_block)
    natives = [native_sprite(rgb[s], fg[s], px, py, snap=snap) for s in slices]
    raw_height = None
    raw_heights = [int(a.shape[0]) for _, a in natives]
    grid_px, grid_py = px, py

    if scale_to:   # the whole sheet, one factor: the character stands as tall as its adopted view (§74, §78)
        raw_height = float(np.median(raw_heights))
        f = scale_to / raw_height
        if class_cell:   # taller than the cell holds (or wider): the whole picture comes back proportionally instead of overflowing
            raw_w = float(np.median([a.shape[1] for _, a in natives]))
            fit = min((class_cell[0] - 2) / raw_w, (class_cell[1] - 2) / raw_height)
            if f > fit:
                f = fit
                notes.append(f"scaled back to fit the {class_cell[0]}x{class_cell[1]} cell")
        regrid_dead_zone = 0.04 if (square_x and not single) else 0.01
        if abs(f - 1) > regrid_dead_zone:
            # sample the drawing again on a grid 1/f as wide instead of stretching the collapsed sprite: nearest-neighbour by a
            # non-integer factor doubles every few rows and columns (§79)
            grid_px, grid_py = px / f, py / f
            natives = [native_sprite(rgb[s], fg[s], grid_px, grid_py, snap=snap) for s in slices]
            notes.append(f"resampled to the view's height {scale_to:g} (grid x{1 / f:.3f})")
        target_height = target_height or scale_to
        if single:   # a still view (§341): re-gridded to the game height, but not judged as a scaled animation
            scale_to = None
    elif rows is not None and rows > 0 and not single:
        raw_height = float(np.median(raw_heights))
        if raw_height > rows * 1.7:   # up to ~81 rows is left alone: small characters are not shrunk further
            f = rows / raw_height
            grid_px, grid_py = px / f, py / f
            natives = [native_sprite(rgb[s], fg[s], grid_px, grid_py, snap=snap) for s in slices]
            notes.append(f"coarse grid to {rows} rows (grid x{1 / f:.3f})")
    if equalize and not single and not motion_layout:
        raw_height = raw_height or float(np.median([a.shape[0] for _, a in natives]))
        natives, scales = equalize_heights(natives, target=target_height)
        if any(x != 1.0 for x in scales):
            notes.append("size drift evened out, per-frame scale " + ", ".join(f"{x:g}" for x in scales))

    if fit_height:   # a still that must stand as tall as its siblings (the four views of one character)
        # A still drawn on a coarse grid: a nearest-neighbour rescale by a few % doubles / drops whole rows and columns of its big blocks, and
        # that is what breaks the symmetry of eyes and shoulders. Better 2-3 rows taller or shorter than its siblings than a lopsided face.
        natives, scales = equalize_heights(natives, dead_zone=0.12 if (single and min_block) else 0.005, target=fit_height)
        if any(x != 1.0 for x in scales):
            notes.append(f"height matched to the character's other views, scale {scales[0]:g}")
    native_pixels = np.concatenate([c[a] for c, a in natives])
    locked = np.asarray(palette, int) if palette is not None and len(palette) else None
    palette = locked if locked is not None else build_palette(native_pixels, colors)
    snapped = []
    for col, a in natives:
        # Preserve 1px pixel-art details (eye highlights, buttons, earrings) rather than despeckling them away.
        idx = snap_to_palette(col, palette)
        snapped.append((palette[idx].astype(np.uint8), a))

    anchor = motion_center_x if motion_layout else _head_cx
    hc = [anchor(a) for _, a in snapped]
    anchor_x = int(np.ceil(max(hc))) + 1
    offsets = [int(round(anchor_x - h)) for h in hc]
    need_w = max(o + a.shape[1] for o, (_, a) in zip(offsets, snapped)) + 1
    lift = [0] * len(snapped)
    if motion_layout:
        # Each row has its own position on the sheet. Retain the foot lift within the row.
        rows_in_sheet = motion_layout[1]
        sheet_height = rgb.shape[0]
        row_ids = [int((y0 + y1) * rows_in_sheet // (2 * sheet_height)) for _, y0, _, y1 in boxes]
        baselines: dict[int, int] = {}
        for row_id, (_, _, _, y1) in zip(row_ids, boxes):
            baselines[row_id] = max(baselines.get(row_id, 0), y1)
        lift = [round((baselines[row_id] - y1) / grid_py) for row_id, (_, _, _, y1) in zip(row_ids, boxes)]
        notes.append("motion registered at the upper body with a common ground line across sheet rows")
    need_h = max(a.shape[0] + dy for (_, a), dy in zip(snapped, lift)) + 1

    fits = True
    if class_cell:
        cw, ch = class_cell
        if need_w > cw or need_h > ch:
            fits = False
            notes.append(f"native {need_w}x{need_h} exceeds class cell {cw}x{ch}; kept own cell")
            cw, ch = need_w, need_h
        else:
            # Centre the shared body anchor as far as the full silhouettes allow.
            shift = max(1 - min(offsets), min(cw - need_w, cw // 2 - anchor_x))
            offsets = [o + shift for o in offsets]
    else:
        cw, ch = need_w, need_h

    frames = []
    for (col, a), ox, dy in zip(snapped, offsets, lift):
        rgba = np.zeros((ch, cw, 4), dtype=np.uint8)
        oy = ch - a.shape[0] - dy
        region = rgba[oy:oy + a.shape[0], ox:ox + a.shape[1]]
        region[a, :3] = col[a]
        region[a, 3] = 255
        frames.append(rgba)

    if rows is not None and not single:   # an animation gets the finish pass: one shared palette, no specks, one outline colour, hard alpha
        frames = finish_frames(frames, colors, palette=locked)
        palette = frames_palette(frames)
        notes.append(f"finish: {len(palette)} colours")

    return Conversion(
        frames=frames, cell=(cw, ch), block_px=(grid_px, grid_py),
        native_sizes=[(a.shape[1], a.shape[0]) for _, a in snapped],
        palette=palette, boxes=boxes, fits_class_cell=fits, notes=notes, native_pixels=native_pixels, raw_height=raw_height, raw_heights=raw_heights,
        scaled_to=scale_to if scale_to and not single else None,
    )


def convert_video_sheet(sheet: Image.Image, key: tuple[int, int, int], layout: tuple[int, int], colors: int = 32,
                        palette: np.ndarray | None = None, zoom: int = 4, pad: int = 12) -> Conversion:
    """A sheet made by `videojob.frames_to_sheet` already is real pixels (zoom x zoom blocks at a known offset in equal cells), registered
    to one another by `video_to_frames`. Read the blocks back directly and keep every sprite where the video put it: cropping each to its
    own box and aligning by head / feet (what `convert_sheet` does for drawn sheets) would put the jitter right back."""
    cols, rows = layout
    rgb = np.asarray(sheet.convert("RGB")).astype(int)
    fg_all = np.asarray(sheet.getchannel("A")) > 0 if sheet.mode == "RGBA" else ~chroma_mask(rgb, key)
    cw, ch = rgb.shape[1] // cols, rgb.shape[0] // rows
    w, h = (cw - 2 * pad) // zoom, (ch - 2 * pad) // zoom
    natives = []
    for i in range(cols * rows):
        x0, y0 = (i % cols) * cw + pad, (i // cols) * ch + pad
        c = rgb[y0 + zoom // 2:y0 + h * zoom:zoom, x0 + zoom // 2:x0 + w * zoom:zoom]
        a = fg_all[y0 + zoom // 2:y0 + h * zoom:zoom, x0 + zoom // 2:x0 + w * zoom:zoom]
        natives.append((c, a))
    boxes = []   # where each sprite sits on the sheet, for the gates that look at the drawn picture
    for i in range(cols * rows):
        sub = fg_all[(i // cols) * ch:(i // cols + 1) * ch, (i % cols) * cw:(i % cols + 1) * cw]
        r, c = np.nonzero(sub)
        ox, oy = (i % cols) * cw, (i // cols) * ch
        boxes.append((ox + int(c.min()), oy + int(r.min()), ox + int(c.max()) + 1, oy + int(r.max()) + 1) if len(r) else (ox, oy, ox + 1, oy + 1))
    union = np.any([a for _, a in natives], axis=0)
    ys, xs = np.nonzero(union)
    if not len(ys):
        raise ValueError("no figure in any frame")
    crop = (slice(ys.min(), ys.max() + 1), slice(xs.min(), xs.max() + 1))   # the same window for every frame
    natives = [(c[crop], a[crop]) for c, a in natives]
    native_pixels = np.concatenate([c[a] for c, a in natives])
    palette = np.asarray(palette, int) if palette is not None and len(palette) else build_palette(native_pixels, colors)
    frames = []
    for c, a in natives:
        rgba = np.zeros((*a.shape, 4), dtype=np.uint8)
        rgba[a, :3] = c[a]
        rgba[a, 3] = 255
        frames.append(rgba)
    hh, ww = frames[0].shape[:2]
    return Conversion(
        frames=frames, cell=(ww, hh), block_px=(float(zoom), float(zoom)),
        native_sizes=[(int(a.any(0).sum()), int(a.any(1).sum())) for _, a in natives],
        palette=palette, boxes=boxes, fits_class_cell=True, notes=["video frames kept in their common layout (no per-frame re-alignment)"],
        native_pixels=native_pixels, raw_height=float(hh), raw_heights=[hh] * len(frames), scaled_to=None,
    )


def shared_look(sheets: list[Image.Image], key: tuple[int, int, int], colors: int, scale_to: float | None = None,
                min_block: float | None = None, max_block: float | None = None, min_cell: tuple[int, int] | None = None,
                square_x: bool = False, min_native_height: float | None = None) -> dict:
    """What the cuts of one character's still views must share: ONE palette built from all of them together, and one height
    (the median native height, or `scale_to`: the game height the drawing is re-gridded to, whatever block size it was drawn at,
    §341). Each cut is first converted on its own, only to read its native pixels and size.
    With `min_cell`, also return a common canvas large enough to hold all cuts."""
    pix, hs = [], []
    cell = min_cell
    for s in sheets:
        c = convert_sheet(s, key, 1, colors, single=True, scale_to=scale_to, min_block=min_block, max_block=max_block,
                          min_native_height=min_native_height, square_x=square_x)
        pix.append(c.native_pixels)
        hs.append(c.native_sizes[0][1])
        if cell is not None:
            cell = (max(cell[0], c.cell[0]), max(cell[1], c.cell[1]))
    look = {"palette": build_palette(np.concatenate(pix), colors).tolist(), "height": float(scale_to or np.median(hs))}
    if cell is not None:
        look["cell"] = list(cell)
    return look


# --- rendering helpers -------------------------------------------------------------------
BG = (58, 64, 72, 255)


def sheet_image(frames: list[np.ndarray], order: list[int]) -> Image.Image:
    """8x1 atlas in playback order (order is 1-based)."""
    h, w = frames[0].shape[:2]
    out = Image.new("RGBA", (w * len(order), h))
    for i, k in enumerate(order):
        out.paste(Image.fromarray(frames[k - 1], "RGBA"), (i * w, 0))
    return out


def preview_gif(frames: list[np.ndarray], order: list[int], ms: int | list[int], path, zoom: int = 4) -> None:
    seq = []
    for k in order:
        f = Image.fromarray(frames[k - 1], "RGBA")
        c = Image.new("RGBA", f.size, BG)
        c.alpha_composite(f)
        seq.append(c.convert("RGB").resize((f.width * zoom, f.height * zoom), Image.NEAREST))
    seq[0].save(path, save_all=True, append_images=seq[1:], duration=ms, loop=0, disposal=2)
