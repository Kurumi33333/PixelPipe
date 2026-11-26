"""End-to-end: spec -> candidates (imported / stubbed draw) -> gates -> review -> promote -> export."""
import io
import json
import shutil
import time
import zipfile
from pathlib import Path

from conftest import BENCH_RAW, FZ2_RAW


def _spec(client, pid="t_echo"):
    client.post(f"/api/projects/{pid}/characters/sync")
    r = client.post(f"/api/projects/{pid}/specs", json={"character_id": "adventurer", "clip": "walk", "direction": "s"})
    assert r.status_code == 200, r.text
    return r.json()


def test_projects_listed(client):
    ids = {p["id"] for p in client.get("/api/projects").json()}
    assert {"t_echo", "t_other"} <= ids


def test_prompt_is_fuzzy(client):
    s = _spec(client)
    prompt = s["prompt"]
    assert "crisp hard-edged pixels" in prompt and "walk cycle" in prompt and "facing the viewer" in prompt
    assert "#FF00FF" in prompt and "Do NOT run any shell commands" in prompt
    # No pixel sizes in the prompt (principle 8).
    import re

    assert not re.findall(r"\d+\s*px", prompt)


def test_motion_prompt_has_no_camera_or_size_line(client):
    # §74/§75: the camera line and "draw it SMALL" made draws stocky; the reference view carries the camera, conversion the size
    s = _spec(client)
    assert "Camera" not in s["prompt"] and "SMALL" not in s["prompt"] and "half" not in s["prompt"]


def test_layout_follows_frame_count(client):
    from pixelpipe.config import load_project

    p = load_project("t_echo")
    assert p.sheet_layout(8) == (4, 2) and p.sheet_layout(6) == (3, 2) and p.sheet_layout(3) == (3, 1)
    client.post("/api/projects/t_echo/characters/sync")
    idle = client.post("/api/projects/t_echo/specs", json={"character_id": "adventurer", "clip": "idle", "direction": "s"}).json()
    assert "3 columns x 2 rows" in idle["prompt"] and "6 frames" in idle["prompt"]


def test_bad_direction_rejected(client):
    client.post("/api/projects/t_echo/characters/sync")
    r = client.post("/api/projects/t_echo/specs", json={"character_id": "adventurer", "clip": "attack", "direction": "up"})
    assert r.status_code == 400


def test_benchmark_import_review_promote_export(client, tmp_projects):
    s = _spec(client)
    cid = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    cands = client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json()
    c = next(x for x in cands if x["id"] == cid)
    gates = c["report"]["gates"]
    assert c["report"]["overall"] == "pass", gates
    assert c["report"]["conversion"]["cell"] == [64, 80]
    assert len(c["play_order"]) == 8

    for name in ("sheet.png", "preview.gif", "frames/01.png", "raw.png"):
        assert client.get(f"/api/projects/t_echo/candidates/{cid}/file/{name}").status_code == 200
    assert client.get(f"/api/projects/t_echo/candidates/{cid}/file/../../project.json").status_code in (404, 405, 422)   # never served

    human = [1, 3, 6, 4, 8, 5, 2, 7]
    assert client.put(f"/api/projects/t_echo/candidates/{cid}/order", json={"order": human}).json()["play_order"] == human

    a = client.post(f"/api/projects/t_echo/candidates/{cid}/approve").json()
    dst = Path(a["path"])
    assert dst == tmp_projects / "t_echo" / "assets" / "approved" / "adventurer" / "walk_s"
    meta = json.loads((dst / "asset.json").read_text(encoding="utf-8"))
    assert meta["playback"]["order"] == human and meta["cell"] == [64, 80]
    assert (dst / "sheet.png").exists() and (dst / "source_raw.png").exists()

    # A hand-curated asset in another format must be left out of the pack, not crash it.
    legacy = tmp_projects / "t_echo" / "assets" / "approved" / "legacy" / "walk_s"
    legacy.mkdir(parents=True)
    (legacy / "asset.json").write_text('{"asset_id": "legacy/walk_s"}', encoding="utf-8")

    res = client.get("/api/projects/t_echo/export/pack")
    assert res.status_code == 200 and res.headers["content-type"] == "application/zip"
    assert res.headers["content-disposition"] == 'attachment; filename="t_echo-assets.zip"'
    pack = zipfile.ZipFile(io.BytesIO(res.content))
    names = set(pack.namelist())
    assert "adventurer/walk_s.png" in names and not any(n.startswith("legacy/") for n in names)
    man = json.loads(pack.read("adventurer/walk_s.pixelpipe.json"))
    assert man["cell"] == [64, 80] and man["ppu"] == 32 and man["pivot"] == [0.5, 0.0]
    assert [f["rect"] for f in man["frames"]][1] == [64, 0, 64, 80]
    assert man["scale"] == 1.0 and man["offset"] == [0, 0] and man["loop"] is True
    info = json.loads(pack.read("pack.json"))
    assert info["project"] == "t_echo" and info["ppu"] == 32 and info["rows_per_m"] == 20 and info["exported_at"]
    hero = next(c for c in info["characters"] if c["id"] == "adventurer")
    assert "walk_s" in hero["clips"] and hero["name"] and "height_m" in hero
    assert "README.txt" in names and len(pack.read("README.txt").decode().strip().splitlines()) == 3


