"""Spike 2 v2: recover the native pixel grid instead of resampling.

AI "pixel art" is drawn on an irregular pseudo-pixel grid (~5px blocks here).
Resampling to a fixed size mixes neighbouring blocks -> noise. Instead we:
  1. key out magenta, detect 8 sprites
  2. per sprite, find block boundaries on x and y with a DP over edge energy
  3. take one colour per block (median of the block core) -> native-res sprite
  4. quantize all frames with one shared palette, remove lone stray pixels
  5. align on head centre + feet, pad into one cell size, export

Usage: python process_v2.py <sheet.png> [--colors 32] [--fps 8] [--out out_v2]
"""
import argparse
from pathlib import Path

import numpy as np
from PIL import Image

from process import detect_sprites, runs  # noqa: F401  (reuse spike-2 helpers)


def magenta_mask(rgb: np.ndarray) -> np.ndarray:
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    return (r - g > 90) & (b - g > 90) & (np.abs(r - b) < 70)


def grid_boundaries(energy: np.ndarray, period: float, gmin: int, gmax: int) -> list[int]:
    """Pick cut positions (between pixel i and i+1) maximizing edge energy,
    with gaps in [gmin, gmax] and a soft prior pulling gaps toward `period`."""
    n = len(energy)
    lam = energy.mean() * 0.15
    best = np.full(n, -np.inf)
    prev = np.full(n, -1)
    for i in range(min(gmax, n)):
        best[i] = energy[i]
    for i in range(n):
        if best[i] == -np.inf:
            continue
        for g in range(gmin, gmax + 1):
            j = i + g
            if j >= n:
                break
            score = best[i] + energy[j] - lam * (g - period) ** 2
            if score > best[j]:
                best[j], prev[j] = score, i
    end = int(np.argmax(best[max(0, n - gmax) :])) + max(0, n - gmax)
    cuts = []
    while end >= 0:
        cuts.append(end)
        end = prev[end]
    return sorted(cuts)


def estimate_period(energy: np.ndarray, lo=4.0, hi=7.0) -> float:
    """Autocorrelation peak of the edge profile within [lo, hi]."""
    e = energy - energy.mean()
    ac = np.correlate(e, e, mode="full")[len(e) - 1 :]
    lags = np.arange(len(ac))
    sel = (lags >= lo) & (lags <= hi)
    k = lags[sel][np.argmax(ac[sel])]
    # parabolic refinement
    if 1 <= k < len(ac) - 1:
        y0, y1, y2 = ac[k - 1], ac[k], ac[k + 1]
        denom = y0 - 2 * y1 + y2
        if denom != 0:
            return k + 0.5 * (y0 - y2) / denom
    return float(k)


def native_sprite(rgb: np.ndarray, fg: np.ndarray, core: float = 0.6):
    """Collapse each detected block to one pixel. Returns (rgb, alpha_bool, periods)."""
    ex = np.abs(np.diff(rgb, axis=1)).sum(axis=2).sum(axis=0).astype(float)
    ey = np.abs(np.diff(rgb, axis=0)).sum(axis=2).sum(axis=1).astype(float)
    px, py = estimate_period(ex), estimate_period(ey)
    cx = [-1] + grid_boundaries(ex, px, 3, 8) + [rgb.shape[1] - 1]
    cy = [-1] + grid_boundaries(ey, py, 3, 8) + [rgb.shape[0] - 1]
    cx, cy = sorted(set(cx)), sorted(set(cy))
    H, W = len(cy) - 1, len(cx) - 1
    out = np.zeros((H, W, 3), dtype=np.uint8)
    alpha = np.zeros((H, W), dtype=bool)
    m = (1 - core) / 2
    for j in range(H):
        y0, y1 = cy[j] + 1, cy[j + 1] + 1
        for i in range(W):
            x0, x1 = cx[i] + 1, cx[i + 1] + 1
            blk_fg = fg[y0:y1, x0:x1]
            if blk_fg.mean() < 0.5:
                continue
            alpha[j, i] = True
            iy0, iy1 = y0 + int((y1 - y0) * m), y1 - int((y1 - y0) * m)
            ix0, ix1 = x0 + int((x1 - x0) * m), x1 - int((x1 - x0) * m)
            core_px = rgb[iy0:max(iy1, iy0 + 1), ix0:max(ix1, ix0 + 1)][
                fg[iy0:max(iy1, iy0 + 1), ix0:max(ix1, ix0 + 1)]
            ]
            if not len(core_px):
                core_px = rgb[y0:y1, x0:x1][blk_fg]
            out[j, i] = np.median(core_px, axis=0)
    return out, alpha, (px, py)


