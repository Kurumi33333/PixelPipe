"""Offline generator (fakegen) + the whole loop with it: no Codex, no quota.

Synthetic sheets cover every gate branch deterministically, and drive the same
queue -> convert -> gates -> review -> approve -> export path the real generator uses.
"""
import json
import time

import pytest
from PIL import Image

from pixelpipe import fakegen
from pixelpipe.config import load_project
from pixelpipe.imaging.convert import convert_sheet
from pixelpipe.imaging.gates import ONESHOT, gate_profile, run_all
from pixelpipe.prompts import compile_prompt

P = "/api/projects/t_echo"


def _report(profile: str, clip: str = "walk", direction: str = "s", seed: int = 1):
    p = load_project("t_echo")
    cd = p.clip_def("humanoid_main", clip)
    ch = {"name": "x", "bible": json.loads(next(p.characters_dir.glob("adventurer.json")).read_text(encoding="utf-8"))}
    cls = p.cls("humanoid_adult")
    sheet = fakegen.render_sheet(compile_prompt(p, ch, cd, direction), seed, profile, 66)
    conv = convert_sheet(sheet, p.chroma_rgb(), cd["frames"], p.art["palette_colors"], tuple(cls["cell"]))
    rep = run_all(sheet, conv, p, cls, p.sheet_layout(cd["frames"]), cd["frames"],
                  front_view=direction in ("s", "n"), profile=gate_profile(cd))
    return rep, conv


def _verdicts(rep):
    return {k.split("_")[0]: v["verdict"] for k, v in rep["gates"].items()}


@pytest.mark.parametrize("clip,direction", [("walk", "s"), ("walk", "n"), ("walk", "e"), ("run", "s"), ("idle", "s"),
                                            ("attack", "e"), ("hurt", "e"), ("dash", "e")])
def test_good_sheets_pass_every_gate(clip, direction):
    rep, conv = _report("good", clip, direction)
    assert rep["overall"] == "pass", _verdicts(rep)
    assert conv.cell == (64, 80) and abs(conv.block_px[0] - 5.4) < 0.1  # shared grid recovered


def test_each_defect_trips_its_gate():
    assert _verdicts(_report("half_step")[0])["G5b"] == "fail"       # only one side swings
    assert _verdicts(_report("oversize")[0])["G6"] == "fail"         # too tall, never rescaled
    assert _verdicts(_report("merged")[0])["G2"] == "fail"           # sprite straddles a cell edge
    assert _verdicts(_report("residue")[0])["G1"] in ("warn", "fail")  # blotchy background


def test_shuffled_frames_are_reordered_not_failed():
    rep, _ = _report("shuffled")
    assert rep["overall"] == "pass" and rep["order"]["order"] != list(range(1, 9))


def test_oneshot_clips_keep_generation_order():
    p = load_project("t_echo")
    assert gate_profile(p.clip_def("humanoid_main", "attack")) == ONESHOT
    rep, _ = _report("shuffled", "attack", "e")
    assert rep["order"]["order"] == list(range(1, 9))


def test_profile_rotation_has_good_and_bad(monkeypatch):
    monkeypatch.delenv("PIXELPIPE_FAKE_PROFILE", raising=False)
    got = {fakegen._profile(i) for i in range(len(fakegen.ROTATION))}
    assert "good" in got and len(got) >= 5
    monkeypatch.setenv("PIXELPIPE_FAKE_PROFILE", "residue,nonsense")
    assert fakegen._profile(0) == fakegen._profile(5) == "residue"


def test_replay_mode_hands_out_recorded_sheets(tmp_path, monkeypatch):
    rec = tmp_path / "rec" / "gen_00001"
    rec.mkdir(parents=True)
    Image.new("RGB", (64, 64), (255, 0, 255)).save(rec / "raw_1.png")
    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "replay")
    monkeypatch.setenv("PIXELPIPE_REPLAY_DIR", str(tmp_path / "rec"))
    meta = fakegen.generate("x", [], tmp_path / "run", 1, tmp_path)
    assert meta["status"] == "done" and meta["replay_of"].endswith("raw_1.png")
    assert (tmp_path / "run" / "raw_1.png").exists()


def test_record_copies_real_runs(tmp_path, monkeypatch):
    run = tmp_path / "gen_00007"
    run.mkdir()
    (run / "raw_1.png").write_bytes(b"png")
    (run / "meta.json").write_text("{}")
    monkeypatch.setenv("PIXELPIPE_RECORD_DIR", str(tmp_path / "fixtures"))
    fakegen.record(run, {"images": [str(run / "raw_1.png")]})
    assert (tmp_path / "fixtures" / "gen_00007" / "raw_1.png").exists()