def test_oversized_candidate_fails_size_gate(client):
    s = _spec(client)
    cid = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(FZ2_RAW)}).json()["candidate"]
    c = next(x for x in client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json() if x["id"] == cid)
    assert c["report"]["gates"]["G6_size"]["verdict"] == "fail"
    assert client.post(f"/api/projects/t_echo/candidates/{cid}/reject", json={"reasons": ["比例不对"]}).json()["status"] == "rejected"


def test_projects_are_isolated(client):
    _spec(client, "t_echo")
    assert client.get("/api/projects/t_other/specs").json() == []


def test_draw_uses_queue(client, monkeypatch):
    """Generation is stubbed (no Codex call, no quota)."""
    from pixelpipe import generation

    def fake_generate(prompt, images, run_dir, timeout, workdir, engine="codex"):
        run_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy(BENCH_RAW, run_dir / "raw_1.png")
        return {"status": "done", "images": [str(run_dir / "raw_1.png")], "elapsed_s": 0.0}

    monkeypatch.setattr(generation, "generate", fake_generate)
    s = _spec(client)
    gens = client.post(f"/api/projects/t_echo/specs/{s['id']}/draw", json={"n": 2}).json()["generations"]
    assert len(gens) == 2
    deadline = time.time() + 120
    while time.time() < deadline:  # rows appear before conversion finishes; wait for reports
        cs = client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json()
        if len(cs) == 2 and all(c["report"] for c in cs):
            break
        time.sleep(0.5)
    cands = client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json()
    assert len(cands) == 2 and all(c["report"]["overall"] == "pass" for c in cands)


def test_undo_approve_and_reject(client, tmp_projects):
    s = _spec(client)
    base = "/api/projects/t_echo/candidates"
    c1 = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    c2 = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    dst = tmp_projects / "t_echo" / "assets" / "approved" / "adventurer" / "walk_s"

    assert client.post(f"{base}/{c1}/approve").json()["replaced"] == []
    assert client.post(f"{base}/{c2}/approve").json()["replaced"] == [c1]
    # undoing the second pick puts the first one back
    assert client.post(f"{base}/{c2}/unapprove", json={"restore": c1}).json()["status"] == "pending"
    status = {c["id"]: c["status"] for c in client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json()}
    assert status == {c1: "approved", c2: "pending"} and dst.exists()
    # undoing the only pick removes the asset from disk
    client.post(f"{base}/{c1}/unapprove")
    assert not dst.exists()
    assert client.post(f"{base}/{c1}/unapprove").status_code == 400

    client.post(f"{base}/{c2}/reject", json={"reasons": ["手脚错位"]})
    r = client.post(f"{base}/{c2}/unreject").json()
    assert r["status"] == "pending" and not r["reject_reasons"]


