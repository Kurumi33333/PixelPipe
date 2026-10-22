"""Spike 2: slice a 4x2 generated sheet into 8 frames, key out magenta,
pixelize to 48x64 with a shared palette, and export frames / sheet / GIF.

Usage: python process.py <sheet.png> [--colors 24] [--out out]
"""
import argparse
from pathlib import Path

import numpy as np
from PIL import Image

CELL_W, CELL_H = 48, 64
MAGENTA = np.array([255, 0, 255])


def runs(mask_1d: np.ndarray, min_len: int) -> list[tuple[int, int]]:
    """[start, stop) spans where mask_1d is True, ignoring short spans."""
    spans, start = [], None
    for i, v in enumerate(np.append(mask_1d, False)):
        if v and start is None:
            start = i
        elif not v and start is not None:
            if i - start >= min_len:
                spans.append((start, i))
            start = None
    return spans


def key_magenta(rgb: np.ndarray, erode: int) -> np.ndarray:
    """Foreground mask: not magenta-ish, then eroded to drop pink fringe."""
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    # Magenta-ish = red and blue both clearly above green, and similar to each other.
    magenta = (r - g > 90) & (b - g > 90) & (np.abs(r - b) < 70)
    fg = ~magenta
    for _ in range(erode):
        shrunk = fg.copy()
        shrunk[1:, :] &= fg[:-1, :]
        shrunk[:-1, :] &= fg[1:, :]
        shrunk[:, 1:] &= fg[:, :-1]
        shrunk[:, :-1] &= fg[:, 1:]
        fg = shrunk
    return fg


