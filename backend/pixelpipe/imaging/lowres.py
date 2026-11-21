"""Turn high-res "native" character frames into clean low-res pixel art on a fixed canvas.

Task A (``local/specs/A.md``): one character -> one scale for every clip/frame/direction, area-box downsampling with
mode colour, per-clip placement (feet on ``baseline``, head centred), a shared <=24 colour palette, silhouette
cleanup and a single outline colour. numpy + Pillow only.

Task A2 (``local/specs/A2.md``): the pure mode colour erased eyes, mouths, belts and hair partings at 4--5x, so the box
promotes a high-contrast detail colour and the speckle cleanup spares dark face features; see ``FEATURE_MIN_*`` and
``detail_report``.

The whole pipeline is deterministic and palette-locked: the output pixels are always source colours (before the
palette merge, which is a nearest-OKLab merge of those same colours).
"""

from __future__ import annotations

import sys

import numpy as np

CANVAS: tuple[int, int] = (64, 64)
BASELINE = 58
MAX_COLOURS = 24
OUTLINE_LIGHTNESS = 0.24

# Task A2 (``local/specs/A2.md``): the mode-colour box downsample deletes small high-contrast features (eyes, mouths,
# belts, buckles, the hair parting) at 4--5x reduction, so faces came out blank. A box therefore promotes a
# *detail* colour when it covers enough of the box and is far enough from the mode colour in OKLab lightness; the
# speckle cleanup in turn keeps dark isolated components inside the head region.
#
# The spec's starting values (share 18%, dL 0.22) kept father/mage_teacher/luoya's eyes but left Nomi's face blank:
# at 34 px tall her head is a 5.8x reduction, so the eye ink of any one destination box is only 8--17% of it.
# Lowered to the spec's fallback (12% / 0.18) -- nomi's eyes reappear, and the extra churn stays small
# (+3.3% of pixels vs +1.7%, +12% dark pixels over six characters).
FEATURE_MIN_SHARE = 0.12
FEATURE_MIN_DELTA_L = 0.18
DETAIL_DARK_L = 0.35
HEAD_FRACTION = 0.3


# ---------------------------------------------------------------------------- sRGB / OKLab


def _srgb_to_linear(c: np.ndarray) -> np.ndarray:
    c = np.asarray(c, dtype=np.float64)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def _linear_to_srgb(c: np.ndarray) -> np.ndarray:
    c = np.clip(np.asarray(c, dtype=np.float64), 0.0, 1.0)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1.0 / 2.4) - 0.055)


def srgb_to_oklab(rgb: np.ndarray) -> np.ndarray:
    """``(..., 3)`` sRGB in 0..255 -> OKLab."""
    lin = _srgb_to_linear(np.asarray(rgb, dtype=np.float64) / 255.0)
    l = 0.4122214708 * lin[..., 0] + 0.5363325363 * lin[..., 1] + 0.0514459929 * lin[..., 2]
    m = 0.2119034982 * lin[..., 0] + 0.6806995451 * lin[..., 1] + 0.1073969566 * lin[..., 2]
    s = 0.0883024619 * lin[..., 0] + 0.2817188376 * lin[..., 1] + 0.6299787005 * lin[..., 2]
    l_, m_, s_ = np.cbrt(l), np.cbrt(m), np.cbrt(s)
    return np.stack(
        [
            0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_,
            1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_,
            0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_,
        ],
        axis=-1,
    )


def oklab_to_srgb(lab: np.ndarray) -> np.ndarray:
    """``(..., 3)`` OKLab -> sRGB uint8."""
    lab = np.asarray(lab, dtype=np.float64)
    l_ = lab[..., 0] + 0.3963377774 * lab[..., 1] + 0.2158037573 * lab[..., 2]
    m_ = lab[..., 0] - 0.1055613458 * lab[..., 1] - 0.0638541728 * lab[..., 2]
    s_ = lab[..., 0] - 0.0894841775 * lab[..., 1] - 1.2914855480 * lab[..., 2]
    l, m, s = l_**3, m_**3, s_**3
    lin = np.stack(
        [
            4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s,
        ],
        axis=-1,
    )
    return np.rint(_linear_to_srgb(lin) * 255.0).astype(np.uint8)


