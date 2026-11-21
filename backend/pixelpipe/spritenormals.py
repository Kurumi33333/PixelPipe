"""Normal maps for a sprite sheet, made by the external `spritefusion-sprite-normals` CLI.

One clip's sheet goes in, an RGBA normal map of the same size comes out: OpenGL normal format (green = up), the source alpha
kept, so the Unity importer can sample `_n.png` beside the clip texture. The tool may also drop `<out>.color.png` and
`<out>.frames.json` next to its output; both are intermediates of ours and go away with the temporary directory.

A missing binary is a plain `None`, never an exception: a project that never asked for normals still exports.
"""
from __future__ import annotations

import io
import os
import subprocess
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

from .config import REPO_ROOT

_DEFAULT_BIN = REPO_ROOT / "local" / "bin" / ("spritefusion-sprite-normals.exe" if os.name == "nt" else "spritefusion-sprite-normals")
BIN: Path = Path(os.environ.get("PIXELPIPE_SPRITE_NORMALS") or _DEFAULT_BIN)   # where the built CLI lives; env overrides it

NORMAL_SUFFIX = "_n.png"   # `_n` beside the clip's own png, the Unity importer's companion convention


def available() -> bool:
    """True when the CLI is built: the one switch that decides whether an export can carry normal maps."""
    return BIN.is_file()


def normal_name(clip: str) -> str:
    """The normal map's file name for a clip: walk_s -> walk_s_n.png."""
    return f"{clip}{NORMAL_SUFFIX}"


SETTLE_IDLE = 0.75   # how far a standing clip's frames are pulled to the clip's own average normal (see `settle`)


def settle_for(clip: str) -> float:
    """Idle loops barely move, so any normal change between their frames is flicker, not form: they get settled. Clips that
    really move (walk, attack) keep every frame's own normals."""
    return SETTLE_IDLE if "idle" in clip else 0.0


def settle(nrm: bytes, cell: tuple[int, int], amount: float) -> bytes:
    """Pull each frame's normals toward the average of the frames where that pixel is opaque (`amount` 0..1).

    The tool makes every frame's relief from that frame's own pixels (silhouette + painted brightness), so in an idle loop whose
    hair and cloth shift by a pixel the lighting on the character flickers (sampled: 3-4% mean, up to 10% brightness change
    between frames). Frames sit on one fixed grid (§134), so the same pixel in the next frame is the same place on the body.
    The average keeps the form and the painted detail and drops the frame-to-frame noise.
    """
    if amount <= 0:
        return nrm
    cw, ch = cell
    img = Image.open(io.BytesIO(nrm)).convert("RGBA")
    arr = np.asarray(img).astype(np.float32)
    h, w = arr.shape[:2]
    k = w // cw
    if k < 2 or h != ch:
        return nrm
    frames = arr.reshape(h, k, cw, 4).transpose(1, 0, 2, 3)   # k, h, cw, rgba
    alpha = frames[..., 3:4] > 0
    xyz = frames[..., :3] / 255.0 * 2.0 - 1.0
    count = np.maximum(alpha.sum(axis=0), 1)
    mean = (xyz * alpha).sum(axis=0) / count
    mixed = np.where(alpha, (1.0 - amount) * xyz + amount * mean, xyz)
    mixed /= np.maximum(np.linalg.norm(mixed, axis=-1, keepdims=True), 1e-6)
    out = frames.copy()
    out[..., :3] = np.where(alpha, np.clip((mixed + 1.0) * 0.5 * 255.0 + 0.5, 0, 255), frames[..., :3])
    out = out.transpose(1, 0, 2, 3).reshape(h, w, 4).astype(np.uint8)
    buf = io.BytesIO()
    Image.fromarray(out, "RGBA").save(buf, format="PNG")
    return buf.getvalue()


def normal_map(png: bytes, cell: tuple[int, int], strength: float = 1.5) -> bytes | None:
    """The normal map of one sheet, or None when the CLI is not built.

    `cell` is one frame of the sheet (w, h) and must divide the sheet evenly — a sheet cut wrong would make the tool read
    the frames across their own edges, so that is a ValueError, not a silently wrong map. Everything happens in a temp
    directory: only the returned png bytes ever leave it.
    """
    if not available():
        return None
    cw, ch = cell
    with Image.open(io.BytesIO(png)) as img:   # size only; the tool reads the file itself
        w, h = img.size
    if cw <= 0 or ch <= 0 or w % cw or h % ch:
        raise ValueError(f"sheet {w}x{h} is not a whole number of {cw}x{ch} cells")
    with tempfile.TemporaryDirectory() as tmp:
        src, out = Path(tmp) / "in.png", Path(tmp) / "out_n.png"
        src.write_bytes(png)
        subprocess.run([str(BIN), str(src), "--frame-size", f"{cw}x{ch}", "-o", str(out), "--force",
                        "--normal-strength", f"{strength}"],
                       check=True, capture_output=True, timeout=120)
        return out.read_bytes()