def detect_sprites(fg: np.ndarray) -> list[tuple[int, int, int, int]]:
    """Bounding boxes (x0, y0, x1, y1) in reading order via row/column projections."""
    h, w = fg.shape
    boxes = []
    for y0, y1 in runs(fg.sum(axis=1) > 2, min_len=h // 20):
        band = fg[y0:y1]
        for x0, x1 in runs(band.sum(axis=0) > 2, min_len=w // 40):
            ys = np.where(band[:, x0:x1].any(axis=1))[0]
            boxes.append((x0, y0 + ys[0], x1, y0 + ys[-1] + 1))
    return boxes


def head_center_x(fg: np.ndarray, box) -> float:
    """X centroid of the top 30% of the sprite: head is steadier than cape/legs."""
    x0, y0, x1, y1 = box
    head = fg[y0 : y0 + int((y1 - y0) * 0.3), x0:x1]
    xs = np.nonzero(head)[1]
    return x0 + xs.mean()


def downscale_premultiplied(rgb: np.ndarray, alpha: np.ndarray, size) -> tuple:
    """Area-average resize where only foreground pixels contribute color."""
    a = alpha.astype(np.float32)
    pm = rgb.astype(np.float32) * a[..., None]
    pm_img = [Image.fromarray(pm[..., c]).resize(size, Image.BOX) for c in range(3)]
    a_small = np.asarray(Image.fromarray(a).resize(size, Image.BOX))
    pm_small = np.stack([np.asarray(i) for i in pm_img], axis=-1)
    with np.errstate(invalid="ignore", divide="ignore"):
        color = np.where(a_small[..., None] > 0, pm_small / a_small[..., None], 0)
    return np.clip(color, 0, 255).astype(np.uint8), a_small


def downscale_center(rgb: np.ndarray, alpha: np.ndarray, size, core: float = 0.5) -> tuple:
    """Per target pixel: alpha = fg coverage of its source block, color = median of
    fg pixels in the block's central `core` fraction (avoids blending neighbours)."""
    w, h = size
    sh, sw = alpha.shape
    color = np.zeros((h, w, 3), dtype=np.uint8)
    cover = np.zeros((h, w), dtype=np.float32)
    for ty in range(h):
        by0, by1 = ty * sh / h, (ty + 1) * sh / h
        for tx in range(w):
            bx0, bx1 = tx * sw / w, (tx + 1) * sw / w
            blk_a = alpha[int(by0) : int(np.ceil(by1)), int(bx0) : int(np.ceil(bx1))]
            cover[ty, tx] = blk_a.mean() if blk_a.size else 0
            m = (1 - core) / 2
            cy0, cy1 = int(by0 + (by1 - by0) * m), int(np.ceil(by1 - (by1 - by0) * m))
            cx0, cx1 = int(bx0 + (bx1 - bx0) * m), int(np.ceil(bx1 - (bx1 - bx0) * m))
            for sel in (
                (slice(cy0, cy1), slice(cx0, cx1)),
                (slice(int(by0), int(np.ceil(by1))), slice(int(bx0), int(np.ceil(bx1)))),
            ):
                px = rgb[sel][alpha[sel]]
                if len(px):
                    color[ty, tx] = np.median(px, axis=0)
                    break
    return color, cover


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("sheet", type=Path)
    ap.add_argument("--colors", type=int, default=24)
    ap.add_argument("--alpha-threshold", type=float, default=0.5)
    ap.add_argument("--erode", type=int, default=2)
    ap.add_argument("--fps", type=int, default=10)
    ap.add_argument("--resample", choices=["box", "center"], default="center")
    ap.add_argument("--out", type=Path, default=Path(__file__).parent / "out")
    args = ap.parse_args()

    rgb = np.asarray(Image.open(args.sheet).convert("RGB")).astype(int)
    fg = key_magenta(rgb, args.erode)
    boxes = detect_sprites(fg)
    print(f"sheet {rgb.shape[1]}x{rgb.shape[0]}, detected {len(boxes)} sprites")
    assert len(boxes) == 8, "expected 8 sprites"

    # One uniform scale for all frames: tallest sprite fills the cell minus 1px top margin.
    max_h = max(y1 - y0 for _, y0, _, y1 in boxes)
    scale = (CELL_H - 1) / max_h
    crop_w, crop_h = CELL_W / scale, CELL_H / scale
    print(f"max sprite h={max_h}px -> scale 1/{1 / scale:.2f}, crop {crop_w:.0f}x{crop_h:.0f}")

    small_frames = []
    for i, box in enumerate(boxes, 1):
        cx = head_center_x(fg, box)
        feet = box[3]
        # Pivot = bottom-center: feet land on the last row, head centered horizontally.
        left, bottom = cx - crop_w / 2, feet
        top = bottom - crop_h
        region = (int(round(left)), int(round(top)), int(round(left + crop_w)), int(round(bottom)))
        x0, y0, x1, y1 = region
        pad = np.zeros((y1 - y0, x1 - x0, 3), dtype=np.uint8)
        pad_a = np.zeros((y1 - y0, x1 - x0), dtype=bool)
        sx0, sy0 = max(x0, 0), max(y0, 0)
        sx1, sy1 = min(x1, rgb.shape[1]), min(y1, rgb.shape[0])
        pad[sy0 - y0 : sy1 - y0, sx0 - x0 : sx1 - x0] = rgb[sy0:sy1, sx0:sx1]
        pad_a[sy0 - y0 : sy1 - y0, sx0 - x0 : sx1 - x0] = fg[sy0:sy1, sx0:sx1]
        downscale = downscale_center if args.resample == "center" else downscale_premultiplied
        color, a_small = downscale(pad, pad_a, (CELL_W, CELL_H))
        small_frames.append((color, a_small >= args.alpha_threshold))
        print(f"  frame {i}: box={box} head_cx={cx:.0f}")

    # Shared palette: quantize all opaque pixels of all frames together.
    opaque = np.concatenate([c[m] for c, m in small_frames])
    strip = Image.fromarray(opaque.reshape(1, -1, 3))
    pal_img = strip.quantize(colors=args.colors, method=Image.Quantize.MAXCOVERAGE, dither=Image.Dither.NONE)
    palette = np.array(pal_img.getpalette()[: args.colors * 3]).reshape(-1, 3)
    print(f"shared palette: {len(palette)} colors")

    args.out.mkdir(parents=True, exist_ok=True)
    frames_dir = args.out / "frames"
    frames_dir.mkdir(exist_ok=True)
    rgba_frames = []
    for i, (color, mask) in enumerate(small_frames, 1):
        d = ((color[..., None, :].astype(int) - palette[None, None]) ** 2).sum(-1)
        snapped = palette[d.argmin(-1)].astype(np.uint8)
        rgba = np.dstack([snapped, (mask * 255).astype(np.uint8)])
        rgba[~mask, :3] = 0
        img = Image.fromarray(rgba, "RGBA")
        img.save(frames_dir / f"walk_s_{i:02d}.png")
        rgba_frames.append(img)

    # Unity-style export layout: 8x1 atlas, 384x64.
    sheet = Image.new("RGBA", (CELL_W * len(rgba_frames), CELL_H))
    for i, f in enumerate(rgba_frames):
        sheet.paste(f, (i * CELL_W, 0))
    sheet.save(args.out / "walk_s_8x1.png")

    # Previews, upscaled with nearest neighbour on a neutral background.
    zoom = 6
    bg = (58, 64, 72, 255)
    preview_frames = []
    for f in rgba_frames:
        canvas = Image.new("RGBA", f.size, bg)
        canvas.alpha_composite(f)
        preview_frames.append(canvas.convert("RGB").resize((CELL_W * zoom, CELL_H * zoom), Image.NEAREST))
    preview_frames[0].save(
        args.out / "walk_s_preview.gif",
        save_all=True,
        append_images=preview_frames[1:],
        duration=1000 // args.fps,
        loop=0,
        disposal=2,
    )
    sheet_bg = Image.new("RGBA", sheet.size, bg)
    sheet_bg.alpha_composite(sheet)
    sheet_bg.convert("RGB").resize((sheet.width * zoom, sheet.height * zoom), Image.NEAREST).save(
        args.out / "walk_s_8x1_x6.png"
    )
    print(f"wrote {args.out}")


if __name__ == "__main__":
    main()