def test_animation_edits_durations_and_export(client, tmp_projects):
    import numpy as np
    from PIL import Image

    s = _spec(client)
    cid = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    url = f"/api/projects/t_echo/candidates/{cid}"
    conv = next((tmp_projects / "t_echo").rglob(f"cand_{cid:05d}"))
    before = np.asarray(Image.open(conv / "frames" / "01.png").convert("RGBA"))

    order = [1, 2, 3, 4, 5, 6, 7, 8]
    durs = [120, 120, 120, 120, 120, 120, 120, 240]
    edits = {"1": {"flip": True, "dx": 1, "dy": 0, "erase": [[10, 10]]}}
    r = client.put(f"{url}/order", json={"order": order, "durations": durs, "edits": edits})
    assert r.status_code == 200, r.text
    assert r.json()["play_ms"] == durs and list(r.json()["edits"]) == ["1"]
    after = np.asarray(Image.open(conv / "frames" / "01.png").convert("RGBA"))
    expect = np.zeros_like(before)
    expect[:, 1:] = before[:, ::-1][:, :-1]  # flip, then shift right by one pixel
    expect[10, 10] = 0
    assert (after == expect).all()
    assert after[10, 10, 3] == 0 and (conv / "frames_orig" / "01.png").exists()

    # editing again starts from the originals; an empty edit set restores them exactly
    assert client.put(f"{url}/order", json={"order": order, "edits": {}}).json()["edits"] is None
    assert (np.asarray(Image.open(conv / "frames" / "01.png").convert("RGBA")) == before).all()
    # bad durations are refused; defaults collapse to null
    assert client.put(f"{url}/order", json={"order": order, "durations": [120]}).status_code == 400
    assert client.put(f"{url}/order", json={"order": order, "durations": [120] * 8}).json()["play_ms"] is None

    client.put(f"{url}/order", json={"order": order, "durations": durs})
    client.post(f"{url}/approve")
    pack = zipfile.ZipFile(io.BytesIO(client.get("/api/projects/t_echo/export/pack", params={"character": "adventurer"}).content))
    man = json.loads(pack.read("adventurer/walk_s.pixelpipe.json"))
    assert [f["duration_ms"] for f in man["frames"]] == durs


def test_paint_edits_accept_custom_colors(client, tmp_projects):
    import numpy as np
    from PIL import Image

    s = _spec(client)
    cid = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    url = f"/api/projects/t_echo/candidates/{cid}"
    conv = next((tmp_projects / "t_echo").rglob(f"cand_{cid:05d}"))
    colors = client.get(f"{url}/palette").json()["colors"]
    assert len(set(colors)) == len(colors) == 6
    before = np.asarray(Image.open(conv / "frames" / "01.png").convert("RGBA"))
    order = [1, 2, 3, 4, 5, 6, 7, 8]
    custom = "#010203"
    assert custom not in colors
    ok = {"1": {"erase": [[3, 3]], "paint": [[3, 3, colors[0]], [4, 4, custom]]}}   # painting wins over erasing the same pixel
    r = client.put(f"{url}/order", json={"order": order, "edits": ok})
    assert r.status_code == 200, r.text
    assert r.json()["edits"]["1"]["erase"] == [] and len(r.json()["edits"]["1"]["paint"]) == 2
    px = np.asarray(Image.open(conv / "frames" / "01.png").convert("RGBA"))
    assert px[3, 3, 3] == 255 and "#%02x%02x%02x" % tuple(px[3, 3, :3]) == colors[0]
    assert tuple(px[4, 4]) == (1, 2, 3, 255)
    assert client.get(f"{url}/palette").json()["colors"] == colors
    assert client.put(f"{url}/order", json={"order": order, "edits": {"1": {"paint": [[1, 1, "red"]]}}}).status_code == 400
    assert client.put(f"{url}/order", json={"order": order, "edits": {}}).status_code == 200
    assert np.array_equal(np.asarray(Image.open(conv / "frames" / "01.png").convert("RGBA")), before)


