"""Asset templates -> character -> matrix -> draw -> review -> anchor (handbook §21)."""
import json
import shutil
import time
from io import BytesIO

import pytest
from conftest import BENCH_RAW, FZ2_RAW
from PIL import Image

P = "/api/projects/t_echo"


def _cell(detail, clip, direction):
    return next(c for c in detail["cells"] if c["clip"] == clip and c["direction"] == direction)


def test_sidebar_steps_show_active_draws_and_errors_on_the_correct_step(client, monkeypatch, reserve):
    from pixelpipe.workbench import _active_character_jobs, get_workbench

    reserve("t_echo", "lights", "状态测试", "small_creature")
    created = client.post(f"{P}/characters", json={"id": "lights", "name": "状态测试", "template": "small_creature"})
    assert created.status_code == 200, created.text
    cid = created.json()["variants"][1]["id"]  # a variant without its own roster entry
    detail = client.get(f"{P}/characters/{cid}").json()
    db = get_workbench("t_echo").db

    def states():
        return next(c["step_states"] for c in client.get(f"{P}/characters?archived=true").json() if c["id"] == cid)

    sheet = db.insert("sheets", character_id=cid, status="queued")
    assert states() == {"sheet": "drawing", "views": "todo", "motions": "todo"}
    db.update("sheets", sheet, status="timeout")
    assert states() == {"sheet": "failed", "views": "todo", "motions": "todo"}
    def search_data():
        return next(c for c in client.get(f"{P}/characters").json() if c["id"] == cid)

    assert search_data()["search_sheets"] == [{"id": sheet, "failed": True}]
    db.update("sheets", sheet, status="done", pick="pending")
    assert sheet in client.get(f"{P}/characters/{cid}").json()["review_sheets"]
    assert {"id": sheet, "failed": False} in search_data()["search_sheets"]
    db.update("sheets", sheet, status="done", pick="approved")
    assert sheet not in client.get(f"{P}/characters/{cid}").json()["review_sheets"]
    db.update("characters", cid, sheet_id=sheet)

    view = _cell(detail, "view", "s")["spec_id"]
    draw = db.insert("generations", spec_id=view, status="running")
    assert states() == {"sheet": "done", "views": "drawing", "motions": "todo"}
    db.update("generations", draw, status="no_image")
    with monkeypatch.context() as processing:
        processing.setitem(_active_character_jobs, ("t_echo", cid), {"views": 1})
        assert states()["views"] == "drawing"
    assert states() == {"sheet": "done", "views": "failed", "motions": "todo"}

    indexed = search_data()
    assert not indexed["search_sheets"]
    assert {c["spec_id"] for c in indexed["search_cells"]} == {c["spec_id"] for c in detail["cells"]}
    assert [c["spec_id"] for c in indexed["search_cells"] if c["failed"]] == [view]

    motion = _cell(detail, "idle", "w")["spec_id"]
    attempt = db.insert("generations", spec_id=motion, status="done")
    candidate = db.insert("candidates", spec_id=motion, generation_id=attempt, raw_path="")
    assert states()["motions"] == "drawing"
    db.update("candidates", candidate, status="error", report={"error": "cannot split frames"})
    assert states()["motions"] == "failed"
    retry = db.insert("generations", spec_id=motion, status="queued")
    assert states()["motions"] == "drawing"
    db.update("generations", retry, status="done")
    db.insert("candidates", spec_id=motion, generation_id=retry, raw_path="", status="rejected", report={})
    assert states()["motions"] == "doing"


def test_templates_expand_to_slots(client):
    t = client.get(f"{P}/templates").json()
    assert set(t) == {"env_prop", "main_character", "small_creature"}
    assert len(t["main_character"]["slots"]) == 32  # the four views + 7 clips x 4 directions
    assert {(s["clip"], s["direction"]) for s in t["small_creature"]["slots"]} == {
        ("view", "s"), ("view", "w"), ("view", "e"), ("view", "n"),
        ("idle", "w"), ("idle", "e"), ("move", "w"), ("move", "e"),
    }
    assert len(t["env_prop"]["slots"]) == 1


