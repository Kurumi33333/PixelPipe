"""Walk video on a flat colour background -> real-pixel frame sequence.

python scripts/flow/video_to_frames.py <video.mp4> <out_dir> [--frames 8] [--scale 4.52] [--ms 120]

Steps: extract frames, key the background (corner colour), measure one shared bbox, sample the video's own
pixel grid (the generator draws "pixel art" at ~4.5 video px per art pixel) with a cell median so the result
is real pixels, find the loop period from the silhouettes, take N evenly spaced frames of one loop.
Writes frame_00.png.. (RGBA, one art pixel = one px), sheet_x4.png and loop.gif.
"""
import argparse, glob, os, subprocess, sys, tempfile
import cv2
import numpy as np
from PIL import Image

ap = argparse.ArgumentParser()
ap.add_argument('video'); ap.add_argument('out')
ap.add_argument('--frames', type=int, default=8)
ap.add_argument('--scale', type=float, default=4.52, help='video px per art pixel')
ap.add_argument('--ms', type=int, default=120)
ap.add_argument('--colors', type=int, default=40, help='palette size (0 = keep every colour)')
ap.add_argument('--thr', type=float, default=70, help='colour distance from background = foreground')
a = ap.parse_args()
os.makedirs(a.out, exist_ok=True)
log = lambda m: print(f'[v2f] {m}', file=sys.stderr)

tmp = tempfile.mkdtemp()
subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', a.video, os.path.join(tmp, 'f%04d.png')], check=True)
files = sorted(glob.glob(os.path.join(tmp, 'f*.png')))
ims = [cv2.imread(f) for f in files]
N = len(ims)
log(f'{N} frames {ims[0].shape[1]}x{ims[0].shape[0]}')

c = ims[0]
bg = np.median(np.array([c[4, 4], c[4, -5], c[-5, 4], c[-5, -5]]), axis=0).astype(float)
fg = lambda im: np.linalg.norm(im.astype(float) - bg, axis=2) > a.thr

def biggest(m):
    n, l, st, _ = cv2.connectedComponentsWithStats(m.astype(np.uint8))
    return l == 1 + np.argmax(st[1:, 4]) if n > 1 else m

masks = [biggest(fg(im)) for im in ims]
bbs = np.array([cv2.boundingRect(m.astype(np.uint8)) for m in masks])
x0, y0 = bbs[:, 0].min() - 8, bbs[:, 1].min() - 8
x1, y1 = (bbs[:, 0] + bbs[:, 2]).max() + 8, (bbs[:, 1] + bbs[:, 3]).max() + 8
s = a.scale
gw, gh = int(np.ceil((x1 - x0) / s)), int(np.ceil((y1 - y0) / s))
log(f'bbox {x1-x0}x{y1-y0} -> {gw}x{gh} art pixels')

# cell centres of the shared grid (same for every frame: one transform for the whole clip)
cx = (x0 + (np.arange(gw) + .5) * s)
cy = (y0 + (np.arange(gh) + .5) * s)
half = s * .3   # median over the central 60% of each cell: avoids the blended cell borders

def sample(im):
    out = np.zeros((gh, gw, 3), np.uint8)
    for j, y in enumerate(cy):
        ya, yb = int(round(y - half)), max(int(round(y + half)), int(round(y - half)) + 1)
        for i, x in enumerate(cx):
            xa, xb = int(round(x - half)), max(int(round(x + half)), int(round(x - half)) + 1)
            out[j, i] = np.median(im[ya:yb, xa:xb].reshape(-1, 3), axis=0)
    return out

def to_rgba(px):
    d = np.linalg.norm(px.astype(float) - bg, axis=2)
    m = biggest(d > a.thr)
    # fringe: edge pixels that are still a blend with the background colour (tinted towards it) become transparent;
    # repeat twice so a two-pixel blend band goes too, but never touch pixels that are far from the background
    for _ in range(2):
        edge = m & ~cv2.erode(m.astype(np.uint8), np.ones((3, 3), np.uint8)).astype(bool)
        m = m & ~(edge & (d < a.thr * 1.9) & (_tint(px) > .12))
    # specks: a pixel with at most 2 foreground neighbours is noise; then keep the largest blob again
    nb = cv2.filter2D(m.astype(np.float32), -1, np.ones((3, 3), np.float32), borderType=cv2.BORDER_CONSTANT) - m
    m = biggest(m & (nb > 2))
    return np.dstack([px[:, :, ::-1], (m * 255).astype(np.uint8)])

def _tint(px):
    """How much a colour leans towards the background hue (0 = not at all): cosine of the chroma directions."""
    p = px.astype(float) - px.astype(float).mean(axis=2, keepdims=True)
    b = bg - bg.mean()
    return (p @ b) / (np.linalg.norm(p, axis=2) * np.linalg.norm(b) + 1e-6)

