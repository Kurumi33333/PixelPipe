"""Asset templates -> character -> matrix -> fill -> review -> anchor (handbook §21)."""
import json
import shutil
import time

import pytest

from conftest import BENCH_RAW, FZ2_RAW

P = "/api/projects/t_echo"


def _cell(detail, clip, direction):
    return next(c for c in detail["cells"] if c["clip"] == clip and c["direction"] == direction)


def test_templates_expand_to_slots(client):
    t = client.get(f"{P}/templates").json()
    assert set(t) == {"main_character", "small_creature"}
    assert len(t["main_character"]["slots"]) == 16  # 3 clips x 4 dirs + 4 battle clips x east
    assert len(t["small_creature"]["slots"]) == 2


def test_create_character_builds_matrix(client, tmp_projects):
    r = client.post(f"{P}/characters", json={"id": "hero", "name": "勇者", "template": "main_character", "idea": "a cheerful swordsman"})
    assert r.status_code == 200, r.text
    d = r.json()
    assert d["progress"] == {"approved": 0, "total": 16, "review": 0, "drawing": 0}
    assert all(c["status"] == "empty" for c in d["cells"])
    assert d["clip_labels"]["walk"] == "行走" and d["anchor_slot"] == {"clip": "walk", "direction": "s"}
    saved = json.loads((tmp_projects / "t_echo" / "characters" / "hero.json").read_text(encoding="utf-8"))
    assert saved["template"] == "main_character" and saved["idea"] == "a cheerful swordsman"

    assert client.post(f"{P}/characters", json={"id": "hero", "name": "x", "template": "main_character"}).status_code == 400
    assert client.post(f"{P}/characters", json={"id": "x1", "name": "x", "template": "nope"}).status_code == 400
    assert client.post(f"{P}/characters", json={"id": "Bad Id", "name": "x", "template": "main_character"}).status_code == 400


def test_bible_draft_and_confirm(client):
    d = client.post(f"{P}/characters/hero/bible/draft").json()
    assert d["bible_status"] == "draft" and d["bible"]["description"] and d["bible"]["key_features"]
    d = client.put(f"{P}/characters/hero/bible", json={"fields": {"description": "a young swordsman with a red scarf"}, "confirm": True}).json()
    assert d["bible_status"] == "confirmed" and d["bible"]["description"] == "a young swordsman with a red scarf"
    spec = client.get(f"{P}/specs/{_cell(d, 'walk', 's')['spec_id']}").json()
    assert "a young swordsman with a red scarf" in spec["prompt"] and "keep identical in every frame" in spec["prompt"]


def test_review_approve_anchor_and_rework(client):
    d = client.get(f"{P}/characters/hero").json()
    walk = _cell(d, "walk", "s")["spec_id"]
    c1 = client.post(f"{P}/specs/{walk}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    c2 = client.post(f"{P}/specs/{walk}/import", json={"path": str(FZ2_RAW)}).json()["candidate"]

    d = client.get(f"{P}/characters/hero").json()
    cell = _cell(d, "walk", "s")
    assert cell["status"] == "review" and cell["to_review"] == 2
    assert cell["show_candidate"]["id"] == c1  # passing candidate shown first
    queue = client.get(f"{P}/review").json()
    assert [q["id"] for q in queue if q["spec_id"] == walk] == [c1, c2]

    d = client.post(f"{P}/characters/hero/anchor", json={"candidate_id": c1}).json()
    cell = _cell(d, "walk", "s")
    assert cell["status"] == "approved" and cell["is_anchor"] and d["anchor_candidate_id"] == c1
    assert d["progress"]["approved"] == 1

    # a second approval in the same cell replaces the first, which goes back to review
    client.post(f"{P}/candidates/{c2}/approve")
    statuses = {c["id"]: c["status"] for c in client.get(f"{P}/specs/{walk}/candidates").json()}
    assert statuses == {c1: "pending", c2: "approved"}
    client.post(f"{P}/candidates/{c1}/approve")

    # rework: reject reasons become fix hints in the next prompt of that cell
    idle = _cell(d, "walk", "n")["spec_id"]
    c3 = client.post(f"{P}/specs/{idle}/import", json={"path": str(FZ2_RAW)}).json()["candidate"]
    client.post(f"{P}/candidates/{c3}/reject", json={"reasons": ["像踏步", "半步/单侧"]})
    d = client.get(f"{P}/characters/hero").json()
    assert _cell(d, "walk", "n")["status"] == "rework"
    prompt = client.get(f"{P}/specs/{idle}").json()["prompt"]
    assert "Fix from the last review" in prompt and "no marching" in prompt


def test_fill_queues_open_cells(client, monkeypatch):
    from pixelpipe import generation

    def fake_generate(prompt, images, run_dir, timeout, workdir):
        run_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy(BENCH_RAW, run_dir / "raw_1.png")  # 8 frames: wrong for 4/6-frame creature clips
        return {"status": "done", "images": [str(run_dir / "raw_1.png")], "elapsed_s": 0.0}

    monkeypatch.setattr(generation, "generate", fake_generate)
    client.post(f"{P}/characters", json={"id": "moss", "name": "苔绒团", "template": "small_creature"})
    r = client.post(f"{P}/characters/moss/fill", json={"per_cell": 1}).json()
    assert r == {"cells": 2, "draws": 2, "generations": r["generations"]}

    deadline = time.time() + 120
    while time.time() < deadline:
        d = client.get(f"{P}/characters/moss").json()
        if all(c["status"] not in ("empty", "drawing") for c in d["cells"]):
            break
        time.sleep(0.5)
    # frame-count mismatch -> conversion error -> cell needs rework (a later fill retries it)
    assert [c["status"] for c in d["cells"]] == ["rework", "rework"]


def test_real_generation_is_disabled_in_tests():
    import pytest

    from pixelpipe import generation

    with pytest.raises(RuntimeError, match="disabled"):
        generation.generate("x", [], None, 1, None)


def test_weekly_quota_guard_blocks_draws(client, monkeypatch):
    from pixelpipe import generation

    monkeypatch.setattr(generation, "quota_snapshot", lambda session_file=None: {"weekly_pct": 90.0})
    monkeypatch.setenv("PIXELPIPE_WEEKLY_LIMIT_PCT", "85")
    client.post(f"{P}/characters", json={"id": "capped", "name": "额度测试", "template": "small_creature"})
    r = client.post(f"{P}/characters/capped/fill", json={"per_cell": 1})
    assert r.status_code == 409 and "85" in r.json()["detail"]
    assert client.get("/api/status").json()["weekly_limit_pct"] == 85

    with pytest.raises(generation.QuotaExceeded):  # queued draws are re-checked when they start
        generation.generate("x", [], None, 1, None)

    monkeypatch.setenv("PIXELPIPE_WEEKLY_LIMIT_PCT", "95")
    with pytest.raises(RuntimeError, match="disabled"):  # under the limit: the test safety net still holds
        generation.generate("x", [], None, 1, None)