def edge_profiles(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    ex = np.abs(np.diff(rgb, axis=1)).sum(axis=2).sum(axis=0).astype(float)
    ey = np.abs(np.diff(rgb, axis=0)).sum(axis=2).sum(axis=1).astype(float)
    return ex, ey


def cut_score(energy: np.ndarray, period: float, phase: float) -> float:
    """Mean edge energy at cuts phase + k*period. Using the mean (not the sum)
    means extra cuts are never free, so the grid can't be over-split."""
    cuts = np.arange(phase, len(energy) - 1, period).astype(int)
    return energy[cuts].mean() / energy.mean()


def best_phase(energy: np.ndarray, period: float, step: float = 0.05) -> tuple[float, float]:
    phases = np.arange(0, period, step)
    scores = [cut_score(energy, period, ph) for ph in phases]
    k = int(np.argmax(scores))
    return phases[k], scores[k]


def fit_period(profiles: list[np.ndarray], lo=4.6, hi=5.8, step=0.005) -> float:
    """One period shared by all frames: maximize the average best-phase score."""
    periods = np.arange(lo, hi, step)
    totals = [np.mean([best_phase(e, p, 0.1)[1] for e in profiles]) for p in periods]
    return float(periods[int(np.argmax(totals))])


def native_sprite_uniform(rgb: np.ndarray, fg: np.ndarray, px: float, py: float, core: float = 0.6):
    """Sample a uniform px*py grid (period fixed, only phase fitted per frame)."""
    ex, ey = edge_profiles(rgb)
    phx, _ = best_phase(ex, px)
    phy, _ = best_phase(ey, py)
    # cut at diff index c sits between pixel c and c+1 -> block starts at c+1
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
            blk_fg = fg[Y0:Y1, X0:X1]
            if blk_fg.mean() < 0.5:
                continue
            alpha[j, i] = True
            ix0 = max(int(round(x0 + (x1 - x0) * m)), 0)
            ix1 = min(int(round(x1 - (x1 - x0) * m)), rgb.shape[1])
            core_sel = (slice(iy0, max(iy1, iy0 + 1)), slice(ix0, max(ix1, ix0 + 1)))
            px_core = rgb[core_sel][fg[core_sel]]
            if not len(px_core):
                px_core = rgb[Y0:Y1, X0:X1][blk_fg]
            out[j, i] = np.median(px_core, axis=0)
    return out, alpha, (px, py)


def despeckle(idx: np.ndarray, alpha: np.ndarray) -> np.ndarray:
    """Replace an opaque pixel whose 4 neighbours all agree on another colour."""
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


def build_palette(pixels: np.ndarray, target: int, seed_colors: int = 128) -> np.ndarray:
    """Over-quantize, then greedily merge the closest pair (population-weighted)
    until `target` colours remain. Rare but distinct colours (a grey blade) survive,
    while near-duplicates (a dozen outline blacks) collapse."""
    img = Image.fromarray(pixels.reshape(1, -1, 3).astype(np.uint8))
    q = img.quantize(colors=seed_colors, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    pal = np.array(q.getpalette()[: seed_colors * 3]).reshape(-1, 3).astype(float)
    counts = np.bincount(np.asarray(q).ravel(), minlength=seed_colors).astype(float)
    keep = counts > 0
    pal, counts = pal[keep], counts[keep]
    # Perceptual-ish weights (redmean approximation).
    w = np.array([2.0, 4.0, 3.0])
    while len(pal) > target:
        d = (((pal[:, None] - pal[None]) ** 2) * w).sum(-1)
        np.fill_diagonal(d, np.inf)
        i, j = np.unravel_index(d.argmin(), d.shape)
        tot = counts[i] + counts[j]
        pal[i] = (pal[i] * counts[i] + pal[j] * counts[j]) / tot
        counts[i] = tot
        pal, counts = np.delete(pal, j, 0), np.delete(counts, j)
    return pal.round().astype(int)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("sheet", type=Path)
    ap.add_argument("--colors", type=int, default=32)
    ap.add_argument("--fps", type=int, default=8)
    ap.add_argument("--order", type=str, default="1,2,3,4,5,6,7,8")
    ap.add_argument("--grid", choices=["uniform", "dp"], default="uniform")
    ap.add_argument("--out", type=Path, default=Path(__file__).parent / "out_v2")
    args = ap.parse_args()

    rgb = np.asarray(Image.open(args.sheet).convert("RGB")).astype(int)
    fg = ~magenta_mask(rgb)
    boxes = detect_sprites(fg)
    assert len(boxes) == 8, f"expected 8 sprites, got {len(boxes)}"

    pad = 4
    slices = [
        (slice(max(y0 - pad, 0), y1 + pad), slice(max(x0 - pad, 0), x1 + pad))
        for x0, y0, x1, y1 in boxes
    ]
    if args.grid == "uniform":
        profs = [edge_profiles(rgb[sl]) for sl in slices]
        gpx = fit_period([p[0] for p in profs])
        gpy = fit_period([p[1] for p in profs])
        print(f"shared block size: {gpx:.3f} x {gpy:.3f} px")

    natives = []
    for n, sl in enumerate(slices, 1):
        if args.grid == "uniform":
            col, a, (px, py) = native_sprite_uniform(rgb[sl], fg[sl], gpx, gpy)
        else:
            col, a, (px, py) = native_sprite(rgb[sl], fg[sl])
        ys, xs = np.nonzero(a)
        col, a = col[ys.min() : ys.max() + 1, xs.min() : xs.max() + 1], a[ys.min() : ys.max() + 1, xs.min() : xs.max() + 1]
        natives.append((col, a))
        print(f"frame {n}: block ~{px:.2f}x{py:.2f}px -> native {a.shape[1]}x{a.shape[0]}")

    # Shared palette over every opaque native pixel of every frame.
    allpx = np.concatenate([c[a] for c, a in natives])
    palette = build_palette(allpx, args.colors)

    snapped = []
    for col, a in natives:
        d = ((col[..., None, :].astype(int) - palette[None, None]) ** 2).sum(-1)
        idx = despeckle(d.argmin(-1), a)
        snapped.append((palette[idx].astype(np.uint8), a))

    # Common cell: align head centre (top 30% rows) and feet (last row).
    def head_cx(a):
        top = a[: max(1, int(a.shape[0] * 0.3))]
        return np.nonzero(top)[1].mean()

    hc = [head_cx(a) for _, a in snapped]
    # Integer x offsets that put every head centre on the same column, then size the
    # cell to fit all of them (rounding first avoids off-by-one clipping).
    anchor_x = int(np.ceil(max(hc))) + 1
    offsets = [int(round(anchor_x - h)) for h in hc]
    cell_w = max(o + a.shape[1] for o, (_, a) in zip(offsets, snapped)) + 1
    cell_h = max(a.shape[0] for _, a in snapped) + 1
    print(f"cell {cell_w}x{cell_h}, palette {len(palette)} colors")

    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "frames").mkdir(exist_ok=True)
    frames = []
    for n, ((col, a), ox) in enumerate(zip(snapped, offsets), 1):
        rgba = np.zeros((cell_h, cell_w, 4), dtype=np.uint8)
        oy = cell_h - a.shape[0]
        rgba[oy : oy + a.shape[0], ox : ox + a.shape[1], :3][a] = col[a]
        rgba[oy : oy + a.shape[0], ox : ox + a.shape[1], 3][a] = 255
        img = Image.fromarray(rgba, "RGBA")
        img.save(args.out / "frames" / f"walk_s_{n:02d}.png")
        frames.append(img)

    # Frame-to-frame difference (opaque-pixel mismatch) to spot loop breaks.
    arrs = [np.asarray(f).astype(int) for f in frames]
    print("diff matrix (% pixels differing):")
    for i, ai in enumerate(arrs):
        row = [((ai != aj).any(-1)).mean() * 100 for aj in arrs]
        print("  " + " ".join(f"{v:5.1f}" for v in row))

    order = [int(k) - 1 for k in args.order.split(",")]
    seq = [frames[k] for k in order]
    sheet = Image.new("RGBA", (cell_w * len(seq), cell_h))
    for i, f in enumerate(seq):
        sheet.paste(f, (i * cell_w, 0))
    sheet.save(args.out / "walk_s_sheet.png")

    zoom, bg = 6, (58, 64, 72, 255)
    previews = []
    for f in seq:
        c = Image.new("RGBA", f.size, bg)
        c.alpha_composite(f)
        previews.append(c.convert("RGB").resize((cell_w * zoom, cell_h * zoom), Image.NEAREST))
    previews[0].save(
        args.out / "walk_s_preview.gif", save_all=True, append_images=previews[1:],
        duration=1000 // args.fps, loop=0, disposal=2,
    )
    sb = Image.new("RGBA", sheet.size, bg)
    sb.alpha_composite(sheet)
    sb.convert("RGB").resize((sheet.width * zoom, sheet.height * zoom), Image.NEAREST).save(
        args.out / "walk_s_sheet_x6.png"
    )
    print(f"wrote {args.out}")


if __name__ == "__main__":
    main()
