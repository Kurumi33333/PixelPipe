"""The video route (§116): Flow log lines become stages; real-pixel frames become a sheet the normal conversion accepts."""
from pathlib import Path

import numpy as np
import pytest

from pixelpipe import flow_video_account, flowpoints, videojob
from pixelpipe.config import REPO_ROOT
from pixelpipe.imaging import obs_key, pixel_pusher, videoframes
from pixelpipe.imaging.convert import convert_sheet, convert_video_sheet
from pixelpipe.imaging.video_views import split_view_frames
from pixelpipe.imaging.videoframes import STAGES as FRAME_STAGES
from pixelpipe.imaging.videoframes import VideoError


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


def test_video_cut_merges_near_colours_and_keeps_distinct_colours_and_alpha(monkeypatch):
    image = np.full((40, 40, 3), (255, 0, 255), np.uint8)
    image[8:32, 8:32] = (65, 130, 197)
    cols = np.empty((48, 1, 4, 3), np.uint8)
    cols[:, 0, 0] = (65, 130, 197)
    cols[:, 0, 1] = (19, 7, 53)
    cols[:, 0, 2:] = (65, 130, 197)
    cols[4, 0, 2] = (72, 137, 204)  # OKLab distance 0.022 from the dominant colour
    alpha = np.ones(cols.shape[:3], dtype=bool)
    alpha[47, 0, 0] = False
    monkeypatch.setattr(videoframes, "_sample", lambda ims, *args: (cols, alpha) if len(ims) == 48 else (cols[[4, 47]], alpha[[4, 47]]))
    frames, info = videoframes.video_to_frames([image] * 48, frames=2, loop=False)
    assert info["picked"] == [4, 47]
    assert info["chroma_key_method"] == "obs"
    assert frames[0].tolist() == [[[197, 130, 65, 255], [53, 7, 19, 255], [197, 130, 65, 255], [197, 130, 65, 255]]]
    assert frames[1].tolist() == [[[0, 0, 0, 0], [53, 7, 19, 255], [197, 130, 65, 255], [197, 130, 65, 255]]]


def test_obs_key_rejects_background_and_reduces_spill():
    magenta = np.array([226, 19, 246])
    frame = np.full((27, 27, 3), magenta, np.uint8)
    frame[6:21, 6:21] = (50, 150, 220)
    frame[9:18, 9:18] = (95, 51, 155)
    clean, alpha = obs_key.key_frame(frame, magenta)

    assert obs_key.supports(magenta)
    assert not obs_key.supports(np.array([106, 107, 106]))
    assert alpha[1, 1] == 0
    assert alpha[7, 7] > .5
    assert int(clean[13, 13, 0]) - int(clean[13, 13, 1]) < 95 - 51


def test_pixel_pusher_padding_contains_no_trashed_rgb():
    rgb = np.array([[[247, 19, 227], [222, 150, 50], [247, 19, 227], [40, 74, 96]]], np.uint8)
    matte = np.array([[False, True, False, True]])
    prepared = pixel_pusher._extend_foreground(rgb, matte)
    np.testing.assert_array_equal(prepared[matte], rgb[matte])
    assert set(map(tuple, prepared[~matte])) <= set(map(tuple, rgb[matte]))


def test_video_sheet_keeps_sampled_rgb_and_explicit_alpha():
    key = (255, 0, 255)
    frame = np.zeros((5, 5, 4), np.uint8)
    frame[1:4, 1:4] = (197, 130, 65, 255)
    frame[1, 1] = (200, 40, 200, 255)  # looks like the chroma key, but was sampled as foreground
    sheet = videojob.frames_to_sheet([frame], (1, 1), key)
    conv = convert_video_sheet(sheet, key, (1, 1), palette=np.array([[15, 12, 10], [200, 140, 80]]))
    np.testing.assert_array_equal(conv.frames[0], frame[1:4, 1:4])


