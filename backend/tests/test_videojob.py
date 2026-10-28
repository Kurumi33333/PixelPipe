from pathlib import Path
"""The video route (§116): Flow log lines become stages; real-pixel frames become a sheet the normal conversion accepts."""
import numpy as np

from pixelpipe import videojob
from pixelpipe.imaging.convert import convert_sheet
from pixelpipe.imaging.videoframes import STAGES as FRAME_STAGES


def test_flow_log_lines_map_to_stages():
    f = videojob.flow_stage
    assert f("[flow   4s] project open") == ("prepare", None)
    assert f("[flow  28s] image uploaded: uptest-ec0731d9.png") == ("prepare", None)
    assert f("[flow  30s] settings: 视频 · 720p x1") == ("prepare", None)
    assert f("[flow  35s] submitted") == ("video", None)
    assert f("[flow  60s] progress 45%") == ("video", 45)
    assert f("[flow  90s] done") == ("download", None)
    assert f("[flow  95s] saved x.mp4 (3.4 MB)") is None
    assert f("some other line") is None


def test_stage_order_covers_the_frame_stages():
    keys = videojob.STAGE_KEYS
    assert [k for k in keys if k in FRAME_STAGES] == list(FRAME_STAGES)
    assert keys[0] == "queue" and keys[-1] == "gates"


def test_frames_to_sheet_is_accepted_by_the_conversion():
    rng = np.random.default_rng(1)
    frames = []
    for i in range(8):
        f = np.zeros((40, 24, 4), np.uint8)
        f[4:36, 6 + i % 3:18 + i % 3] = (*rng.integers(40, 200, 3), 255)   # a blob that moves a little
        frames.append(f)
    sheet = videojob.frames_to_sheet(frames, (4, 2), (255, 0, 255))
    conv = convert_sheet(sheet, (255, 0, 255), 8, 16)
    assert len(conv.frames) == 8


def test_prompt_follows_reference_only_when_given():
    from pixelpipe.config import Project
    from pixelpipe.prompts import compile_video_prompt

    p = Project("v", Path("."), {"generation": {"chroma_key": "#FF00FF", "canvas": [1536, 1024]}, "art": {"style_tags": "pixel art"}})
    assert "reference video" not in compile_video_prompt(p, "e", "walk")
    assert "reference video" in compile_video_prompt(p, "e", "walk", "Figure walking in place")
    # the look comes only from the first image: no design words in the video prompt (§135)
    assert not any(w in compile_video_prompt(p, "e").lower() for w in ("chibi", "backpack", "hair", "proportions"))
    assert videojob.DEFAULT_REF is None and videojob.DEFAULT_SECONDS == 4