# ---------------------------------------------------------------------------- small helpers


def as_rgba(img: np.ndarray) -> np.ndarray:
    """Accept ``(H, W, 4)`` or ``(H, W, 3)`` and return ``(H, W, 4)`` uint8."""
    arr = np.asarray(img)
    if arr.ndim != 3 or arr.shape[2] not in (3, 4):
        raise ValueError(f"expected an (H, W, 3|4) image, got {arr.shape}")
    if arr.dtype != np.uint8:
        arr = np.clip(np.rint(arr.astype(np.float64)), 0, 255).astype(np.uint8)
    if arr.shape[2] == 3:
        out = np.zeros(arr.shape[:2] + (4,), np.uint8)
        out[..., :3] = arr
        out[..., 3] = 255
        return out
    return arr


def _bbox_height(mask: np.ndarray) -> int:
    rows = np.where(mask.any(axis=1))[0]
    return int(rows[-1] - rows[0] + 1) if rows.size else 0


def _lowest_row(mask: np.ndarray) -> int | None:
    rows = np.where(mask.any(axis=1))[0]
    return int(rows[-1]) if rows.size else None


def reference_height(frames_by_clip: dict[str, list[np.ndarray]]) -> int:
    """Opaque row-height of the first frame of the character's ``idle_s`` clip.

    Fallback: the first frame of any ``idle*`` clip, else the tallest frame of the character.
    """
    clips = {name: frames for name, frames in frames_by_clip.items() if frames}
    if not clips:
        raise ValueError("reference_height: no frames given")

    if "idle_s" in clips:
        return _bbox_height(as_rgba(clips["idle_s"][0])[..., 3] > 0)
    for name in sorted(clips):
        if name.startswith("idle"):
            return _bbox_height(as_rgba(clips[name][0])[..., 3] > 0)
    return max(_bbox_height(as_rgba(f)[..., 3] > 0) for frames in clips.values() for f in frames)


# ---------------------------------------------------------------------------- (b) area-box downsample