def test_prompt_follows_reference_only_when_given():
    from pixelpipe.config import Project
    from pixelpipe.prompts import compile_video_prompt

    p = Project("v", Path("."), {"generation": {"chroma_key": "#FF00FF", "canvas": [1536, 1024]}, "art": {"style_tags": "pixel art"}})
    assert "reference video" not in compile_video_prompt(p, "e", "walk")
    assert "reference video" in compile_video_prompt(p, "e", "walk", "Figure walking in place")
    # the look comes only from the first image: no design words in the video prompt (§135)
    assert not any(w in compile_video_prompt(p, "e").lower() for w in ("chibi", "backpack", "hair", "proportions"))
    assert videojob.DEFAULT_REF is None and videojob.DEFAULT_SECONDS == 4


def test_video_account_settings_and_balances_are_separate(client, monkeypatch, tmp_path):
    monkeypatch.setattr(videojob, "REAL", True)
    monkeypatch.setattr(flow_video_account, "SETTINGS", tmp_path / "account.json")
    monkeypatch.setattr(flowpoints, "LOG", tmp_path / "points.jsonl")
    flowpoints.record_job(1, 3, 100)
    flowpoints.record_job(2, 3, 20, "browser:2")
    url = "/api/flow/video-account"
    project = "b01b4b18-6e29-4872-9706-df96b16b2731"
    assert client.get("/api/status").json()["flow"]["balance"] == 100
    monkeypatch.setattr(videojob, "_account_window", None)
    assert client.put(url, json={"active": "browser"}).status_code == 409
    monkeypatch.setattr(videojob, "selected_flow_account", lambda: {"account": "2", "project": project})
    response = client.put(url, json={"active": "browser"})
    assert response.json() == {"active": "browser", "account": "2", "project": project}
    assert client.get("/api/status").json()["flow"]["balance"] == 20
    assert client.put(url, json={"active": "primary"}).status_code == 200
    assert client.get("/api/status").json()["flow"]["balance"] == 100
    opened = []
    monkeypatch.setattr(videojob, "open_flow_account_window", lambda: opened.append(True))
    assert client.post(f"{url}/login").status_code == 422
    assert client.post(f"{url}/login", json={"account": "browser"}).json() == {"opened": True}
    assert opened == [True]


def test_selected_browser_account_still_obeys_shared_cooldown(monkeypatch, tmp_path):
    import time

    monkeypatch.setattr(videojob, "_rejected_until", lambda: time.time() + 60)

    def unexpected_launch(*args, **kwargs):
        pytest.fail("a paused job must not start the browser")

    monkeypatch.setattr(videojob.subprocess, "Popen", unexpected_launch)
    with pytest.raises(videojob.FlowFailed) as exc:
        videojob._run_real(tmp_path / "reference.png", "prompt", tmp_path / "video.mp4", None, lambda *args: None,
                           video_account={"active": "browser", "account": "2", "project": "b01b4b18-6e29-4872-9706-df96b16b2731"})
    assert exc.value.code == "COOLDOWN"


@pytest.mark.parametrize(("route", "payload"), [("draw", {"engine": "flow_image"}), ("draw-video", {})])
def test_draw_checks_cooldown_before_enqueueing(client, monkeypatch, route, payload):
    import time
    from types import SimpleNamespace

    from pixelpipe import api_draws

    until = time.time() + 60
    queued = []

    def draw(*args):
        queued.append(args[-1])
        return [42]

    monkeypatch.setattr(videojob, "REAL", True)
    monkeypatch.setattr(videojob, "_rejected_until", lambda: until)
    monkeypatch.setattr(api_draws, "wb", lambda pid: SimpleNamespace(draw=draw, draw_video=draw))
    url = f"/api/projects/echo/specs/1/{route}"
    response = client.post(url, json=payload)
    assert response.status_code == 409
    detail = response.json()["detail"]
    assert detail["code"] == "FLOW_COOLDOWN" and detail["until"] == until
    assert 0 < detail["remaining_seconds"] <= 60
    assert not queued

    assert client.post(url, json={**payload, "confirmed_cooldown_until": until}).json() == {"generations": [42]}
    assert queued == [until]