def test_full_loop_without_codex(client, monkeypatch, tmp_path, reserve):
    """Create -> fill (queue) -> convert + gates -> review -> approve every cell -> Unity export."""
    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    monkeypatch.setenv("PIXELPIPE_FAKE_PROFILE", "good,merged")  # one keeper and one reject per cell
    reserve("t_echo", "sprout", "芽芽", "small_creature")
    assert client.post(f"{P}/characters", json={"id": "sprout", "name": "芽芽", "template": "small_creature"}).status_code == 200
    r = client.post(f"{P}/characters/sprout/fill", json={"per_cell": 2}).json()
    assert r["cells"] == 2 and r["draws"] == 4

    deadline = time.time() + 240
    while time.time() < deadline:
        d = client.get(f"{P}/characters/sprout").json()
        if d["progress"]["drawing"] == 0 and all(c["status"] == "review" for c in d["cells"]):
            break
        time.sleep(0.5)
    assert d["progress"]["review"] == 4 and all(c["status"] == "review" for c in d["cells"]), d["cells"]

    queue = [q for q in client.get(f"{P}/review").json() if q["character_id"] == "sprout"]
    assert {q["report"]["overall"] for q in queue} == {"pass", "fail"}
    for cell in d["cells"]:
        best = cell["show_candidate"]["id"]  # best-first: the passing one
        assert next(q for q in queue if q["id"] == best)["report"]["overall"] == "pass"
        assert client.post(f"{P}/candidates/{best}/approve").status_code == 200

    d = client.get(f"{P}/characters/sprout").json()
    assert d["progress"]["approved"] == d["progress"]["total"] == 2
    out = client.post(f"{P}/export/unity", json={"assets_dir": str(tmp_path / "unity")}).json()
    written = [m.replace("\\", "/") for m in out["written"]]  # Windows paths use backslashes
    names = {m.rsplit("/", 1)[-1] for m in written if "/sprout/" in m}
    assert names == {"idle_e.png", "move_e.png"}
    manifest = json.loads((tmp_path / "unity" / "sprout" / "move_e.pixelpipe.json").read_text())
    assert len(manifest["frames"]) == 6 and manifest["cell"] == [64, 64] and manifest["loop"] is True


def test_design_sheet_flow(client, monkeypatch, reserve):
    """Structured bible -> design sheet draws -> approve one -> animation prompts carry the design + reference."""
    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    reserve("t_echo", "lio", "Lio", "small_creature")
    assert client.post(f"{P}/characters", json={"id": "lio", "name": "Lio", "template": "small_creature"}).status_code == 200
    design = {"proportions": "3 heads tall", "outfit": ["indigo cloak #2B3A67"], "accessories": ["brass bell in the right hand"],
              "palette": [{"name": "teal", "hex": "#2F7F86"}]}
    d = client.put(f"{P}/characters/lio/bible", json={"fields": design, "confirm": True}).json()
    assert d["bible"]["palette"][0]["hex"] == "#2F7F86" and d["sheet_id"] is None

    ids = client.post(f"{P}/characters/lio/sheets", json={"n": 2}).json()["sheets"]
    assert len(ids) == 2
    deadline = time.time() + 60
    while time.time() < deadline:
        d = client.get(f"{P}/characters/lio").json()
        if all(s["status"] == "done" for s in d["sheets"]):
            break
        time.sleep(0.3)
    assert [s["status"] for s in d["sheets"]] == ["done", "done"]
    assert client.get(f"{P}/sheets/{ids[0]}/image").status_code == 200

    d = client.post(f"{P}/characters/lio/sheets/{ids[0]}/approve").json()
    assert d["sheet_id"] == ids[0] and d["sheets"][0]["pick"] == "approved"
    d = client.post(f"{P}/characters/lio/sheets/{ids[1]}/approve").json()
    assert d["sheet_id"] == ids[1] and [s["pick"] for s in d["sheets"]] == ["pending", "approved"]

    spec = client.get(f"{P}/characters/lio").json()["cells"][0]["spec_id"]
    prompt = client.get(f"{P}/specs/{spec}").json()["prompt"]
    assert "indigo cloak #2B3A67" in prompt and "teal #2F7F86" in prompt and "approved design sheet" in prompt

    d = client.post(f"{P}/characters/lio/sheets/{ids[1]}/reject").json()
    assert d["sheet_id"] is None
    assert "approved design sheet" not in client.get(f"{P}/specs/{spec}").json()["prompt"]


