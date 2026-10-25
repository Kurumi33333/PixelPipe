"""Asset templates -> character -> matrix -> fill -> review -> anchor (handbook §21)."""
import json
import shutil
import time

from conftest import BENCH_RAW, FZ2_RAW

P = "/api/projects/t_echo"


def _cell(detail, clip, direction):
    return next(c for c in detail["cells"] if c["clip"] == clip and c["direction"] == direction)


def test_templates_expand_to_slots(client):
    t = client.get(f"{P}/templates").json()
    assert set(t) == {"env_prop", "main_character", "small_creature"}
    assert len(t["main_character"]["slots"]) == 32  # the four views + 7 clips x 4 directions
    assert len(t["small_creature"]["slots"]) == 2
    assert len(t["env_prop"]["slots"]) == 1


def test_create_character_builds_matrix(client, tmp_projects, reserve):
    # nothing is built without a roster entry: the roster reserves the place first
    nope = client.post(f"{P}/characters", json={"id": "hero", "name": "勇者", "template": "main_character"})
    assert nope.status_code == 400 and "asset roster" in nope.json()["detail"]
    reserve("t_echo", "hero", "勇者")
    r = client.post(f"{P}/characters", json={"id": "hero", "name": "勇者", "template": "main_character", "idea": "a cheerful swordsman"})
    assert r.status_code == 200, r.text
    d = r.json()
    assert d["progress"] == {"approved": 0, "total": 32, "review": 0, "drawing": 0}
    assert all(c["status"] == "empty" for c in d["cells"])
    assert d["clip_labels"]["walk"] == "行走" and d["anchor_slot"] == {"clip": "walk", "direction": "s"}
    saved = json.loads((tmp_projects / "t_echo" / "characters" / "hero.json").read_text(encoding="utf-8"))
    assert saved["template"] == "main_character" and saved["idea"] == "a cheerful swordsman"

    assert client.post(f"{P}/characters", json={"id": "hero", "name": "x", "template": "main_character"}).status_code == 400
    assert client.post(f"{P}/characters", json={"id": "x1", "name": "x", "template": "nope"}).status_code == 400
    assert client.post(f"{P}/characters", json={"id": "Bad Id", "name": "x", "template": "main_character"}).status_code == 400


def test_bible_draft_and_confirm(client):
    assert client.post(f"{P}/characters/hero/bible/draft").status_code in (404, 405)   # no Agent drafting any more
    d = client.put(f"{P}/characters/hero/bible", json={"fields": {"sheet_prompt": "a young swordsman with a red scarf"}, "confirm": True}).json()
    assert d["bible_status"] == "confirmed" and d["bible"]["sheet_prompt"] == "a young swordsman with a red scarf"
    spec = client.get(f"{P}/specs/{_cell(d, 'walk', 's')['spec_id']}").json()
    assert "a young swordsman with a red scarf" in spec["prompt"] and "keep identical in every frame" not in spec["prompt"]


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


def test_fill_queues_open_cells(client, monkeypatch, reserve):
    from pixelpipe import generation

    def fake_generate(prompt, images, run_dir, timeout, workdir, engine="codex"):
        run_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy(BENCH_RAW, run_dir / "raw_1.png")  # 8 frames: wrong for 4/6-frame creature clips
        return {"status": "done", "images": [str(run_dir / "raw_1.png")], "elapsed_s": 0.0}

    monkeypatch.setattr(generation, "generate", fake_generate)
    reserve("t_echo", "moss", "苔绒团", "small_creature")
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


def test_views_are_redrawn_from_the_sheet_and_gate_the_motions(client, monkeypatch, reserve):
    """Order of work: design sheet -> four views (one draw of all four from the sheet, cut into the four cells) -> motions (view of
    their direction)."""
    import time

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    monkeypatch.setenv("PIXELPIPE_FAKE_PROFILE", "good")
    reserve("t_echo", "vw", "视角者")
    d = client.post(f"{P}/characters", json={"id": "vw", "name": "视角者", "template": "main_character", "idea": "a lantern keeper in a grey coat"}).json()
    views = [c for c in d["cells"] if c["clip"] == "view"]
    assert sorted(c["direction"] for c in views) == ["e", "n", "s", "w"]

    # without an approved sheet nothing can be filled, and a single view cannot be drawn
    assert client.post(f"{P}/characters/vw/fill", json={"per_cell": 1}).json()["cells"] == 0
    assert client.post(f"{P}/specs/{views[0]['spec_id']}/draw", json={"n": 1}).status_code == 400

    # the view prompt is fixed wording: the sheet is the reference, no character text in it
    prompt = client.get(f"{P}/specs/{views[0]['spec_id']}").json()["prompt"]
    assert "design sheet" in prompt and "lantern keeper" not in prompt and "four times in one row" in prompt
    walk = next(c for c in d["cells"] if c["clip"] == "walk")
    mp = client.get(f"{P}/specs/{walk['spec_id']}").json()["prompt"]
    assert "lantern keeper" not in mp and "the character in the reference image" in mp

    sheets = client.post(f"{P}/characters/vw/sheets", json={"n": 1}).json()["sheets"]
    deadline = time.time() + 120
    while time.time() < deadline and client.get(f"{P}/characters/vw").json()["sheets"][0]["status"] != "done":
        time.sleep(0.3)
    assert client.post(f"{P}/characters/vw/sheets/{sheets[0]}/approve").json()["sheet_id"] == sheets[0]

    # sheet picked: only the four views are fillable, the motions wait for their view; the four views are ONE draw
    r = client.post(f"{P}/characters/vw/fill", json={"per_cell": 1}).json()
    assert r["cells"] == 4 and r["draws"] == 1
    deadline = time.time() + 180
    while time.time() < deadline:
        d = client.get(f"{P}/characters/vw").json()
        if all(c["status"] == "review" for c in d["cells"] if c["clip"] == "view"):
            break
        time.sleep(0.5)
    views = [c for c in d["cells"] if c["clip"] == "view"]
    assert all(c["status"] == "review" for c in views), views
    sets = client.get(f"{P}/characters/vw/view-sets").json()
    assert len(sets) == 1 and sorted(sets[0]["views"]) == ["e", "n", "s", "w"]

    # approving the front view alone opens exactly the south motions, nothing else
    front = next(c for c in views if c["direction"] == "s")
    assert client.post(f"{P}/candidates/{front['show_candidate']['id']}/approve?force=true").status_code == 200
    r = client.post(f"{P}/characters/vw/fill", json={"per_cell": 1}).json()
    south_motions = [c for c in d["cells"] if c["clip"] != "view" and c["direction"] == "s"]
    assert r["cells"] == len(south_motions) > 0

    # adopting the whole row fills the other three views too
    d = client.post(f"{P}/candidates/{sets[0]['views']['n']['id']}/approve-set").json()
    assert all(c["status"] == "approved" for c in d["cells"] if c["clip"] == "view")

    # a motion's references: its own view and its pose guide, nothing else
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    refs = wb._refs(wb.spec(next(c for c in d["cells"] if c["clip"] == "attack" and c["direction"] == "n")["spec_id"]))
    assert [r.name for r in refs] == ["view_n_ref.png", "attack_n_4x2.png"]