def test_anchor_locks_palette_and_identity_gate(client, tmp_path):
    """After an anchor is set, later clips snap to its palette, attach it as a pixel reference, and G7 flags a recolour."""
    import numpy as np
    from PIL import Image

    from pixelpipe.workbench import get_workbench

    s = _spec(client)
    a = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    wb = get_workbench("t_echo")
    wb.set_anchor("adventurer", a)
    assert (wb.p.approved_dir / "adventurer" / "anchor_ref.png").is_file()
    anchor_cols = {tuple(c) for c in wb._identity("adventurer")["palette"]}

    e = client.post("/api/projects/t_echo/specs", json={"character_id": "adventurer", "clip": "walk", "direction": "e"}).json()
    same = wb.candidate(client.post(f"/api/projects/t_echo/specs/{e['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"])
    assert same["report"]["gates"]["G7_identity"]["verdict"] == "pass"
    used = {tuple(p[:3]) for f in wb._frames(same) for p in f.reshape(-1, 4) if p[3]}
    assert used <= anchor_cols   # palette lock

    # the same sheet with the sprite recoloured (channels swapped, chroma background kept) is another character
    rgb = np.asarray(Image.open(BENCH_RAW).convert("RGB")).copy()
    key = np.array(wb.p.chroma_rgb())
    fg = np.abs(rgb.astype(int) - key).sum(-1) > 90
    rgb[fg] = rgb[fg][:, [2, 0, 1]]
    Image.fromarray(rgb).save(tmp_path / "recolour.png")
    other = wb.candidate(client.post(f"/api/projects/t_echo/specs/{e['id']}/import", json={"path": str(tmp_path / "recolour.png")}).json()["candidate"])
    assert other["report"]["gates"]["G7_identity"]["verdict"] == "fail"
    # the anchor's own clip is not compared with itself
    assert wb.candidate(a)["report"]["gates"]["G7_identity"]["verdict"] == "skip"


def test_delete_only_rejected_candidates(client):
    s = _spec(client)
    base = "/api/projects/t_echo/candidates"
    keep = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    gone = client.post(f"/api/projects/t_echo/specs/{s['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    conv = next(c for c in client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json() if c["id"] == gone)["conv_dir"]
    assert client.delete(f"{base}/{gone}").status_code == 400   # not rejected yet: refused
    client.post(f"{base}/{gone}/reject", json={"reasons": []})
    assert client.delete(f"{base}/{gone}").json() == {"deleted": [gone]}
    ids = [c["id"] for c in client.get(f"/api/projects/t_echo/specs/{s['id']}/candidates").json()]
    assert gone not in ids and keep in ids
    assert not Path(conv).exists()
    assert client.delete(f"{base}/{gone}").status_code == 404


def test_export_pack_needs_approved_assets(client, reserve):
    """Nothing approved -> no pack (404, not an empty file): the export page has nothing to offer and says so."""
    reserve("t_echo", "packless", "空手", "main_character")
    assert client.post("/api/projects/t_echo/characters", json={"id": "packless", "name": "空手", "template": "main_character"}).status_code == 200
    assert client.get("/api/projects/t_echo/export/pack", params={"character": "packless"}).status_code == 404
    assert client.get("/api/projects/t_echo/export/pack", params={"character": "nope"}).status_code == 404


def test_format_spec_reads_the_height_table(client, tmp_path, monkeypatch):
    """The spec page's numbers come from the pipeline itself: the game's height table, the one head ratio, the conversion's rules."""
    from pixelpipe import workbench

    heights = tmp_path / "character_heights.json"
    heights.write_text(json.dumps([{"id": "adventurer", "height": 2.7}, {"id": "ghost", "height": 0.5}]), encoding="utf-8")
    monkeypatch.setattr(workbench, "CHARACTER_HEIGHTS", heights)
    client.post("/api/projects/t_echo/characters/sync")
    spec = client.get("/api/projects/t_echo/format-spec").json()
    assert spec["rows_per_m"] == 20 and spec["min_rows"] == 16
    assert spec["head_ratio"] == 3.5 and spec["canvas"] == [32, 48] and spec["max_colors"] == 14
    by = {c["id"]: c for c in spec["characters"]}
    assert by["adventurer"] == {"id": "adventurer", "name": "冒险者（主角候选）", "height_m": 2.7, "rows": 54}
    assert by["ghost"] == {"id": "ghost", "name": "ghost", "height_m": 0.5, "rows": 16}   # no such character: its id, and the floor

    monkeypatch.setattr(workbench, "CHARACTER_HEIGHTS", tmp_path / "missing.json")
    assert client.get("/api/projects/t_echo/format-spec").json()["characters"] == []
