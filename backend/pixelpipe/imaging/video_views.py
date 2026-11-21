"""Split a horizontal row of independently animated views before pixel conversion."""
from __future__ import annotations

import cv2
import numpy as np

from .convert import detect_sprites
from .videoframes import VideoError, read_frames, trim_bars


def split_video_views(video: str, count: int) -> list[list[np.ndarray]]:
    frames = trim_bars(read_frames(video))
    if len(frames) < 48:
        raise VideoError("SHORT", f"only {len(frames)} frames in the video")
    return split_view_frames(frames, count)


def split_view_frames(frames: list[np.ndarray], count: int) -> list[list[np.ndarray]]:
    """Use fixed boxes for the whole clip so moving limbs don't cause the figure to jump."""
    h, w = frames[0].shape[:2]
    corners = np.array([frame[[4, 4, -5, -5], [4, -5, 4, -5]] for frame in frames[::8]], dtype=np.float32)
    background = np.median(corners, axis=(0, 1))
    if np.abs(np.median(corners, axis=0) - background).max() > 25:
        raise VideoError("BG", "多方向视频的四角背景颜色不一致")

    occupancy = np.zeros((h, w), dtype=bool)
    kernel = np.ones((3, 3), np.uint8)
    for frame in frames:
        foreground = np.linalg.norm(frame.astype(np.float32) - background, axis=2) > 90
        occupancy |= cv2.morphologyEx(foreground.astype(np.uint8), cv2.MORPH_OPEN, kernel).astype(bool)
    boxes = detect_sprites(occupancy)
    height = max((bottom - top for _, top, _, bottom in boxes), default=0)
    boxes = sorted(box for box in boxes if box[3] - box[1] >= height * .5)
    if len(boxes) != count or any(a[2] >= b[0] for a, b in zip(boxes, boxes[1:])):
        raise VideoError("VIEWS", f"未能分离出 {count} 个互不遮挡的方向，请检查原视频中的排列")
    if any(x0 <= 0 or y0 <= 0 or x1 >= w or y1 >= h for x0, y0, x1, y1 in boxes):
        raise VideoError("EDGE", "原视频中有人物碰到画布边缘，可能已被裁切")

    # Keep the source height for the pixel-grid scale estimator. Use the union of all poses as
    # the centring reference so a whole loop gets one translation, including moving one-shots.
    crop_w = max(x1 - x0 for x0, _, x1, _ in boxes) + 24
    crop_h = max(h, max(y1 - y0 for _, y0, _, y1 in boxes) + 18)
    out = []
    for x0, y0, x1, y1 in boxes:
        x = (crop_w - (x1 - x0)) // 2
        y = (crop_h - (y1 - y0)) // 2
        clip = []
        for frame in frames:
            centered = np.empty((crop_h, crop_w, 3), np.uint8)
            centered[:] = background
            centered[y:y + y1 - y0, x:x + x1 - x0] = frame[y0:y1, x0:x1]
            clip.append(centered)
        out.append(clip)
    return out