def test_create_character_builds_matrix(client, tmp_projects, reserve):
    # nothing is built without a roster entry: the roster reserves the place first
    nope = client.post(f"{P}/characters", json={"id": "hero", "name": "勇者", "template": "main_character"})
    assert nope.status_code == 400 and "asset roster" in nope.json()["detail"]
    reserve("t_echo", "hero", "勇者")
    r = client.post(f"{P}/characters", json={"id": "hero", "name": "勇者", "template": "main_character", "idea": "a cheerful swordsman"})
    assert r.status_code == 200, r.text
    d = r.json()
    assert d["progress"] == {"approved": 0, "total": 24, "review": 0, "drawing": 0}
    assert {c["direction"] for c in d["cells"]} == {"s", "w", "n"}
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
    # motions name no design: the reference view is the only look, the design-sheet words are not repeated
    assert "a young swordsman with a red scarf" not in spec["prompt"] and "the character in the reference image" in spec["prompt"]
    assert "keep identical in every frame" not in spec["prompt"]


def test_review_approve_anchor_and_rework(client):
    d = client.get(f"{P}/characters/hero").json()
    walk = _cell(d, "walk", "s")["spec_id"]
    c1 = client.post(f"{P}/specs/{walk}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    c2 = client.post(f"{P}/specs/{walk}/import", json={"path": str(FZ2_RAW)}).json()["candidate"]

    d = client.get(f"{P}/characters/hero").json()
    cell = _cell(d, "walk", "s")
    assert cell["status"] == "review" and cell["to_review"] == 2
    assert cell["review_ids"] == [c1, c2]
    assert cell["show_candidate"]["id"] == c1  # passing candidate shown first
    queue = client.get(f"{P}/specs/{walk}/candidates").json()
    assert [q["id"] for q in queue] == [c1, c2]

    d = client.post(f"{P}/characters/hero/anchor", json={"candidate_id": c1}).json()
    cell = _cell(d, "walk", "s")
    assert cell["review_ids"] == []  # pending alternatives are spares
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


def test_draw_queues_cells(client, monkeypatch, reserve, adopt_creature_views):
    from pixelpipe import generation

    def fake_generate(prompt, images, run_dir, timeout, workdir, engine="codex"):
        run_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy(BENCH_RAW, run_dir / "raw_1.png")  # 8 frames: wrong for 4/6-frame creature clips
        return {"status": "done", "images": [str(run_dir / "raw_1.png")], "elapsed_s": 0.0}

    monkeypatch.setattr(generation, "generate", fake_generate)
    reserve("t_echo", "moss", "苔绒团", "small_creature")
    client.post(f"{P}/characters", json={"id": "moss", "name": "苔绒团", "template": "small_creature"})
    d = adopt_creature_views("t_echo", "moss")
    for c in d["cells"]:
        if c["clip"] != "view":
            assert client.post(f"{P}/specs/{c['spec_id']}/draw", json={"n": 1}).status_code == 200

    deadline = time.time() + 120
    while time.time() < deadline:
        d = client.get(f"{P}/characters/moss").json()
        if all(c["status"] not in ("empty", "drawing") for c in d["cells"]):
            break
        time.sleep(0.5)
    # frame-count mismatch -> conversion error -> cell needs rework (a later draw retries it)
    assert [c["status"] for c in d["cells"] if c["clip"] != "view"] == ["rework", "rework"]


def test_real_generation_is_disabled_in_tests():
    import pytest

    from pixelpipe import generation

    with pytest.raises(RuntimeError, match="disabled"):
        generation.generate("x", [], None, 1, None)


def test_views_are_redrawn_from_the_sheet_and_gate_the_motions(client, monkeypatch, reserve):
    """One draw supplies three editable views; motions open as their drawing references are adopted."""
    import time

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    monkeypatch.setenv("PIXELPIPE_FAKE_PROFILE", "good")
    reserve("t_echo", "vw", "视角者")
    d = client.post(f"{P}/characters", json={"id": "vw", "name": "视角者", "template": "main_character", "idea": "a lantern keeper in a grey coat"}).json()
    views = [c for c in d["cells"] if c["clip"] == "view"]
    assert {c["direction"] for c in d["cells"]} == {"n", "s", "w"}

    # without an approved sheet a view cannot be drawn
    assert client.post(f"{P}/specs/{views[0]['spec_id']}/draw", json={"n": 1}).status_code == 400

    # the view prompt is fixed wording: the sheet is the reference, no character text in it
    prompt = client.get(f"{P}/specs/{views[0]['spec_id']}").json()["prompt"]
    assert "design sheet" in prompt and "lantern keeper" not in prompt and "three times in one row" in prompt
    assert "copy the exact pose from each matching view" in prompt and "hand on the hip" in prompt
    assert "natural pose with personality" not in prompt
    walk = next(c for c in d["cells"] if c["clip"] == "walk")
    mp = client.get(f"{P}/specs/{walk['spec_id']}").json()["prompt"]
    assert "lantern keeper" not in mp and "the character in the reference image" in mp

    sheets = client.post(f"{P}/characters/vw/sheets", json={"n": 1}).json()["sheets"]
    deadline = time.time() + 120
    while time.time() < deadline and client.get(f"{P}/characters/vw").json()["sheets"][0]["status"] != "done":
        time.sleep(0.3)
    assert client.post(f"{P}/characters/vw/sheets/{sheets[0]}/approve").json()["sheet_id"] == sheets[0]

    # One draw supplies the views; the motions wait for their adopted view.
    assert len(client.post(f"{P}/specs/{views[0]['spec_id']}/draw", json={"n": 1}).json()["generations"]) == 1
    deadline = time.time() + 180
    while time.time() < deadline:
        d = client.get(f"{P}/characters/vw").json()
        if all(c["status"] == "review" for c in d["cells"] if c["clip"] == "view"):
            break
        time.sleep(0.5)
    views = [c for c in d["cells"] if c["clip"] == "view"]
    assert all(c["status"] == "review" for c in views), views
    sets = client.get(f"{P}/characters/vw/view-sets").json()
    assert len(sets) == 1 and sorted(sets[0]["views"]) == ["n", "s", "w"]

    # one change to ONE view: only that cut is redrawn, as its own "set" that remembers the sentence
    back = sets[0]["views"]["n"]["id"]
    assert len(client.post(f"{P}/candidates/{back}/edits", json={"change": "scroll on the backpack", "n": 1}).json()["generations"]) == 1
    assert client.post(f"{P}/candidates/{back}/edits", json={"change": " ", "n": 1}).status_code == 400
    deadline = time.time() + 120
    while time.time() < deadline and len(client.get(f"{P}/characters/vw/view-sets").json()) < 2:
        time.sleep(0.5)
    edited = [s for s in client.get(f"{P}/characters/vw/view-sets").json() if s["edit_change"]]
    assert len(edited) == 1 and list(edited[0]["views"]) == ["n"] and edited[0]["edit_change"] == "scroll on the backpack"
    sets = [s for s in client.get(f"{P}/characters/vw/view-sets").json() if not s["edit_change"]]

    # approving the front view alone opens exactly the south motions, nothing else
    front = next(c for c in views if c["direction"] == "s")
    assert client.post(f"{P}/candidates/{front['show_candidate']['id']}/approve?force=true").status_code == 200
    d = client.get(f"{P}/characters/vw").json()
    ready = {c["direction"] for c in d["cells"] if c["clip"] != "view" and c["ready"]}
    assert ready == {"s"}

    # Adopting the whole row fills the remaining views.
    d = client.post(f"{P}/candidates/{sets[0]['views']['n']['id']}/approve-set").json()
    assert all(c["status"] == "approved" for c in d["cells"] if c["clip"] == "view")

    # a motion's references: its own view and its pose guide, nothing else
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    refs = wb._refs(wb.spec(next(c for c in d["cells"] if c["clip"] == "attack" and c["direction"] == "n")["spec_id"]))
    assert [r.name for r in refs] == ["view_n_ref2.png", "attack_n_4x2.png"]
    assert {c["direction"] for c in d["cells"] if c["clip"] != "view" and c["ready"]} == {"n", "s", "w"}
    left, _ = wb.approved_frame("vw", "view_w", "01.png")
    right, mirrored = wb.approved_frame("vw", "view_e", "01.png")
    assert right == left and mirrored
    with Image.open(left) as image, Image.open(BytesIO(wb.frame_png(right, mirrored))) as flipped:
        assert flipped.tobytes() == image.transpose(Image.Transpose.FLIP_LEFT_RIGHT).tobytes()


def test_sent_prompts_reads_both_call_styles(tmp_path):
    """The agent may write the imagegen prompt as a JSON-style string or a template literal; both come back as the plain text."""
    import json

    from pixelpipe import generation

    def call(inp):
        return json.dumps({"payload": {"type": "custom_tool_call", "input": inp}})

    log = tmp_path / "s.jsonl"
    log.write_text("\n".join([
        call('const r = await tools.image_gen__imagegen({\n  prompt: "line one\\nline two \\"q\\"",transparent_background:false});'),
        call("const r = await tools.image_gen__imagegen({\n  prompt: `line one\nline \`two\``,\n});"),
        json.dumps({"payload": {"type": "message"}}),
    ]), encoding="utf-8")
    assert generation.sent_prompts(log) == ['line one\nline two "q"', "line one\nline `two`"]
    assert generation.sent_prompts(None) == []


def test_sheet_prompt_rolls_a_look_per_draw():
    import random

    from pixelpipe.prompts import LOOK_KEYS, LOOK_PARAMS, roll_variation, variation_text

    rolls = {variation_text(roll_variation(random.Random(i))) for i in range(20)}
    assert len(rolls) > 10 and all(len(r.split(", ")) >= len(LOOK_KEYS) for r in rolls)
    assert roll_variation(random.Random(1)) == roll_variation(random.Random(1))
    # consecutive draws of one character never repeat a value of the last three
    history: list[dict] = []
    for i in range(30):
        v = roll_variation(random.Random(i), history)
        for key, _, opts in LOOK_PARAMS:
            if key == "ratio":   # fixed for the whole cast (§279)
                assert v[key] == "2.5 头身"
                continue
            assert v[key] not in {h[key] for h in history[-min(3, len(opts) - 1):]}
        history.append(v)
    # a locked parameter keeps the user's value, an unknown value is ignored
    v = roll_variation(random.Random(3), history, {"sex": "女", "carry": "背包", "age": "不存在"})
    assert v["sex"] == "女" and v["carry"] == "背包" and v["age"] in {"少年", "青年", "中年", "老年"}
    assert "a backpack worn on the back" in variation_text(v) and "female" in variation_text(v)


def test_world_text_pins_look_parameters_and_skipped_ones_are_not_rolled():
    import random

    from pixelpipe.prompts import pinned_looks, roll_variation

    # a girl with foresight: sex and age are the text's, never rolled; a smith's craftsman gear is the text's too
    assert {"sex", "age"} <= pinned_looks("一位来自遥远星空、拥有预见未来之力的神秘少女")
    assert "outfit" in pinned_looks("一位角裔鬼人铁匠，以鲜明的角部轮廓和实用工匠装束体现其身份。")
    assert not pinned_looks("一位出身平凡、怀着好奇心踏上旅途并不断成长的人类冒险者。")
    v = roll_variation(random.Random(1), None, {"sex": "女"}, {"sex", "age"})
    assert v["sex"] == "女" and "age" not in v   # a locked parameter wins over the skip, a skipped one is left out


def test_creature_preset_reaches_design_sheet_and_motion_reference(client, monkeypatch, reserve, adopt_creature_views):
    import time

    from PIL import Image

    from pixelpipe.workbench import get_workbench

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    reserve("t_echo", "cr", "星痕狐", "small_creature")
    created = client.post(f"{P}/characters", json={
        "id": "cr", "name": "星痕狐", "template": "small_creature", "idea": "一只带星屑纹的狐狸",
    })
    assert created.status_code == 200, created.text
    created = created.json()
    assert created["variant_name"] == "幼年体"
    juvenile, adult, evolved = created["variants"]
    assert [v["variant_name"] for v in (juvenile, adult, evolved)] == ["幼年体", "成年体", "进化体"]
    adult_url = f"{P}/characters/{adult['id']}"
    evolved_url = f"{P}/characters/{evolved['id']}"
    for url in (adult_url, evolved_url):
        assert client.get(f"{url}/sheet-prompt").json()["references"] == []
        assert client.post(f"{url}/sheets", json={"n": 1}).status_code == 400
    preview_url = f"{P}/characters/cr/sheet-prompt"
    preview = client.get(preview_url).json()
    assert preview["creature_look"]["default_form"] == "四足"
    assert {item["key"] for item in preview["creature_look"]["by_form"]["四足"]} == {"ears", "tail", "markings"}
    assert preview["random"] == 0
    assert "星屑纹" in preview["prompt"] and "a quadrupedal body plan" in preview["prompt"]
    assert "Draw only the juvenile form" in preview["prompt"] and "Exclude mature anatomy" in preview["prompt"]
    assert "takes priority over any conflicting age cues" in preview["prompt"]
    assert "3.5 heads" not in preview["prompt"] and "small hands and feet" not in preview["prompt"]
    assert "standing on one shared baseline" not in preview["prompt"]

    look = {"ears": "尖耳", "tail": "蓬松长尾", "sex": "女", "wings": "膜翼"}
    saved = client.put(f"{P}/characters/cr/bible", json={"fields": {"look": look}})
    assert saved.status_code == 200, saved.text
    expected = client.get(preview_url).json()["prompt"]
    assert "pointed ears" in expected and "a long bushy tail" in expected
    assert "female" not in expected and "membranous wings" not in expected

    sid = client.post(f"{P}/characters/cr/sheets", json={"n": 1}).json()["sheets"][0]
    deadline = time.time() + 60
    while time.time() < deadline:
        d = client.get(f"{P}/characters/cr").json()
        if d["sheets"][0]["status"] in ("done", "failed"):
            break
        time.sleep(0.1)
    assert d["sheets"][0]["status"] == "done"
    o = d["sheets"][0]["origin"]
    assert o["look"] == {"creature_form": "四足", "ears": "尖耳", "tail": "蓬松长尾"}
    assert o["prompt"] == expected

    approved = client.post(f"{P}/characters/cr/sheets/{sid}/approve").json()
    view = _cell(approved, "view", "w")
    view_prompt = client.get(f"{P}/specs/{view['spec_id']}").json()["prompt"]
    assert view["ready"] and "limb count" in view_prompt and "consistent height" in view_prompt
    assert "proportions, life stage" in view_prompt
    assert "arms down" not in view_prompt and "3.5 heads" not in view_prompt
    move = _cell(approved, "move", "w")
    assert not move["ready"]
    motion = client.get(f"{P}/specs/{move['spec_id']}").json()
    assert "approved reference" in motion["prompt"]
    assert "pointed ears" not in motion["prompt"]

    wb = get_workbench("t_echo")
    assert client.put(f"{adult_url}/bible", json={"fields": {"description": "尾尖星纹清晰", "chroma_key": "#00FF00"}}).status_code == 200
    adult_preview = client.get(f"{adult_url}/sheet-prompt").json()
    assert adult_preview["references"] == [{"index": 0, "label": "已采用的幼年体设计稿", "required": True}]
    assert "fully grown form of the same species" in adult_preview["prompt"] and "尾尖星纹清晰" in adult_preview["prompt"]
    assert "juvenile proportions must not carry over" in adult_preview["prompt"]
    assert "green #00FF00" in adult_preview["prompt"] and "dark, desaturated" not in adult_preview["prompt"]
    assert client.get(f"{adult_url}/sheet-reference/0").content == client.get(f"{P}/sheets/{sid}/image").content

    approved_adult = adopt_creature_views("t_echo", adult["id"])
    adult_sid = approved_adult["sheet_id"]
    adult_sheet = wb.sheet(adult_sid)
    assert adult_sheet["meta"]["reference_images"][0]["required"]
    assert adult_sheet["meta"]["chroma_key"] == "#00FF00"
    assert Image.open(adult_sheet["raw_path"]).getpixel((0, 0)) == (0, 255, 0)
    evolved_preview = client.get(f"{evolved_url}/sheet-prompt").json()
    assert evolved_preview["chroma_key"] == "#00FF00"
    assert evolved_preview["references"][0]["label"] == "已采用的成年体设计稿"
    assert len(evolved_preview["references"]) == 4
    assert "evolved form of the same species" in evolved_preview["prompt"]
    assert "A larger or recoloured adult alone does not qualify" in evolved_preview["prompt"]
    assert client.get(f"{evolved_url}/sheet-reference/0").content == client.get(f"{P}/sheets/{adult_sid}/image").content

    assert client.put(f"{adult_url}/bible", json={"fields": {"chroma_key": "#FF00FF"}}).status_code == 200
    side = _cell(approved_adult, "view", "w")["show_candidate"]["id"]
    c = wb.process_candidate(side)
    assert c["report"]["overall"] == "pass"
    assert Image.open(c["raw_path"]).getpixel((0, 0)) == (0, 255, 0)
    assert client.post(f"{P}/characters/cr/sheets/{sid}/reject").status_code == 200
    stale_preview = client.get(f"{adult_url}/sheet-prompt", params={"reference_indices": [0]}).json()
    assert stale_preview["references"] == [] and "Reference images for the same creature" not in stale_preview["prompt"]
    assert client.get(f"{adult_url}/sheet-reference/0").status_code == 404
    assert client.post(f"{adult_url}/sheets", json={"n": 1}).status_code == 400
    assert client.post(f"{P}/characters/cr/purge-rejected", json={"scope": "sheets"}).json() == {"deleted": [sid]}
    assert client.get(adult_url).json()["sheet_id"] == adult_sid


def test_look_params_and_locked_look_reach_the_sheet_prompt(client, monkeypatch, reserve):
    import time

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    params = client.get("/api/look-params").json()
    assert [p["key"] for p in params][:3] == ["sex", "age", "build"] and "ratio" not in [p["key"] for p in params] and all(p["options"] for p in params)
    reserve("t_echo", "lk", "锁定者")
    client.post(f"{P}/characters", json={"id": "lk", "name": "锁定者", "template": "main_character"})
    client.put(f"{P}/characters/lk/bible", json={"fields": {"look": {"sex": "女", "ratio": "4 头身", "carry": "背包"}}})
    sid = client.post(f"{P}/characters/lk/sheets", json={"n": 1}).json()["sheets"][0]
    deadline = time.time() + 60
    while time.time() < deadline:
        d = client.get(f"{P}/characters/lk").json()
        if d["sheets"][0]["status"] == "done":
            break
        time.sleep(0.3)
    o = d["sheets"][0]["origin"]
    assert o["look"]["sex"] == "女" and o["look"]["ratio"] == "2.5 头身" and set(o["look_locked"]) == {"sex", "ratio", "carry"}
    assert "female" in o["prompt"] and "about 2.5-2.7 heads tall" in o["prompt"] and "a backpack worn on the back" in o["prompt"] and sid


def test_one_batch_of_sheet_draws_does_not_repeat_itself(client, monkeypatch, reserve):
    """The draws of a batch run in parallel, so the look is rolled when they are queued, not when they start."""
    import time

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    reserve("t_echo", "bt", "批抽者")
    client.post(f"{P}/characters", json={"id": "bt", "name": "批抽者", "template": "main_character"})
    client.put(f"{P}/characters/bt/bible", json={"fields": {"look": {"sex": "男", "age": "少年"}}})
    client.post(f"{P}/characters/bt/sheets", json={"n": 4})
    deadline = time.time() + 60
    while time.time() < deadline:
        d = client.get(f"{P}/characters/bt").json()
        if all(s["status"] == "done" for s in d["sheets"]):
            break
        time.sleep(0.3)
    looks = [s["origin"]["look"] for s in d["sheets"]]
    assert len(looks) == 4
    for key in ("face", "tone", "hair_style", "carry"):
        assert len({lk[key] for lk in looks}) == 4, (key, [lk[key] for lk in looks])
    assert all(lk["sex"] == "男" and lk["age"] == "少年" for lk in looks)


def test_sheet_variants_keep_the_look_and_edits_send_one_change(client, monkeypatch, reserve):
    """A variant is a text-only draw with the old look locked (minus the re-rolled keys); an edit is a fresh session that gets the
    old picture as its only reference plus one change sentence."""
    import time

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    reserve("t_echo", "vr", "变体者")
    client.post(f"{P}/characters", json={"id": "vr", "name": "变体者", "template": "main_character"})
    first = client.post(f"{P}/characters/vr/sheets", json={"n": 1}).json()["sheets"][0]

    def wait():
        deadline = time.time() + 60
        while time.time() < deadline:
            d = client.get(f"{P}/characters/vr").json()
            if all(s["status"] in ("done", "failed") for s in d["sheets"]):
                return d
            time.sleep(0.3)
        raise AssertionError("sheets did not finish")

    base = next(s for s in wait()["sheets"] if s["id"] == first)["origin"]["look"]
    ids = client.post(f"{P}/characters/vr/sheets/{first}/variants", json={"n": 2, "reroll": ["hair_color"]}).json()["sheets"]
    eid = client.post(f"{P}/characters/vr/sheets/{first}/edits", json={"change": "hair colour becomes brown", "n": 1}).json()["sheets"][0]
    assert client.post(f"{P}/characters/vr/sheets/{first}/edits", json={"change": " ", "n": 1}).status_code in (400, 422)
    by = {s["id"]: s for s in wait()["sheets"]}
    for i in ids:
        o = by[i]["origin"]
        assert o["variant_of"] == first and by[i]["status"] == "done"
        assert all(o["look"][k] == v for k, v in base.items() if k != "hair_color")
    e = by[eid]["origin"]
    assert e["edit_of"] == first and e["edit_change"] == "hair colour becomes brown" and by[eid]["status"] == "done"
    assert "ONE change: hair colour becomes brown" in e["prompt"]


def test_sheet_normalise_and_split_leave_one_exact_background():
    """The model's background is only near the key colour; a figure cut out and pasted on an exact-key canvas must not sit in a
    visible block of the slightly different colour."""
    import numpy as np
    from PIL import Image

    from pixelpipe.imaging.sheetcheck import check_sheet, split_views

    key = (255, 0, 255)
    rng = np.random.default_rng(0)
    a = np.empty((300, 560, 3), np.uint8)
    a[:] = (249, 3, 250)                                           # the model's near-magenta
    a += rng.integers(0, 2, a.shape, dtype=np.uint8)               # with the usual noise
    for i, h in enumerate((150, 146, 152, 148)):                   # four "figures" of slightly different heights
        x = 40 + i * 130
        a[250 - h:250, x:x + 50] = (120, 80, 40)
    sheet = Image.fromarray(a, "RGB")
    report, norm = check_sheet(sheet, key)
    assert norm is not None, report
    n = np.asarray(norm).astype(int)
    bg = (np.abs(n - np.array(key)).sum(2) < 60)
    assert (n[bg] == np.array(key)).all()                          # every background pixel is exactly the key
    for cut in split_views(sheet, key):
        c = np.asarray(cut).astype(int)
        assert (c[np.abs(c - np.array(key)).sum(2) < 60] == np.array(key)).all()


def test_draw_progress_is_an_estimate_from_the_start_time(client, monkeypatch, reserve):
    """Codex reports no percentage: the API gives when the draw started and the usual duration (90 s until there are enough samples)."""
    import time

    from pixelpipe.workbench import get_workbench

    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    reserve("t_echo", "pg", "进度者")
    client.post(f"{P}/characters", json={"id": "pg", "name": "进度者", "template": "main_character"})
    client.post(f"{P}/characters/pg/sheets", json={"n": 1})
    deadline = time.time() + 60
    while time.time() < deadline and client.get(f"{P}/characters/pg").json()["sheets"][0]["status"] != "done":
        time.sleep(0.2)
    s = client.get(f"{P}/characters/pg").json()["sheets"][0]
    assert s["progress"]["typical_s"] > 0 and "started_at" in s["progress"]
    wb = get_workbench("t_echo")
    assert wb._typical_s("sheets") == 90.0                 # too few finished draws with a real duration: the default
    assert all("progress" in g for g in client.get(f"{P}/generations").json())


def test_weekly_quota_guard_blocks_draws(client, monkeypatch, reserve):
    from pixelpipe import generation

    monkeypatch.setattr(generation, "quota_snapshot", lambda session_file=None: {"weekly_pct": 90.0})
    monkeypatch.setenv("PIXELPIPE_WEEKLY_LIMIT_PCT", "85")
    reserve("t_echo", "capped", "额度测试")
    client.post(f"{P}/characters", json={"id": "capped", "name": "额度测试", "template": "small_creature"})
    d = client.get(f"{P}/characters/capped").json()
    r = client.post(f"{P}/specs/{d['cells'][0]['spec_id']}/draw", json={"n": 1})
    assert r.status_code == 409 and "85" in r.json()["detail"]
    assert client.get("/api/status").json()["weekly_limit_pct"] == 85

    with pytest.raises(generation.QuotaExceeded):  # queued draws are re-checked when they start
        generation.generate("x", [], None, 1, None)

    monkeypatch.delenv("PIXELPIPE_WEEKLY_LIMIT_PCT")
    assert client.get("/api/status").json()["weekly_limit_pct"] == 95
    with pytest.raises(RuntimeError, match="disabled"):  # under the limit: the test safety net still holds
        generation.generate("x", [], None, 1, None)
    monkeypatch.setattr(generation, "quota_snapshot", lambda session_file=None: {"weekly_pct": 95.0})
    with pytest.raises(generation.QuotaExceeded, match="95%"):
        generation.quota_guard()


def test_generation_records_the_pictures_it_was_given(tmp_path):
    """§344: every input picture is copied next to the prompt so the UI can show exactly what the model received."""
    from PIL import Image

    from pixelpipe.generation import record_inputs

    a, b = tmp_path / "a.png", tmp_path / "b.png"
    Image.new("RGB", (4, 4)).save(a)
    Image.new("RGB", (4, 4)).save(b)
    run = tmp_path / "run"
    record_inputs([a, b], run)
    assert sorted(p.name for p in (run / "inputs").iterdir()) == ["01_a.png", "02_b.png"]
    record_inputs([b], run)   # a retry in the same folder replaces them
    assert [p.name for p in (run / "inputs").iterdir()] == ["01_b.png"]
