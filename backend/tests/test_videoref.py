"""Motion reference from a generated walk video: period detection, reference grid, Flow prompt endpoints."""
import math
from pathlib import Path

import numpy as np
import pytest

from pixelpipe.imaging.videoref import extract_reference


def _walk_video(path: Path, period: float = 20.0, frames: int = 120, size=(320, 240)) -> None:
    cv2 = pytest.importorskip("cv2")
    w = cv2.VideoWriter(str(path), cv2.VideoWriter_fourcc(*"mp4v"), 24, size)
    for t in range(frames):
        f = np.full((size[1], size[0], 3), (200, 120, 235), np.uint8)   # flat pink, BGR
        cx, ph = size[0] // 2, 2 * math.pi * t / period
        cv2.rectangle(f, (cx - 12, 70), (cx + 12, 130), (40, 60, 160), -1)           # torso
        cv2.circle(f, (cx, 55), 14, (90, 130, 200), -1)                              # head
        for sign, col in ((1, (30, 90, 30)), (-1, (160, 60, 20))):                    # two legs in antiphase
            fx = int(cx + sign * 32 * math.sin(ph))
            cv2.line(f, (cx, 130), (fx, 215), col, 9)
        w.write(f)
    w.release()


def test_extract_reference_finds_period_and_grid(tmp_path):
    video = tmp_path / "walk.mp4"
    _walk_video(video, period=20.0)
    grid, info = extract_reference(video)
    assert abs(info["period"] - 20.0) < 1.5
    assert grid.size == (1536, 1024) and len(info["frames"]) == 8
    a = np.asarray(grid)
    magenta = (a == (255, 0, 255)).all(2)
    assert 0.8 < magenta.mean() < 0.99     # a small figure on magenta, not an empty or a full sheet
    # the eight frames sample one loop: the last is a step before the first repeats
    steps = np.diff(info["frames"])
    assert steps.min() >= 2 and steps.max() <= 4


def test_flow_endpoints_and_video_ref_in_prompt(client, tmp_path):
    video = tmp_path / "walk.mp4"
    _walk_video(video)
    pid = "t_echo"
    client.post(f"/api/projects/{pid}/characters/sync")
    sp = client.post(f"/api/projects/{pid}/specs", json={"character_id": "adventurer", "clip": "walk", "direction": "e"}).json()
    sid = sp["id"]
    r = client.get(f"/api/projects/{pid}/specs/{sid}/flow")
    assert r.status_code == 200
    body = r.json()
    assert "flat solid pink" in body["prompt"] and "facing right" in body["prompt"]
    assert body["video_ref"] is None
    assert client.get(f"/api/projects/{pid}/specs/{sid}/video_ref.png").status_code == 404
    assert "Motion reference" not in client.get(f"/api/projects/{pid}/specs/{sid}").json()["prompt"]

    bad = client.post(f"/api/projects/{pid}/specs/{sid}/video", json={"path": str(tmp_path / "nope.mp4")})
    assert bad.status_code == 400
    ok = client.post(f"/api/projects/{pid}/specs/{sid}/video", json={"path": str(video)})
    assert ok.status_code == 200 and ok.json()["candidate"] is None
    assert client.get(f"/api/projects/{pid}/specs/{sid}/video_ref.png").headers["content-type"] == "image/png"
    spec = client.get(f"/api/projects/{pid}/specs/{sid}").json()
    assert spec["video_ref"] is True and "Motion reference" in spec["prompt"]
    assert client.get(f"/api/projects/{pid}/specs/{sid}/flow").json()["video_ref"]


def test_direct_import_makes_a_candidate(client, tmp_path):
    video = tmp_path / "walk.mp4"
    _walk_video(video)
    client.post("/api/projects/t_echo/characters/sync")
    sp = client.post("/api/projects/t_echo/specs", json={"character_id": "adventurer", "clip": "walk", "direction": "w"}).json()
    r = client.post(f"/api/projects/t_echo/specs/{sp['id']}/video", json={"path": str(video), "direct": True})
    assert r.status_code == 200 and isinstance(r.json()["candidate"], int)
