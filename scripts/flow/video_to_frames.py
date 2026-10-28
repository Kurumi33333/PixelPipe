"""python scripts/flow/video_to_frames.py <video.mp4> <out_dir> [--frames 8] [--scale 4.5] [--colors 40] [--ms 120]

A thin command line over backend/pixelpipe/imaging/videoframes.py (the same code the video job runs): writes frame_00.png.. (RGBA, one art
pixel = one px), sheet_x4.png on the chroma colour and loop.gif. Run it with the backend's python: backend/.venv/Scripts/python.exe.
"""
import argparse, os, sys
sys.path.insert(0, os.path.join(os.path.dirname(__file__), '..', '..', 'backend'))
import numpy as np
from PIL import Image
from pixelpipe.imaging.videoframes import VideoError, video_to_frames

ap = argparse.ArgumentParser()
ap.add_argument('video'); ap.add_argument('out')
ap.add_argument('--frames', type=int, default=8)
ap.add_argument('--scale', type=float, default=None, help='video px per art pixel (default: detected)')
ap.add_argument('--colors', type=int, default=40, help='palette size (0 = keep every colour)')
ap.add_argument('--ms', type=int, default=120)
a = ap.parse_args()
os.makedirs(a.out, exist_ok=True)
try:
    frames, info = video_to_frames(a.video, a.frames, a.scale, a.colors, on_stage=lambda s: print(f'[v2f] {s}', file=sys.stderr))
except VideoError as e:
    sys.exit(f'{e.code}: {e}')
print(info, file=sys.stderr)
Z, bg = 4, (255, 0, 255, 255)
h, w = frames[0].shape[:2]
sheet = Image.new('RGBA', (w * Z * len(frames), h * Z), bg)
gif = []
for k, f in enumerate(frames):
    Image.fromarray(f, 'RGBA').save(os.path.join(a.out, f'frame_{k:02d}.png'))
    im = Image.fromarray(f, 'RGBA').resize((w * Z, h * Z), Image.NEAREST)
    sheet.alpha_composite(im, (k * w * Z, 0))
    base = Image.new('RGBA', im.size, (60, 70, 90, 255)); base.alpha_composite(im); gif.append(base.convert('RGB'))
sheet.convert('RGB').save(os.path.join(a.out, 'sheet_x4.png'))
gif[0].save(os.path.join(a.out, 'loop.gif'), save_all=True, append_images=gif[1:], duration=a.ms, loop=0)