def test_roster_split_and_batch_create(client, monkeypatch, reserve):
    """One setting document -> proposals (unique ids, valid templates) -> draft characters with full design specs."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    doc = "# 莉奥：见习回响聆听者，青绿色乱发，拿着黄铜铃铛\n\n芽芽：会发光的小芽精灵\n\n莉奥：同名的第二个角色"
    props = client.post(f"{P}/characters/split", json={"text": doc}).json()
    assert [p["name"] for p in props] == ["莉奥", "芽芽", "莉奥"]
    ids = [p["id"] for p in props]
    assert len(set(ids)) == 3 and all(i and i.replace("_", "").isalnum() for i in ids)
    assert all(p["palette"] and p["proportions"] for p in props)
    assert client.post(f"{P}/characters/split", json={"text": "  "}).status_code == 400

    unreserved = client.post(f"{P}/characters/batch", json={"characters": props}).json()
    assert unreserved["created"] == [] and all("asset roster" in e["error"] for e in unreserved["errors"])
    for p in props:
        reserve("t_echo", p["id"], p["name"], p["template"])
    r = client.post(f"{P}/characters/batch", json={"characters": props}).json()
    assert r["created"] == ids and r["errors"] == []
    d = client.get(f"{P}/characters/{ids[1]}").json()
    assert d["bible_status"] == "draft" and d["bible"]["palette"] and d["bible"]["idea"] == "会发光的小芽精灵" and d["cells"]
    again = client.post(f"{P}/characters/batch", json={"characters": props[:1]}).json()
    assert again["created"] == [] and "already built" in again["errors"][0]["error"]


def test_world_and_persistent_roster(client, monkeypatch):
    """World notes round-trip; roster changes go through agent proposals (diff, approve, backup, rollback); build links entries to characters."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    assert client.get(f"{P}/world").json()["text"] == ""
    assert client.put(f"{P}/world", json={"text": "# 异界\n回响之地"}).json()["text"].startswith("# 异界")

    # add: the agent proposes, nothing is written until it is applied
    assert client.post(f"{P}/roster/plan", json={"mode": "add", "request": " "}).status_code == 400
    n0 = len(client.get(f"{P}/roster").json())
    pr = client.post(f"{P}/roster/plan", json={"mode": "add", "request": "甲：第一个\n\n乙：第二个"}).json()
    assert pr["status"] == "pending" and [e["name"] for e in pr["add"]] == ["甲", "乙"] and not pr["stale"]
    assert len(client.get(f"{P}/roster").json()) == n0
    assert any(l.startswith("+") and "甲" in l for l in pr["diff"])
    assert client.get(f"{P}/world").json()["text"] == "# 异界\n回响之地"

    ap = client.post(f"{P}/roster/proposals/{pr['id']}/apply").json()
    assert ap["status"] == "applied" and ap["backup"] and ap["can_rollback"]
    world = client.get(f"{P}/world").json()["text"]
    assert world.startswith("# 异界\n回响之地") and "甲" in world and "asset-catalog:start" in world   # the user's notes stay, the catalogue is spliced in
    assert client.get(f"{P}/roster/catalog").json()["text"].count("甲") == 1
    new = [e for e in client.get(f"{P}/roster").json() if e["name"] in ("甲", "乙")]
    assert len(new) == 2 and all(e["stage"] == "new" and e["category"] == "character" and e["source"] for e in new)
    a, b = new
    assert client.post(f"{P}/roster/proposals/{pr['id']}/apply").status_code == 400   # already applied

    # a proposal made on an older state cannot be applied
    p1 = client.post(f"{P}/roster/plan", json={"mode": "add", "request": "丙：第三个"}).json()
    p2 = client.post(f"{P}/roster/plan", json={"mode": "add", "request": "丁：第四个"}).json()
    assert client.post(f"{P}/roster/proposals/{p1['id']}/apply").status_code == 200
    assert client.get(f"{P}/roster/proposals").json()[0]["id"] == p2["id"] and client.get(f"{P}/roster/proposals").json()[0]["stale"]
    assert client.post(f"{P}/roster/proposals/{p2['id']}/apply").status_code == 400
    assert client.post(f"{P}/roster/proposals/{p2['id']}/reject").json()["status"] == "rejected"

    # remove goes through the agent too; rolling back brings the entry and the catalogue line back
    pm = client.post(f"{P}/roster/plan", json={"mode": "remove", "ids": [b["id"]], "request": "不需要了"}).json()
    assert [r["id"] for r in pm["remove"]] == [b["id"]] and any(l.startswith("-") and "乙" in l for l in pm["diff"])
    assert client.post(f"{P}/roster/proposals/{pm['id']}/apply").json()["status"] == "applied"
    assert all(e["id"] != b["id"] for e in client.get(f"{P}/roster").json()) and "乙" not in client.get(f"{P}/roster/catalog").json()["text"]
    assert not client.get(f"{P}/roster/proposals").json()[1]["can_rollback"]   # only the latest can be undone
    rb = client.post(f"{P}/roster/proposals/{pm['id']}/rollback").json()
    assert rb["status"] == "rolled_back" and any(e["id"] == b["id"] for e in client.get(f"{P}/roster").json())
    assert "乙" in client.get(f"{P}/roster/catalog").json()["text"]
    assert client.post(f"{P}/roster/plan", json={"mode": "remove", "ids": ["nope"]}).status_code == 400

    r = client.patch(f"{P}/roster/{a['id']}", json={"fields": {"name": "甲改"}}).json()
    assert next(e for e in r if e["id"] == a["id"])["name"] == "甲改"
    assert client.patch(f"{P}/roster/{a['id']}", json={"fields": {"template": "nope"}}).status_code == 400

    # an entry without a design spec gets one drafted when it is built; built entries cannot be removed or edited
    built = client.post(f"{P}/roster/build", json={"ids": [a["id"]], "confirm": True}).json()
    assert built["created"] == [a["id"]]
    e = next(e for e in client.get(f"{P}/roster").json() if e["id"] == a["id"])
    assert e["stage"] == "confirmed" and e["character_id"] == a["id"]
    assert client.get(f"{P}/characters/{a['id']}").json()["bible"]["palette"]
    assert client.patch(f"{P}/roster/{a['id']}", json={"fields": {"name": "x"}}).status_code == 400
    assert client.post(f"{P}/roster/plan", json={"mode": "remove", "ids": [a["id"]]}).status_code == 400
    assert client.get(f"{P}/characters/{a['id']}").json()["roster_source"]["idea"] == a["idea"]

    # batch design sheets: the confirmed character without a sheet gets queued once
    monkeypatch.setattr("pixelpipe.workbench._jobs", __import__("queue").Queue())
    monkeypatch.setattr("pixelpipe.workbench._ensure_worker", lambda: None)
    assert a["id"] in client.post(f"{P}/roster/sheets", json={"n": 1}).json()["characters"]
    assert a["id"] not in client.post(f"{P}/roster/sheets", json={"n": 1}).json()["characters"]