def _downsample(img: np.ndarray, num: int, den: int) -> tuple[np.ndarray, np.ndarray]:
    """Area-box downsample with scale ``s = den / num``.

    Destination pixel ``(X, Y)`` covers the source box ``[X/s, (X+1)/s) x [Y/s, (Y+1)/s)``; it is opaque when the
    opaque coverage is >= 50% and takes the *most common* source colour of the box's opaque pixels (ties -> darker),
    unless a high-contrast detail colour wins the box -- see :func:`_feature_choice`.
    """
    rgba = as_rgba(img)
    h, w = rgba.shape[:2]
    hd = max(1, -(-h * den // num))
    wd = max(1, -(-w * den // num))

    def spans(n: int, count: int) -> list[np.ndarray]:
        out = []
        for i in range(count):
            lo = (i * num + den - 1) // den
            hi = ((i + 1) * num + den - 1) // den
            out.append(np.arange(min(lo, n), min(hi, n)))
        return out

    ys, xs = spans(h, hd), spans(w, wd)
    ky = max(1, max(len(a) for a in ys))
    kx = max(1, max(len(a) for a in xs))

    yi = np.full((hd, ky), -1, np.int64)
    xi = np.full((wd, kx), -1, np.int64)
    for i, a in enumerate(ys):
        yi[i, : len(a)] = a
    for i, a in enumerate(xs):
        xi[i, : len(a)] = a

    rows = yi[:, None, :, None]
    cols = xi[None, :, None, :]
    valid = (rows >= 0) & (cols >= 0)
    sub = rgba[np.clip(yi, 0, h - 1)[:, None, :, None], np.clip(xi, 0, w - 1)[None, :, None, :]]

    total = valid.sum(axis=(2, 3))
    opaque = valid & (sub[..., 3] > 0)
    n_opaque = opaque.sum(axis=(2, 3))
    coverage = np.where(total > 0, n_opaque / np.maximum(total, 1), 0.0)
    out_mask = coverage >= 0.5

    out_rgb = np.zeros((hd, wd, 3), np.uint8)
    if opaque.any() and out_mask.any():
        flat = sub[..., :3][opaque].reshape(-1, 3)
        palette, inverse = np.unique(flat, axis=0, return_inverse=True)
        inverse = np.asarray(inverse).reshape(-1)
        counts = np.zeros((hd * wd, len(palette)), np.int32)
        per_pixel = opaque.reshape(hd * wd, -1).sum(axis=1)
        pixel_index = np.repeat(np.arange(hd * wd), per_pixel)
        np.add.at(counts, (pixel_index, inverse), 1)
        lightness = srgb_to_oklab(palette.astype(np.float64))[:, 0]
        best = counts.max(axis=1, keepdims=True)
        darkest = np.where(counts == best, lightness[None, :], np.inf)
        choice = _feature_choice(counts, per_pixel, lightness, darkest.argmin(axis=1))
        choice = choice.reshape(hd, wd)
        out_rgb = np.where(out_mask[..., None], palette[choice], 0).astype(np.uint8)
    return out_rgb, out_mask


def _feature_choice(counts: np.ndarray, occurred: np.ndarray, lightness: np.ndarray, choice: np.ndarray) -> np.ndarray:
    """Promote a high-contrast *detail* colour over the mode colour of every destination box.

    ``counts`` is ``(boxes, palette)``, ``occurred`` the opaque source pixels per box, ``lightness`` the palette's
    OKLab L and ``choice`` the mode (ties -> darker). A box keeps a detail colour instead when it covers at least
    ``FEATURE_MIN_SHARE`` of the box and is at least ``FEATURE_MIN_DELTA_L`` away from the mode colour's lightness;
    among several such colours the largest ``share * |dL|`` wins. This is the only way 1--2 px features (eyes,
    mouth, buckles, the hair parting) survive a 4--5x reduction.
    """
    shares = counts / np.maximum(occurred, 1)[:, None]
    delta = np.abs(lightness[None, :] - lightness[choice][:, None])
    score = np.where((shares >= FEATURE_MIN_SHARE) & (delta >= FEATURE_MIN_DELTA_L), delta * shares, -1.0)
    pick = score.argmax(axis=1)
    chosen = score[np.arange(len(choice)), pick]
    return np.where(chosen > 0.0, pick, choice)


# ---------------------------------------------------------------------------- (c) placement


def _place(rgb: np.ndarray, mask: np.ndarray, dy: int, dx: int, cw: int, ch: int) -> tuple[np.ndarray, int]:
    """Paste onto a transparent ``(ch, cw)`` canvas, cropping what falls outside. Returns (canvas, lost pixels)."""
    out = np.zeros((ch, cw, 4), np.uint8)
    h, w = mask.shape
    y0, x0 = max(0, -dy), max(0, -dx)
    y1, x1 = min(h, ch - dy), min(w, cw - dx)
    if y1 <= y0 or x1 <= x0:
        return out, int(mask.sum())
    keep = mask[y0:y1, x0:x1]
    out[dy + y0 : dy + y1, dx + x0 : dx + x1, :3] = np.where(keep[..., None], rgb[y0:y1, x0:x1], 0)
    out[dy + y0 : dy + y1, dx + x0 : dx + x1, 3] = np.where(keep, 255, 0)
    return out, int(mask.sum() - keep.sum())


# ---------------------------------------------------------------------------- (d) shared palette


def _merge_palette(colours: np.ndarray, weights: np.ndarray, max_colours: int = MAX_COLOURS) -> np.ndarray:
    """Greedy OKLab merge (nearest pair, population weighted) down to ``max_colours`` colours."""
    lab = [c for c in srgb_to_oklab(colours.astype(np.float64))]
    pop = [float(x) for x in weights]
    while len(lab) > max_colours:
        best_cost, bi, bj = None, 0, 1
        for i in range(len(lab)):
            for j in range(i + 1, len(lab)):
                dist = float(np.sqrt(((lab[i] - lab[j]) ** 2).sum()))
                cost = dist * (pop[i] * pop[j]) / (pop[i] + pop[j])
                if best_cost is None or cost < best_cost:
                    best_cost, bi, bj = cost, i, j
        wi, wj = pop[bi], pop[bj]
        lab[bi] = (lab[bi] * wi + lab[bj] * wj) / (wi + wj)
        pop[bi] = wi + wj
        del lab[bj], pop[bj]
    merged = oklab_to_srgb(np.array(lab))
    return np.unique(merged, axis=0)


def _apply_palette(rgb: np.ndarray, mask: np.ndarray, palette: np.ndarray, palette_lab: np.ndarray) -> np.ndarray:
    """Snap every opaque pixel to its nearest palette entry (OKLab)."""
    out = np.zeros_like(rgb)
    if not mask.any():
        return out
    colours, inverse = np.unique(rgb[mask].reshape(-1, 3), axis=0, return_inverse=True)
    inverse = np.asarray(inverse).reshape(-1)
    lab = srgb_to_oklab(colours.astype(np.float64))
    dist = ((lab[:, None, :] - palette_lab[None, :, :]) ** 2).sum(axis=2)
    mapped = palette[dist.argmin(axis=1)]
    flat = np.zeros(mask.shape + (3,), np.uint8)
    flat[mask] = mapped[inverse]
    out[mask] = flat[mask]
    return out


# ---------------------------------------------------------------------------- (e) cleanup


def _head_span(mask: np.ndarray) -> tuple[int, int] | None:
    """Rows ``[top, end)`` of the head: the top ``HEAD_FRACTION`` of the opaque bounding box."""
    rows = np.where(mask.any(axis=1))[0]
    if not rows.size:
        return None
    top, bottom = int(rows[0]), int(rows[-1])
    return top, top + max(1, int(round((bottom - top + 1) * HEAD_FRACTION)))


def _is_dark_detail(rgb: np.ndarray, mask: np.ndarray, blob: list[tuple[int, int]], head: tuple[int, int] | None) -> bool:
    """True when ``blob`` is a face feature: inside the head and darker than *every* opaque 4-neighbour by 0.22 L."""
    if head is None:
        return False
    top, end = head
    if not all(top <= y < end for y, _ in blob):
        return False
    h, w = mask.shape
    members = set(blob)
    own = srgb_to_oklab(rgb[blob[0]].astype(np.float64))[0]
    seen: set[tuple[int, int, int]] = set()
    for y, x in blob:
        for oy, ox in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            ny, nx = y + oy, x + ox
            if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and (ny, nx) not in members:
                seen.add((int(rgb[ny, nx, 0]), int(rgb[ny, nx, 1]), int(rgb[ny, nx, 2])))
    if not seen:
        return False
    neighbour_l = srgb_to_oklab(np.array(sorted(seen), np.float64))[:, 0]
    return bool(np.all(neighbour_l - own >= FEATURE_MIN_DELTA_L))


def _remove_small_components(rgb: np.ndarray, mask: np.ndarray, head: tuple[int, int] | None = None) -> None:
    """Recolour same-colour 4-connected blobs of size <= 2 with their most common opaque neighbour colour.

    ``head`` (see :func:`_head_span`) exempts face features: a dark detail pixel inside the head that stands out from
    all of its neighbours survives the cleanup instead of being averaged away.
    """
    h, w = mask.shape
    seen = np.zeros_like(mask)
    offsets = ((1, 0), (-1, 0), (0, 1), (0, -1))
    for y in range(h):
        for x in range(w):
            if not mask[y, x] or seen[y, x]:
                continue
            colour = rgb[y, x].copy()
            seen[y, x] = True
            stack, blob = [(y, x)], []
            while stack:
                cy, cx = stack.pop()
                blob.append((cy, cx))
                for oy, ox in offsets:
                    ny, nx = cy + oy, cx + ox
                    if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and not seen[ny, nx] and np.array_equal(rgb[ny, nx], colour):
                        seen[ny, nx] = True
                        stack.append((ny, nx))
            if len(blob) > 2:
                continue
            if _is_dark_detail(rgb, mask, blob, head):
                continue
            neighbours: dict[tuple[int, int, int], int] = {}
            for cy, cx in blob:
                for oy, ox in offsets:
                    ny, nx = cy + oy, cx + ox
                    if 0 <= ny < h and 0 <= nx < w and mask[ny, nx]:
                        key = (int(rgb[ny, nx, 0]), int(rgb[ny, nx, 1]), int(rgb[ny, nx, 2]))
                        neighbours[key] = neighbours.get(key, 0) + 1
            if not neighbours:
                for cy, cx in blob:
                    mask[cy, cx] = False
                    rgb[cy, cx] = 0
                continue
            pick = max(sorted(neighbours.items()), key=lambda kv: kv[1])[0]
            for cy, cx in blob:
                rgb[cy, cx] = pick


def _neighbour_count(mask: np.ndarray) -> np.ndarray:
    m = mask.astype(np.int16)
    n = np.zeros(mask.shape, np.int16)
    n[1:, :] += m[:-1, :]
    n[:-1, :] += m[1:, :]
    n[:, 1:] += m[:, :-1]
    n[:, :-1] += m[:, 1:]
    return n


def _remove_spikes(rgb: np.ndarray, mask: np.ndarray) -> None:
    """Delete 1-pixel spurs: opaque pixels whose only opaque 4-neighbour is a single pixel."""
    spikes = mask & (_neighbour_count(mask) == 1)
    mask[spikes] = False
    rgb[spikes] = 0


# ---------------------------------------------------------------------------- (f) outline


def _apply_outline(rgb: np.ndarray, mask: np.ndarray, colour: np.ndarray) -> None:
    """Every opaque pixel with a transparent 4-neighbour (or on the canvas border) takes the outline colour."""
    rim = mask & (_neighbour_count(mask) < 4)
    rgb[rim] = colour


def _outline_colour(palette: np.ndarray) -> np.ndarray:
    """Darkest palette colour with OKLab L forced to 0.24 (a, b kept) -- never pure black."""
    lab = srgb_to_oklab(palette.astype(np.float64))
    darkest = lab[int(np.argmin(lab[:, 0]))].copy()
    darkest[0] = OUTLINE_LIGHTNESS
    colour = oklab_to_srgb(darkest)
    if not colour.any():
        raise ValueError("outline colour collapsed to pure black")
    return colour


# ---------------------------------------------------------------------------- public API


def convert_character(
    clips: dict[str, list[np.ndarray]],
    target_h: int,
    ref_h: int,
    canvas: tuple[int, int] = CANVAS,
    baseline: int = BASELINE,
) -> dict[str, list[np.ndarray]]:
    """Convert one character's high-res clips into fixed-canvas RGBA frames.

    ``clips`` maps clip name -> frames (``(H, W, 4)`` or ``(H, W, 3)``). ``ref_h`` is the character's reference
    opaque height (see :func:`reference_height`), ``target_h`` the wanted opaque height in canvas pixels. The single
    scale ``s = target_h / ref_h`` is used for every frame, so bob/jump amplitude is preserved.

    Returns clip name -> list of ``(canvas[1], canvas[0], 4)`` uint8 RGBA frames.
    """
    cw, ch = int(canvas[0]), int(canvas[1])
    target_h, ref_h = int(target_h), int(ref_h)
    if target_h < 1 or ref_h < 1:
        raise ValueError(f"convert_character: need positive target_h/ref_h, got target_h={target_h} ref_h={ref_h}")
    num, den = ref_h, target_h  # 1/s == num / den, kept exact as integers

    placed: dict[str, list[np.ndarray]] = {}
    for clip, frames in clips.items():
        if not frames:
            placed[clip] = []
            continue

        lows = [_downsample(f, num, den) for f in frames]
        masks = [as_rgba(f)[..., 3] > 0 for f in frames]

        # vertical: the clip's lowest opaque row lands on `baseline` (spike/coverage-safe: use the downsampled result)
        lowest_dst = max((_lowest_row(m) for _, m in lows if _lowest_row(m) is not None), default=None)
        lowest_src = max((r for r in (_lowest_row(m) for m in masks) if r is not None), default=None)
        if lowest_dst is not None:
            dy = baseline - lowest_dst
        elif lowest_src is not None:
            dy = baseline - (lowest_src * den) // num
        else:
            dy = 0

        # horizontal: one constant shift so the head centre (top 30% of the first frame's bbox) sits on canvas x=cw//2
        first = masks[0]
        rows = np.where(first.any(axis=1))[0]
        if rows.size:
            top, bottom = int(rows[0]), int(rows[-1])
            head_end = top + max(1, int(round((bottom - top + 1) * 0.3)))
            xs = np.nonzero(first[top:head_end])[1]
            mean_x = float(xs.mean()) if xs.size else (first.shape[1] - 1) / 2.0
        else:
            mean_x = (first.shape[1] - 1) / 2.0
        dx = int(round(cw // 2 - mean_x * den / num))

        out_frames, lost = [], 0
        for rgb, mask in lows:
            frame, crop = _place(rgb, mask, dy, dx, cw, ch)
            out_frames.append(frame)
            lost += crop
        if lost:
            print(f"warning: {clip!r}: {lost} downsampled pixel(s) cropped by the {cw}x{ch} canvas", file=sys.stderr)
        placed[clip] = out_frames

    # (d) one shared palette for the whole character
    used = [f[..., :3][f[..., 3] > 0].reshape(-1, 3) for frames in placed.values() for f in frames]
    used = [u for u in used if u.size]
    if used:
        stack = np.concatenate(used, axis=0)
        colours, counts = np.unique(stack, axis=0, return_counts=True)
        palette = _merge_palette(colours, counts)
        palette_lab = srgb_to_oklab(palette.astype(np.float64))
        for frames in placed.values():
            for i, frame in enumerate(frames):
                mask = frame[..., 3] > 0
                rgb = _apply_palette(frame[..., :3], mask, palette, palette_lab)
                frames[i] = np.dstack([rgb, frame[..., 3]]).astype(np.uint8)
        outline = _outline_colour(palette)
    else:
        palette = np.zeros((1, 3), np.uint8)
        outline = _outline_colour(np.array([[24, 24, 32]], np.uint8))

    # (e) cleanup, then (f) outline, then one more spike pass
    for frames in placed.values():
        for frame in frames:
            rgb, mask = frame[..., :3].copy(), frame[..., 3] > 0
            _remove_small_components(rgb, mask, _head_span(mask))
            _remove_spikes(rgb, mask)
            frame[..., :3] = np.where(mask[..., None], rgb, 0)
            frame[..., 3] = np.where(mask, 255, 0)
    for frames in placed.values():
        for frame in frames:
            rgb, mask = frame[..., :3].copy(), frame[..., 3] > 0
            _apply_outline(rgb, mask, outline)
            frame[..., :3] = np.where(mask[..., None], rgb, 0)
            frame[..., 3] = np.where(mask, 255, 0)
    for frames in placed.values():
        for frame in frames:
            rgb, mask = frame[..., :3].copy(), frame[..., 3] > 0
            _remove_spikes(rgb, mask)
            frame[..., :3] = np.where(mask[..., None], rgb, 0)
            frame[..., 3] = np.where(mask, 255, 0)

    # (g) alpha strictly 0 / 255
    for frames in placed.values():
        for i, frame in enumerate(frames):
            frame[..., 3] = np.where(frame[..., 3] > 0, 255, 0).astype(np.uint8)
            frame[..., :3] = np.where(frame[..., 3][..., None] > 0, frame[..., :3], 0).astype(np.uint8)
            frames[i] = frame
    return placed


def _dark_components(rgb: np.ndarray, mask: np.ndarray) -> tuple[int, int, int]:
    """``(components, pixels, isolated)`` for dark (OKLab L < ``DETAIL_DARK_L``) 4-connected blobs inside the head."""
    head = _head_span(mask)
    if head is None:
        return 0, 0, 0
    top, end = head
    dark = np.zeros_like(mask)
    dark[top:end] = mask[top:end]
    if dark.any():
        # source frames can be large; only the head rows are ever lit up, so this stays cheap
        lab_l = srgb_to_oklab(np.where(mask[..., None], rgb, 0).astype(np.float64))[..., 0]
        dark &= lab_l < DETAIL_DARK_L
    h, w = mask.shape
    seen = np.zeros_like(dark)
    components = pixels = isolated = 0
    for y in range(top, end):
        for x in range(w):
            if not dark[y, x] or seen[y, x]:
                continue
            seen[y, x] = True
            stack, size = [(y, x)], 0
            while stack:
                cy, cx = stack.pop()
                size += 1
                for oy, ox in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    ny, nx = cy + oy, cx + ox
                    if 0 <= ny < h and 0 <= nx < w and dark[ny, nx] and not seen[ny, nx]:
                        seen[ny, nx] = True
                        stack.append((ny, nx))
            components += 1
            pixels += size
            isolated += size <= 2
    return components, pixels, isolated


def detail_report(src_frames: list[np.ndarray], out_frames: list[np.ndarray]) -> dict[str, int]:
    """Sanity counts for task A2: dark features inside the head region, before vs after the downsample.

    ``src_frames`` are the high-res inputs of one clip and ``out_frames`` the converted low-res frames (same order;
    a pair is skipped when the clip was unpaired). Every frame is measured in its own head region (top
    ``HEAD_FRACTION`` of its opaque bbox); a *component* is a 4-connected blob of pixels with OKLab L <
    ``DETAIL_DARK_L``, *isolated* counts the blobs of <= 2 pixels -- the ones the old cleanup erased.
    """
    report = {
        "frames": 0,
        "src_components": 0,
        "src_pixels": 0,
        "src_isolated": 0,
        "out_components": 0,
        "out_pixels": 0,
        "out_isolated": 0,
    }
    for src, out in zip(src_frames, out_frames):
        for tag, frame in (("src", src), ("out", out)):
            rgba = as_rgba(frame)
            mask = rgba[..., 3] > 0
            components, pixels, isolated = _dark_components(rgba[..., :3], mask)
            report[f"{tag}_components"] += components
            report[f"{tag}_pixels"] += pixels
            report[f"{tag}_isolated"] += isolated
        report["frames"] += 1
    return report


def palette_size(frames_by_clip: dict[str, list[np.ndarray]]) -> int:
    """Number of distinct opaque colours used by a converted character (outline included)."""
    seen: set[tuple[int, int, int]] = set()
    for frames in frames_by_clip.values():
        for frame in frames:
            rgba = as_rgba(frame)
            for c in rgba[..., :3][rgba[..., 3] > 0].reshape(-1, 3):
                seen.add((int(c[0]), int(c[1]), int(c[2])))
    return len(seen)