# the loop period first, from cheap down-sampled silhouettes
sil = [cv2.resize(m[y0:y1, x0:x1].astype(np.uint8), (gw, gh), interpolation=cv2.INTER_AREA).astype(float) for m in masks]
def err(p):
    return np.mean([np.abs(sil[i] - sil[i + p]).mean() for i in range(0, N - p)])
cand = [(err(p), p) for p in range(14, min(60, N // 2))]
cand.sort()
log('best periods: ' + ', '.join(f'{p}:{e*1000:.0f}' for e, p in cand[:4]))
p0 = cand[0][1]
# prefer a period whose multiples also fit (the true cycle); refine to a fractional period by the k-cycle distance
best = None
for k in (2, 3, 4):
    for pp in np.arange(p0 * k - 1.5, p0 * k + 1.51, .25):
        ip = int(round(pp))
        if ip >= N - 2: continue
        e = err(ip)
        if best is None or e < best[0] - 1e-9: best = (e, pp / k)
period = best[1] if best else float(p0)
log(f'period {period:.2f} frames ({period/24:.2f}s at 24fps)')

# start where the pose is the "contact" pose: middle of the clip, so the generator has settled
start = int(round(N * .3))
idx = [int(round(start + k * period / a.frames)) for k in range(a.frames)]
log(f'frames {idx}')
frames = [to_rgba(sample(ims[i])) for i in idx]

def defringe(f):
    """After pixelising: the character has no magenta, so any pixel leaning to the background hue is a blend.
    Those next to transparency go; interior ones take the median of their clean neighbours."""
    rgb = f[:, :, 2::-1] if False else f[:, :, :3][:, :, ::-1]   # back to BGR
    al = f[:, :, 3] > 0
    bad = al & (_tint(rgb) > .35) & (rgb[:, :, 0].astype(int) > rgb[:, :, 1] + 12)   # B over G: purple/magenta cast
    near = cv2.dilate((~al).astype(np.uint8), np.ones((5, 5), np.uint8)).astype(bool)
    drop = bad & near
    al = al & ~drop
    fix = bad & ~drop
    out = f.copy()
    for y, x in zip(*np.nonzero(fix)):
        win = (slice(max(y - 2, 0), y + 3), slice(max(x - 2, 0), x + 3))
        ok = al[win] & ~bad[win]
        if ok.any(): out[y, x, :3] = np.median(f[win][:, :, :3][ok], axis=0)
    out[:, :, 3] = al * 255
    m = biggest(al)
    out[:, :, 3] = m * 255
    return out
frames = [defringe(f) for f in frames]

if a.colors:
    # one shared palette for the whole loop: merges the near-identical shades the video compression made
    allpx = np.concatenate([f[:, :, :3][f[:, :, 3] > 0] for f in frames]).astype(np.float32)
    _, _, cen = cv2.kmeans(allpx, a.colors, None, (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_MAX_ITER, 40, .2), 3, cv2.KMEANS_PP_CENTERS)
    cen = cen.astype(np.uint8)
    for f in frames:
        m = f[:, :, 3] > 0
        px = f[:, :, :3][m].astype(np.int32)
        f[:, :, :3][m] = cen[np.argmin(((px[:, None, :] - cen[None].astype(np.int32)) ** 2).sum(2), axis=1)]
    log(f'palette {a.colors} colours')
for k, f in enumerate(frames):
    Image.fromarray(f, 'RGBA').save(os.path.join(a.out, f'frame_{k:02d}.png'))

# magenta sheet at x4 and a gif for a quick look
Z = 4
sheet = Image.new('RGBA', (gw * Z * a.frames, gh * Z), (*bg[::-1].astype(int), 255))
gif = []
for k, f in enumerate(frames):
    im = Image.fromarray(f, 'RGBA').resize((gw * Z, gh * Z), Image.NEAREST)
    sheet.alpha_composite(im, (k * gw * Z, 0))
    base = Image.new('RGBA', im.size, (60, 70, 90, 255)); base.alpha_composite(im); gif.append(base.convert('RGB'))
sheet.convert('RGB').save(os.path.join(a.out, 'sheet_x4.png'))
gif[0].save(os.path.join(a.out, 'loop.gif'), save_all=True, append_images=gif[1:], duration=a.ms, loop=0)
# seam check: the step from the last frame back to the first against the typical step between neighbours
def step(f, g):
    fa, ga = f[:, :, 3] > 0, g[:, :, 3] > 0
    u = fa | ga
    return float(((fa != ga).sum() + np.abs(f[:, :, :3].astype(int) - g[:, :, :3]).sum(2)[fa & ga].mean() * (fa & ga).sum() / 255) / u.sum())
adj = [step(frames[k], frames[k + 1]) for k in range(len(frames) - 1)]
seam = step(frames[-1], frames[0])
log(f'adjacent steps {[round(x, 3) for x in adj]} median {np.median(adj):.3f}; seam last->first {seam:.3f} = {seam / np.median(adj):.2f}x')
log(f'wrote {a.out}')