def _mini_pdf(text: str) -> bytes:
    objs = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 100] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>"]
    stream = f"BT /F1 18 Tf 10 50 Td ({text}) Tj ET"
    objs += [f"<< /Length {len(stream)} >>\nstream\n{stream}\nendstream", "<< /Type /Font /Subtype /Font /BaseFont /Helvetica >>"]
    out, offs = b"%PDF-1.4\n", []
    for i, o in enumerate(objs, 1):
        offs.append(len(out))
        out += f"{i} 0 obj\n{o}\nendobj\n".encode()
    x = len(out)
    out += f"xref\n0 {len(objs) + 1}\n0000000000 65535 f \n".encode() + b"".join(f"{o:010d} 00000 n \n".encode() for o in offs)
    return out + f"trailer\n<< /Size {len(objs) + 1} /Root 1 0 R >>\nstartxref\n{x}\n%%EOF".encode()


def test_world_documents(client):
    """pdf / txt / md / html uploads keep the original, extract text, and feed the Agent's world context."""
    import base64

    from pixelpipe.workbench import get_workbench

    def up(name, raw):
        return client.post(f"{P}/world/docs", json={"name": name, "data": base64.b64encode(raw).decode()})

    assert up("lore.md", "# 回响\n冷色调".encode()).json()["docs"][0]["name"] == "lore.md"
    assert up("page.html", "<html><head><style>x{}</style></head><body><h1>北境</h1><p>雪与铁</p><script>var a=1</script></body></html>".encode()).status_code == 200
    assert up("old.txt", "旧文本".encode("gb18030")).status_code == 200
    r = up("../evil/book.pdf", _mini_pdf("Hello Echo World"))
    assert r.status_code == 200 and {d["name"] for d in r.json()["docs"]} == {"lore.md", "page.html", "old.txt", "book.pdf"}

    world = get_workbench("t_echo")._world()
    assert "冷色调" in world and "雪与铁" in world and "var a" not in world and "旧文本" in world and "Hello Echo World" in world
    assert up("x.exe", b"MZ").status_code == 400
    assert up("empty.txt", b"  \n").status_code == 400
    assert up("bad.pdf", b"not a pdf").status_code == 400
    assert client.post(f"{P}/world/docs", json={"name": "a.txt", "data": "***"}).status_code == 400

    f = client.get(f"{P}/world/docs/lore.md/file")
    assert f.status_code == 200 and f.content.decode() == "# 回响\n冷色调" and f.headers["content-type"].startswith("text/markdown")
    h = client.get(f"{P}/world/docs/page.html/file")
    assert h.headers["content-type"].startswith("text/html") and "sandbox" in h.headers["content-security-policy"]
    assert client.get(f"{P}/world/docs/nope.md/file").status_code == 404

    r = client.delete(f"{P}/world/docs/lore.md").json()
    assert "lore.md" not in {d["name"] for d in r["docs"]} and "冷色调" not in get_workbench("t_echo")._world()


