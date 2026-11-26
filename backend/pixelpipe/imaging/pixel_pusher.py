"""Use Pixel Pusher's per-frame colours on PixelPipe's shared output grid."""
from __future__ import annotations

import json
import os
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory

import cv2
import numpy as np
from PIL import Image

from ..config import REPO_ROOT
from .finish import interior_pixels

CELL_SIZE = 8
BIN_NAME = "pixel-pusher.exe" if os.name == "nt" else "pixel-pusher"


class PixelPusherError(ValueError):
    pass


def executable() -> Path:
    path = Path(os.environ.get("PIXELPIPE_PIXEL_PUSHER") or REPO_ROOT / "local" / "bin" / BIN_NAME)
    if not path.is_file():
        raise PixelPusherError(f"找不到 Pixel Pusher。请把 v0.0.7 的 {BIN_NAME} 放入 local/bin，或设置 PIXELPIPE_PIXEL_PUSHER。")
    return path.resolve()


def _mapped_indices(count: int, phase: float, step: float) -> np.ndarray:
    # Pixel Pusher includes a partial first cell when its sampling origin shifts.
    return (np.floor(((np.arange(count) + .5) * CELL_SIZE - phase) / step) - np.floor(-phase / step)).astype(int)


def _sample_frame(binary: Path, source: Path, output: Path, width: int, height: int) -> np.ndarray:
    command = [str(binary), str(source), "-o", str(output), "--block", str(CELL_SIZE), "--output-block", "1",
               "--dimension-radius", "0", "--max-colors", "256"]
    subprocess.run(command, check=True, capture_output=True, timeout=60,
                   creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    grid = json.loads(output.with_suffix(".report.json").read_text(encoding="utf-8"))["selected"]
    ys = _mapped_indices(height, grid["phase_y"], grid["cell_height"])
    xs = _mapped_indices(width, grid["phase_x"], grid["cell_width"])
    with Image.open(output) as image:
        return np.asarray(image.convert("RGB"))[ys[:, None], xs[None, :]]


def _extend_foreground(rgb: np.ndarray, mask: np.ndarray) -> np.ndarray:
    """Pad the colours with the nearest foreground before the RGB-only CLI reads them."""
    _, labels = cv2.distanceTransformWithLabels(
        (~mask).astype(np.uint8), cv2.DIST_L2, cv2.DIST_MASK_5, labelType=cv2.DIST_LABEL_PIXEL,
    )
    colours = np.zeros((int(labels.max()) + 1, 3), np.uint8)
    colours[labels[mask]] = rgb[mask]
    return colours[labels]


def recolour(
    picked: np.ndarray, source_frames: list[np.ndarray], masks: list[np.ndarray],
    origin: tuple[float, float], step: float,
) -> None:
    """Recolour the chosen frames in place while preserving alpha and edge pixels."""
    binary = executable()
    height, width = picked.shape[1:3]
    x0, y0 = origin
    # Keep the original video samples on a regular working grid with exactly eight
    # samples per output cell, then map the CLI's fitted phase back to our grid.
    xs = (x0 + (np.arange(width * CELL_SIZE) + .5) * step / CELL_SIZE).astype(np.float32) - .5
    ys = (y0 + (np.arange(height * CELL_SIZE) + .5) * step / CELL_SIZE).astype(np.float32) - .5
    mx, my = np.meshgrid(xs, ys)
    with TemporaryDirectory(prefix="pixelpipe-pusher-") as scratch:
        directory = Path(scratch)
        for i, (frame, mask, result) in enumerate(zip(source_frames, masks, picked, strict=True), 1):
            interior = interior_pixels(result[..., 3] > 0)
            if not interior.any():
                continue
            rgb = cv2.cvtColor(cv2.remap(frame, mx, my, cv2.INTER_NEAREST), cv2.COLOR_BGR2RGB)
            foreground = cv2.remap(mask.astype(np.uint8), mx, my, cv2.INTER_NEAREST) > 0
            if not foreground.any():
                continue
            source, output = directory / f"source-{i}.png", directory / f"result-{i}.png"
            try:
                Image.fromarray(_extend_foreground(rgb, foreground)).save(source)
                sampled = _sample_frame(binary, source, output, width, height)
            except subprocess.TimeoutExpired as exc:
                raise PixelPusherError(f"Pixel Pusher 处理第 {i} 帧超时。") from exc
            except (OSError, subprocess.CalledProcessError, ValueError, KeyError, IndexError) as exc:
                raise PixelPusherError(f"Pixel Pusher 无法处理第 {i} 帧。") from exc
            result[interior, :3] = sampled[interior]