def test_confirmed_retry_only_applies_to_the_same_cooldown(monkeypatch, tmp_path):
    import json
    import time
    from types import SimpleNamespace

    until = time.time() + 60
    monkeypatch.setattr(videojob, "REAL_STATE", tmp_path / "flow-state.json")
    monkeypatch.setattr(videojob, "BACKOFF_S", 120)
    videojob.REAL_STATE.write_text(json.dumps({"rejected_until": until}), encoding="utf-8")
    launches = []

    def rejected(*args, **kwargs):
        launches.append(True)
        return SimpleNamespace(stdout=['{"ok":false,"code":"FAILED","error":"unusual activity"}'], wait=lambda: None)

    monkeypatch.setattr(videojob.subprocess, "Popen", rejected)
    def run(confirmed_until):
        return videojob._run_real_job([], tmp_path / "prompt.md", tmp_path / "out.png", lambda *args: None, 5,
                                      confirmed_cooldown_until=confirmed_until)

    with pytest.raises(videojob.FlowFailed, match="FAILED: unusual activity"):
        run(until)
    with pytest.raises(videojob.FlowCooldown) as exc:
        run(until)
    assert exc.value.until > until
    assert launches == [True]


def test_flow_account_picker_reads_only_project_visits_from_this_session(tmp_path):
    import runpy
    import sqlite3
    from contextlib import closing

    script = runpy.run_path(str(REPO_ROOT / "scripts" / "flow" / "login.py"))
    profile = tmp_path / "Default"
    profile.mkdir()
    start = 100.0
    cutoff = int((start + script["CHROME_EPOCH_OFFSET"]) * 1_000_000)
    project = "b01b4b18-6e29-4872-9706-df96b16b2731"
    with closing(sqlite3.connect(profile / "History")) as db:
        db.executescript("CREATE TABLE urls (id INTEGER, url TEXT); CREATE TABLE visits (url INTEGER, visit_time INTEGER);")
        db.executemany("INSERT INTO urls VALUES (?, ?)", [
            (1, f"https://flow.google.com/project/{project}"),
            (2, f"https://flow.google.com/u/2/project/{project}"),
            (3, f"https://example.org/u/3/project/{project}"),
            (4, "https://flow.google.com/u/1/"),
        ])
        db.executemany("INSERT INTO visits VALUES (?, ?)", [(1, cutoff - 1), (2, cutoff + 1), (3, cutoff + 2), (4, cutoff + 3)])
        db.commit()
    assert script["flow_selection"](tmp_path, start) == {"account": "2", "project": project}
    assert script["flow_selection"](tmp_path, start + 1) is None


def test_video_split_centers_each_track_with_one_offset_for_the_whole_clip():
    key = (255, 0, 255)
    frames = []
    for step in (0, 8):
        frame = np.full((100, 240, 3), key, np.uint8)
        frame[25:75, 16 + step:44 + step] = (20, 20, 210)
        frame[22:78, 92:123] = (20, 210, 20)
        frame[25:75, 181:221] = (210, 20, 20)
        frames.append(frame)

    left, middle, right = split_view_frames(frames, 3)
    for clip, color in zip((left, middle, right), ((20, 20, 210), (20, 210, 20), (210, 20, 20))):
        mask = [np.any(frame != key, axis=-1) for frame in clip]
        assert all(np.all(frame[fg] == color) for frame, fg in zip(clip, mask))
        y, x = np.where(np.any(mask, axis=0))
        assert abs((x.min() + x.max() + 1) - clip[0].shape[1]) <= 1
        assert abs((y.min() + y.max() + 1) - clip[0].shape[0]) <= 1
    x_positions = [np.where(np.any(frame != key, axis=-1))[1].min() for frame in left]
    assert x_positions[1] - x_positions[0] == 8

    frames[1][25:75, 42:96] = (20, 20, 210)
    with pytest.raises(VideoError, match="未能分离"):
        split_view_frames(frames, 3)