def test_html_script_data_is_extracted():
    """Pages that render their content with JS (const DATA = {...}) must not lose it."""
    from pixelpipe.doctext import extract_text

    page = ('<html><body><div id="app"></div><script>const NAV=[["a","b"]];const DATA={"races":[{"name":"人族","trait":"%s",'
            '"img":"data:image/png;base64,AAAA"}],"x":1};</script></body></html>') % ("河谷农耕与旅店网络" * 40)
    t = extract_text("w.html", page.encode())
    assert "[DATA]" in t and "人族" in t and "河谷农耕" in t and "base64" not in t and "[NAV]" not in t


def test_env_prop_static_asset_converts_and_passes():
    p = load_project("t_echo")
    cd = p.clip_def("env_static", "still")
    ch = {"name": "oak", "bible": {"description": "a broad oak tree", "forbidden": []}}
    prompt = compile_prompt(p, ch, cd, "s", static=True)
    assert "environment prop" in prompt and "sprite sheet" not in prompt
    sheet = fakegen.render_sheet(prompt, 3, "good")
    cls = p.cls("env_prop")
    conv = convert_sheet(sheet, p.chroma_rgb(), 1, cls["palette_colors"], None, single=True)
    from pixelpipe.imaging.gates import run_static

    rep = run_static(sheet, conv, p, cls)
    assert rep["overall"] == "pass", rep["gates"]
    assert len(conv.frames) == 1 and abs(conv.block_px[0] - 6.0) < 0.15


def test_roster_adopts_existing_assets(client):
    """Assets built outside the roster (synced from characters/*.json) join it only through a reviewed "adopt" proposal; shelves then agree."""
    client.post(f"{P}/characters/sync")  # loads characters/adventurer.json, which no roster entry knows about
    ids = {o["id"] for o in client.get(f"{P}/roster/orphans").json()}
    assert "adventurer" in ids
    p = client.post(f"{P}/roster/plan", json={"mode": "adopt"}).json()
    assert p["kind"] == "adopt" and p["status"] == "pending"
    assert {a["id"] for a in p["add"]} | {lk["id"] for lk in p["link"]} == ids
    assert any("收编的已有资产" in line for line in p["diff"])
    assert {o["id"] for o in client.get(f"{P}/roster/orphans").json()} == ids  # nothing written before approval
    assert client.post(f"{P}/roster/proposals/{p['id']}/apply").json()["status"] == "applied"
    assert client.get(f"{P}/roster/orphans").json() == []
    roster = {e["id"]: e for e in client.get(f"{P}/roster").json()}
    chars = {c["id"]: c for c in client.get(f"{P}/characters").json()}
    assert all(roster[i]["character_id"] == i and roster[i]["category"] == chars[i]["category"] for i in ids)
    assert client.post(f"{P}/roster/plan", json={"mode": "adopt"}).status_code == 400  # nothing left to adopt
    # adopted entries arrived built, so they do not pin the proposal: it can still be rolled back
    assert client.post(f"{P}/roster/proposals/{p['id']}/rollback").json()["status"] == "rolled_back"
    assert {o["id"] for o in client.get(f"{P}/roster/orphans").json()} == ids
