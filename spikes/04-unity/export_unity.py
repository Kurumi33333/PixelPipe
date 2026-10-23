"""Spike 3: export a converted walk sheet as PNG + PixelPipe manifest for the Unity importer.

The importer (unity/com.pixelpipe.importer) picks up any `<clip>.png` that has a
sibling `<clip>.pixelpipe.json`, slices it, applies pixel-art import settings and
builds an AnimationClip.

Usage:
  python export_unity.py <sheet_dir> --character adventurer_01 --clip walk_s --out <Assets/...>
      [--ms 120] [--ppu 32]
<sheet_dir> must contain walk_s_sheet.png (8x1 atlas in playback order, from process_v2.py).
"""
import argparse
import json
import shutil
from pathlib import Path

from PIL import Image


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("sheet_dir", type=Path)
    ap.add_argument("--character", required=True)
    ap.add_argument("--clip", required=True)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--frames", type=int, default=8)
    ap.add_argument("--ms", type=int, default=120)
    ap.add_argument("--ppu", type=int, default=32)
    ap.add_argument("--source", default="")
    args = ap.parse_args()

    src = args.sheet_dir / "walk_s_sheet.png"
    sheet = Image.open(src)
    cw, ch = sheet.width // args.frames, sheet.height
    dst_dir = args.out / args.character
    dst_dir.mkdir(parents=True, exist_ok=True)
    shutil.copy(src, dst_dir / f"{args.clip}.png")

    manifest = {
        "pixelpipe_version": 1,
        "character": args.character,
        "clip": args.clip,
        "texture": f"{args.clip}.png",
        "cell": [cw, ch],
        "ppu": args.ppu,
        # bottom-centre, snapped to a whole pixel (odd widths would otherwise put the
        # pivot on a half pixel and break pixel-perfect placement); feet sit on the last row
        "pivot": [(cw // 2) / cw, 0.0],
        "loop": True,
        "stride_px": None,
        "source": args.source or str(args.sheet_dir),
        # Unity rects use a bottom-left origin; the atlas is a single row so y = 0.
        "frames": [
            {"name": f"{args.clip}_{i:02d}", "rect": [i * cw, 0, cw, ch], "duration_ms": args.ms}
            for i in range(args.frames)
        ],
    }
    (dst_dir / f"{args.clip}.pixelpipe.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"wrote {dst_dir / args.clip}.png + .pixelpipe.json  cell={cw}x{ch}")


if __name__ == "__main__":
    main()