def test_three_view_flow_job_uses_the_design_and_creates_independent_candidates(client, reserve, monkeypatch, tmp_path):
    from contextlib import nullcontext

    import cv2
    from PIL import Image

    from pixelpipe.imaging.sheetcheck import view_boxes
    from pixelpipe.workbench import get_workbench

    base = "/api/projects/t_echo"
    character = "flow_three"
    reserve("t_echo", character)
    response = client.post(f"{base}/characters", json={"id": character, "name": "Three directions", "template": "main_character"})
    assert response.status_code == 200, response.text
    wb = get_workbench("t_echo")
    bg = (255, 0, 255)
    sheet = np.full((100, 260, 3), bg, np.uint8)
    for x, color in zip((20, 80, 140, 200), ((210, 55, 45), (45, 150, 35), (255, 236, 30), (30, 55, 220))):
        sheet[15:85, x:x + 36] = color
    source = tmp_path / "four-views.png"
    Image.fromarray(sheet).save(source)
    detail = wb.import_sheet(character, source)
    monkeypatch.setattr(videojob, "REAL", True)
    monkeypatch.setattr(videojob, "REAL_STATE", tmp_path / "flow-state.json")
    monkeypatch.setattr(flow_video_account, "SETTINGS", tmp_path / "account.json")
    project = "b01b4b18-6e29-4872-9706-df96b16b2731"
    selected_account = flow_video_account.save({"account": "2", "project": project})

    calls = []

    def flow(image, prompt, out, ref, *, on_stage, slot, **settings):
        calls.append(settings)
        assert settings == {"aspect": "16:9", "seconds": 3, "video_account": selected_account, "resolution": "720p"}
        assert "面朝观众" in prompt and "面朝左" in prompt and "背对观众" in prompt and "洋红" in prompt
        with Image.open(image) as ref_image:
            assert len(view_boxes(ref_image, bg)) == 3
            assert not np.any(np.all(np.asarray(ref_image) == (255, 236, 30), axis=2))
        writer = cv2.VideoWriter(str(out), cv2.VideoWriter_fourcc(*"mp4v"), 24, (320, 180))
        assert writer.isOpened()
        for i in range(60):
            frame = np.full((180, 320, 3), bg, np.uint8)
            for x, color in zip((36, 141, 246), ((35, 65, 220), (35, 155, 60), (220, 65, 35))):
                frame[42:132, x:x + 39] = color
                frame[39:66, x + 6:x + 33] = (28, 35, 42)
                frame[72 + (i % 6) * 3:84 + (i % 6) * 3, x + 33:x + 46] = (225, 210, 195)
            writer.write(frame)
        writer.release()
        return {}

    monkeypatch.setattr(wb, "_enqueue_jobs", lambda *args, **kwargs: None)
    monkeypatch.setattr(videojob, "run_flow", flow)
    monkeypatch.setattr(videojob, "flow_slot", lambda: nullcontext(0))
    monkeypatch.setattr(flowpoints, "record_job", lambda *args: None)
    cells = {c["direction"]: c["spec_id"] for c in detail["cells"] if c["clip"] == "hurt"}
    assert set(cells) == {"s", "w", "n"}
    endpoint = f"{base}/specs/{cells['w']}/draw-video"
    assert client.post(endpoint, json={"resolution": "1080p"}).status_code == 422
    response = client.post(endpoint, json={"n": 1, "resolution": "720p"})
    assert response.status_code == 200, response.text
    gen_id, = response.json()["generations"]
    queued = wb.character_detail(character)
    assert queued["progress"]["drawing"] == 1
    assert all(c["pending_draws"] == 1 for c in queued["cells"] if c["clip"] == "hurt")
    assert set(next(g for g in wb.generations_list() if g["id"] == gen_id)["spec_ids"]) == set(cells.values())
    assert client.post(f"{base}/specs/{cells['n']}/draw-video", json={"n": 1}).status_code == 400
    flow_video_account.save()

    wb.run_video(gen_id)
    job = wb.db.one("SELECT status, error FROM generations WHERE id = ?", gen_id)
    assert job["status"] == "done", job
    assert len(calls) == 1
    candidates = wb.db.all("SELECT * FROM candidates WHERE generation_id = ?", gen_id)
    assert {c["spec_id"] for c in candidates} == set(cells.values())
    assert all("conversion" in c["report"] for c in candidates), [c["report"] for c in candidates]
    cross = cv2.getStructuringElement(cv2.MORPH_CROSS, (3, 3))
    for candidate in candidates:
        frames = wb._frames(candidate)
        edges = []
        for frame in frames:
            alpha = frame[..., 3] > 0
            interior = cv2.erode(alpha.astype(np.uint8), cross, borderValue=0).astype(bool)
            edges.append(frame[alpha & ~interior, :3])
        assert len(np.unique(np.concatenate(edges), axis=0)) == 1
    left = next(c for c in candidates if c["spec_id"] == cells["w"])
    wb.set_loop(left["id"], 3, 15)
    assert wb.loop_info(left["id"])["manual"] is True
    assert all(not wb.loop_info(c["id"])["manual"] for c in candidates if c["id"] != left["id"])
    assert len(calls) == 1


def test_flow_image_catalog_fallback_save_and_default_selection(tmp_path):
    from pydantic import ValidationError
    from pixelpipe import flow_image_options

    catalog_file = tmp_path / "flow-image-catalog.json"
    fallback = flow_image_options.load_catalog(catalog_file)
    assert fallback.source == "fallback"
    assert fallback.default_model == "Nano Banana 3"
    assert [m.name for m in fallback.models] == ["Nano Banana 3", "Nano Banana 2.1", "Nano Banana 2 Lite"]

    assert flow_image_options.pick_default_model(["Nano Banana 2 Lite", "Nano Banana 2.1", "Nano Banana 3"]) == "Nano Banana 3"
    assert flow_image_options.FlowImageOptions(model="  Nano Banana 4  ").model == "Nano Banana 4"
    with pytest.raises(ValidationError):
        flow_image_options.FlowImageOptions(model="   ")

    first = flow_image_options.save_catalog(
        [
            {"name": "Nano Banana 2 Lite", "thinking": False},
            {"name": "Nano Banana 3", "thinking": True},
        ],
        current_model="Nano Banana 3",
        path=catalog_file,
    )
    assert first.source == "live"
    assert first.default_model == "Nano Banana 3"

    merged = flow_image_options.save_catalog(
        ["Nano Banana 2 Lite", "Nano Banana 3", "Nano Banana 2.1"],
        path=catalog_file,
    )
    by_name = {m.name: m.thinking for m in merged.models}
    assert by_name == {"Nano Banana 2 Lite": False, "Nano Banana 3": True, "Nano Banana 2.1": None}
    assert flow_image_options.load_catalog(catalog_file).models == merged.models


def test_flow_image_catalog_status_and_sync_endpoint(client, monkeypatch, tmp_path):
    from pixelpipe import flow_image_options

    catalog_file = tmp_path / "flow-image-catalog.json"
    monkeypatch.setattr(flow_image_options, "CATALOG_PATH", catalog_file)
    monkeypatch.setattr(videojob, "REAL", True)

    status_res = client.get("/api/status")
    assert status_res.status_code == 200
    assert status_res.json()["flow_image_catalog"]["default_model"] == "Nano Banana 3"

    synced = flow_image_options.save_catalog(
        [
            {"name": "Nano Banana 2 Lite", "thinking": False},
            {"name": "Nano Banana 3", "thinking": True},
        ],
        current_model="Nano Banana 3",
        path=catalog_file,
    ).model_dump()
    monkeypatch.setattr(videojob, "sync_flow_image_models", lambda: synced)

    sync_res = client.post("/api/flow/image-models/sync")
    assert sync_res.status_code == 200
    assert sync_res.json()["source"] == "live"
    assert [m["name"] for m in sync_res.json()["models"]] == ["Nano Banana 2 Lite", "Nano Banana 3"]


def test_idle_flow_template_and_prompt_lock_closed_legs():
    from PIL import Image
    from pixelpipe.wb_flow_image import _build_flow_prompt, flow_image_guide_info

    for tpl_name, src_name, src_cell, head_y, split_y in (
        ("idle_s.png", "walk_s.png", (0, 1), 39, 70),
        ("idle_n.png", "walk_n.png", (0, 1), 39, 70),
        ("idle_w.png", "walk_w.png", (0, 0), 37, 68),
    ):
        idle_im = Image.open(REPO_ROOT / "backend" / "assets" / "flow" / tpl_name).convert("RGB")
        src_im = Image.open(REPO_ROOT / "backend" / "assets" / "flow" / src_name).convert("RGB")
        assert idle_im.size == (288, 96)

        idle_arr = np.array(idle_im)
        r, c = src_cell
        src_ref = np.array(src_im)[r * 96:(r + 1) * 96, c * 96:(c + 1) * 96]
        cells = [idle_arr[:, i * 96:(i + 1) * 96] for i in range(3)]
        for cell in cells:
            np.testing.assert_array_equal(cell[split_y:], src_ref[split_y:])
            np.testing.assert_array_equal(cell[:head_y - 4], src_ref[:head_y - 4])
        assert np.any(cells[0][head_y - 4:split_y] != cells[1][head_y - 4:split_y])
        assert np.any(cells[1][head_y - 4:split_y] != cells[2][head_y - 4:split_y])

    cols, rows = flow_image_guide_info("idle", "s")["layout"]
    prompt = _build_flow_prompt("idle", "s", cols, rows)
    assert "第 1 帧严格对齐第二张参考图" in prompt
    assert "腰带以下" in prompt
    assert "呼吸起伏集中在胸口" in prompt
    assert "严禁三帧画成完全一样的静止图" in prompt


def test_g5_motion_rejects_static_idle_loop():
    from pixelpipe.imaging.gates import LOOP, g5_motion

    cfg = {"smooth_mean": 12.0, "smooth_max": 18.0, "hold_step": 0.5, "loop_min_step": 0.25}
    v_static, d_static = g5_motion({"mean_step": 0.03, "max_step": 0.05, "steps": [0.05, 0.05, 0.0]}, cfg, profile=LOOP)
    assert v_static == "fail" and d_static["static"] is True

    v_ok, d_ok = g5_motion({"mean_step": 1.8, "max_step": 2.5, "steps": [2.5, 2.5, 0.4]}, cfg, profile=LOOP)
    assert v_ok == "pass" and "static" not in d_ok


def test_wait_for_images_counts_only_new_tiles(monkeypatch):
    import asyncio
    import sys

    scripts_flow = str(REPO_ROOT / "scripts" / "flow")
    if scripts_flow not in sys.path:
        sys.path.insert(0, scripts_flow)
    from flowpy import image as flow_image

    polls = iter([
        [{"id": "/new1", "text": ""}, {"id": "/old1", "text": ""}, {"id": "/old2", "text": ""}],
        [{"id": "/new2", "text": ""}, {"id": "/new1", "text": ""}, {"id": "/old1", "text": ""}],
    ])

    async def fake_read_tiles(page):
        return next(polls)

    class DummyPage:
        async def wait_for_timeout(self, ms):
            return None

    async def fake_submit():
        return None

    monkeypatch.setattr(flow_image, "read_tiles", fake_read_tiles)
    baseline = [{"id": "/old1", "text": ""}, {"id": "/old2", "text": ""}]
    res = asyncio.run(flow_image.wait_for_images(DummyPage(), 2, fake_submit, baseline, agent=False))
    assert res == {"ok": True, "ids": ["/new2", "/new1"], "failed": 0}


def test_flow_full_res_image_candidates():
    import sys

    scripts_flow = str(REPO_ROOT / "scripts" / "flow")
    if scripts_flow not in sys.path:
        sys.path.insert(0, scripts_flow)
    from flowpy import image as flow_image

    src = "https://lh3.googleusercontent.com/abc/def=s512-rw"
    assert flow_image._full_res_image_candidates(src) == [
        "https://lh3.googleusercontent.com/abc/def=s0-rp",
        "https://lh3.googleusercontent.com/abc/def=s0",
        src,
    ]
    plain = "https://example.com/image.png"
    assert flow_image._full_res_image_candidates(plain) == [plain]
