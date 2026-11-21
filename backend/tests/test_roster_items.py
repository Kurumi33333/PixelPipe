"""§280 D / A / B / C: proposals split into items, the character card's edit and delete, and the quick add.

Every test resets the world documents first: the session-wide client shares one project with the other test files.
"""
import json
import re
import time
import zipfile

import pytest

P = "/api/projects/t_echo"


@pytest.fixture()
def heights(tmp_path, monkeypatch):
    """The game's height table as a throw-away copy, so a delete in a test never touches game/Assets (§436 E)."""
    from pixelpipe import workbench

    f = tmp_path / "character_heights.json"
    f.write_text('[\n  {"id": "hero_child", "height": 1.6},\n  {"id": "luoya", "height": 1.5}\n]\n', encoding="utf-8")
    monkeypatch.setattr(workbench, "CHARACTER_HEIGHTS", f)
    return f


def _up(client, name, raw):
    import base64

    return client.post(f"{P}/world/docs", json={"name": name, "data": base64.b64encode(raw).decode()})


def _doc(client, name) -> bytes:
    return client.get(f"{P}/world/docs/{name}/file").content


def _world(client, text: str) -> None:
    """One clean document to plan against."""
    for d in client.get(f"{P}/world").json()["docs"]:
        client.delete(f"{P}/world/docs/{d['name']}")
    assert _up(client, "lore.md", text.encode()).status_code == 200


def _plan(client, **body) -> dict:
    r = client.post(f"{P}/roster/plan", json=body)
    assert r.status_code == 200, r.text
    return r.json()


def _proposal(client, pid: int) -> dict:
    return next(p for p in client.get(f"{P}/roster/proposals").json() if p["id"] == pid)


def _apply(client, pid: int, only=None) -> dict:
    r = client.post(f"{P}/roster/proposals/{pid}/apply", json={"only": only or []})
    assert r.status_code == 200, r.text
    return r.json()


def _wait_proposal(client, cid: str, timeout: float = 20.0) -> dict:
    end = time.time() + timeout
    while time.time() < end:
        for p in client.get(f"{P}/roster/proposals").json():
            if p["character_id"] == cid:
                return p
        time.sleep(0.05)
    raise AssertionError(f"no proposal for {cid!r} after {timeout}s")


def test_a_stale_anchor_is_a_conflict_for_that_edit_only(client, monkeypatch):
    """The documents moved on since the proposal was made: its anchor is gone, but the entry itself still applies (§280 D)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    _world(client, "# 铃村\n钟楼在村子中间，守钟人住在旁边。\n")
    pr = _plan(client, mode="add", request="铃守：守钟人的学徒")
    assert pr["docs"] == ["lore.md"] and any(i["kind"] == "edit" for i in pr["items"])

    _world(client, "# 铃村\n这一段被整个重写了。\n")  # the anchor is gone
    again = _proposal(client, pr["id"])
    assert [c["key"] for c in again["conflicts"]] == ["edit:0"] and "没有找到" in again["conflicts"][0]["reason"]

    ap = _apply(client, pr["id"])
    assert ap["conflicts"][0]["key"] == "edit:0" and any(k.startswith("add:") for k in ap["applied"])
    assert any(e["name"] == "铃守" for e in client.get(f"{P}/roster").json())        # the entry went in
    after = _doc(client, "lore.md").decode()
    assert "这一段被整个重写了。" in after and "铃守（" in after                      # the catalogue follows the roster
    assert ap["status"] == "pending" and ap["stale"]                                 # its document edit is still open


def test_items_apply_and_reject_one_by_one(client, monkeypatch):
    """`only` applies / turns down single items, so one proposal can be accepted in parts (§280 D)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    _world(client, "# 石村\n采石场在东边。\n")
    pr = _plan(client, mode="add", request="石一：采石工\n\n石二：石匠")
    adds = [i["key"] for i in pr["items"] if i["kind"] == "add"]
    assert len(adds) == 2 and "edit:0" in {i["key"] for i in pr["items"]}

    ap = _apply(client, pr["id"], only=adds[:1])
    assert ap["status"] == "pending" and ap["applied"] == adds[:1]
    names = {e["name"] for e in client.get(f"{P}/roster").json()}
    assert len(names & {"石一", "石二"}) == 1

    rj = client.post(f"{P}/roster/proposals/{pr['id']}/reject", json={"only": adds[1:] + ["edit:0"]})
    assert rj.status_code == 200, rj.text
    body = rj.json()
    assert body["status"] == "applied" and {i["status"] for i in body["items"]} == {"applied", "rejected"}
    assert len({e["name"] for e in client.get(f"{P}/roster").json()} & {"石一", "石二"}) == 1
    assert "edit:0" not in " ".join(body["applied"])


def test_edit_plan_writes_document_bible_and_height(client, monkeypatch, reserve):
    """A card edit is a proposal of its own: the paragraphs about the character, its bible fields and its height (§280 A)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    reserve("t_echo", "loya", "洛雅", "main_character")
    assert client.post(f"{P}/roster/build", json={"ids": ["loya"], "confirm": True}).json()["created"] == ["loya"]
    _world(client, "# 钟塔\n洛雅是守钟人的女儿。\n")

    pr = client.post(f"{P}/roster/edit-plan", json={"character_id": "loya", "fields": {"outfit": "蓝色斗篷"}, "height_m": 1.62}).json()
    assert pr["kind"] == "edit" and pr["character_id"] == "loya" and pr["status"] == "pending"
    assert {i["key"] for i in pr["items"]} == {"bible", "height", "edit:0"}
    assert any(line.startswith("+") and "蓝色斗篷" in line for line in pr["diff"])
    assert client.get(f"{P}/characters/loya").json()["bible"].get("outfit") != "蓝色斗篷"   # nothing written yet

    heights = []
    monkeypatch.setattr("pixelpipe.workbench.Workbench.set_character_height",
                        lambda self, cid, m: heights.append((cid, m)) or {"id": cid, "height_m": m, "rows": 32}, raising=False)
    monkeypatch.setattr("pixelpipe.workbench.Workbench.character_height", lambda self, cid: 1.55, raising=False)
    ap = _apply(client, pr["id"])
    assert ap["status"] == "applied" and ap["conflicts"] == [] and set(ap["applied"]) == {"bible", "height", "edit:0"}
    assert heights == [("loya", 1.62)]
    assert client.get(f"{P}/characters/loya").json()["bible"]["outfit"] == "蓝色斗篷"
    assert "蓝色斗篷" in _doc(client, "lore.md").decode()

    rb = client.post(f"{P}/roster/proposals/{pr['id']}/rollback").json()
    assert rb["status"] == "rolled_back"
    assert client.get(f"{P}/characters/loya").json()["bible"].get("outfit") != "蓝色斗篷"   # the bible is back
    assert heights[-1] == ("loya", 1.55)                                              # and so is the height
    assert "蓝色斗篷" not in _doc(client, "lore.md").decode()


def test_delete_plan_deletes_a_built_character(client, monkeypatch, reserve):
    """Deleting a built character is a proposal too: the passages about it go, then `delete_character` runs; no rollback (§280 B)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    reserve("t_echo", "lamp", "钟守", "main_character")
    assert client.post(f"{P}/roster/build", json={"ids": ["lamp"], "confirm": True}).json()["created"] == ["lamp"]
    _world(client, "# 灯塔\n钟守是灯塔的看守。\n\n灯塔北边是断崖。\n")
    assert any("钟守" in r["excerpt"] for r in client.get(f"{P}/characters/lamp/doc-refs").json())

    pr = client.post(f"{P}/roster/delete-plan", json={"id": "lamp"}).json()
    assert pr["kind"] == "delete" and pr["irreversible"] is True and pr["can_rollback"] is False
    assert any(line.startswith("-") and "钟守" in line for line in pr["diff"])

    killed = []
    monkeypatch.setattr("pixelpipe.workbench.Workbench.delete_character",
                        lambda self, cid, drop_roster=False: killed.append((cid, drop_roster)) or {"backup": f"backups/characters/{cid}.zip", "removed": {"sheets": 2}}, raising=False)
    ap = _apply(client, pr["id"])
    assert killed == [("lamp", True)] and ap["backup_zip"] == "backups/characters/lamp.zip"   # the entry goes with it
    assert ap["status"] == "applied" and "delete" in ap["applied"] and ap["can_rollback"] is False
    after = _doc(client, "lore.md").decode()
    assert "灯塔的看守" not in after and "断崖" in after   # the prose about it is gone, the rest of the chapter is not


def test_quick_add_builds_at_once_and_proposes_afterwards(client, monkeypatch):
    """Name + a sentence gives the entry and the character right away; the document proposal follows in the background (§280 C)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    _world(client, "# 雾谷\n雾从谷底升起来。\n")
    r = client.post(f"{P}/roster/quick-add", json={"name": "雾铃", "idea": "雾里的铃铛精灵"})
    assert r.status_code == 200, r.text
    rid = r.json()["id"]
    assert r.json()["character_id"] == rid and rid.isascii()
    assert any(c["id"] == rid for c in client.get(f"{P}/characters").json())      # the character exists already
    assert any(e["id"] == rid and e["character_id"] == rid for e in client.get(f"{P}/roster").json())

    pr = _wait_proposal(client, rid)
    assert pr["kind"] == "add" and pr["status"] == "pending" and pr["docs"] == ["lore.md"]
    assert pr["error"] is None and pr["add"] == []            # the entry is already there: only the prose
    assert _apply(client, pr["id"])["status"] == "applied"
    assert "雾铃" in _doc(client, "lore.md").decode()
    assert client.post(f"{P}/roster/quick-add", json={"name": "  "}).status_code == 400


def test_an_entry_that_already_went_in_is_a_conflict_too(client, monkeypatch):
    """Two proposals planned against the same roster can want the same entry: the second one says so in the review, not on apply."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    _world(client, "# 雪川\n河从北边下来。\n")
    first = _plan(client, mode="add", request="雪一：河边的人")
    second = _plan(client, mode="add", request="雪一：河边的人")
    assert [a["id"] for a in first["add"]] == [a["id"] for a in second["add"]]   # planned on the same roster: the same entry
    assert _apply(client, first["id"])["status"] == "applied"
    ap = _apply(client, second["id"])
    assert ap["conflicts"][0]["key"] == f"add:{second['add'][0]['id']}" and "已经在设定集里" in ap["conflicts"][0]["reason"]
    assert "edit:0" in ap["applied"] and ap["status"] == "pending"   # the passage went in all the same


def test_a_delete_plan_takes_the_entry_and_its_height_with_it(client, monkeypatch, reserve, heights):
    """A character deleted through its own delete plan leaves nothing behind: its height row and its roster entry go too, and a
    sentence that only mentions it stays (§280 B, §436 E)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    reserve("t_echo", "usher", "引路人", "main_character")
    assert client.post(f"{P}/roster/build", json={"ids": ["usher"], "confirm": True}).json()["created"] == ["usher"]
    assert client.put(f"{P}/characters/usher/height", json={"height_m": 1.7}).json()["rows"] == 34
    _world(client, "# 山道\n引路人是山道上的向导。\n\n山道上的人都认得引路人。\n\n山顶上还有雪。\n")

    pr = client.post(f"{P}/roster/delete-plan", json={"id": "usher"}).json()
    deleted = [ln for ln in pr["diff"] if ln.startswith("-") and "引路人" in ln]
    assert any("山道上的向导" in ln for ln in deleted)                       # the block about it goes
    assert not any("山道上的人都认得引路人" in ln for ln in deleted)                 # a mere mention does not
    assert any("还提到「引路人」" in w for w in pr["warnings"])                 # and the reviewer is told it is still mentioned

    ap = _apply(client, pr["id"])
    assert ap["conflicts"] == [] and "delete" in ap["applied"]
    after = _doc(client, "lore.md").decode()
    assert "山道上的向导" not in after and "山顶上还有雪。" in after
    assert "山道上的人都认得引路人。" in after
    assert "（usher）" not in after                                         # the catalogue no longer lists the entry
    assert "usher" not in {e["id"] for e in client.get(f"{P}/roster").json()}
    assert "usher" not in {c["id"] for c in client.get(f"{P}/characters").json()}

    # the height table lost that one entry, every other entry and the one-per-line layout stay
    assert [r["id"] for r in json.loads(heights.read_text(encoding="utf-8"))] == ["hero_child", "luoya"]
    text = heights.read_text(encoding="utf-8")
    assert text.startswith("[\n") and text.endswith("\n]\n") and '  {"id": "luoya", "height": 1.5}\n' in text
    backup = json.loads(zipfile.ZipFile(ap["backup_zip"]).read("trash.json"))
    assert backup["meta"]["heights"] ==[{"id": "usher", "height": 1.7}]    # and the backup says what it took


def test_a_delete_plan_removes_the_blocks_the_agent_leaves_behind(client, monkeypatch, reserve):
    """The Agent's edits are not the whole plan: a list item / paragraph that begins with the name or the id is deleted even
    when the Agent only rewrote a sentence that mentions the character (§280 B)."""
    monkeypatch.delenv("PIXELPIPE_FAKE_AGENT", raising=False)
    monkeypatch.setattr("pixelpipe.rosterplan._plan_edits", lambda *a, **k: {
        "summary": "只改写了顺带提到它的一句",
        "edits": [{"doc": "page.html", "find": "，节日时总会提到他", "replace": "", "reason": "改写顺带提到的一句"}]})
    reserve("t_echo", "stroller", "走查角色", "main_character")
    assert client.post(f"{P}/roster/build", json={"ids": ["stroller"], "confirm": True}).json()["created"] == ["stroller"]
    _world(client, "# 雾灯谷\n谷里点着雾灯。\n")
    page = ("<!doctype html>\n<html><body>\n<h1>雾灯谷</h1>\n"
            '<p>谷里的人都认识走查角色，节日时总会提到他。</p>\n'
            '<ul class="people">\n'
            "<li>走查角色（stroller）：走查用的临时角色，穿灰斗篷。</li>\n"
            "<li>洛雅（luoya）：面包房家的人类女孩。</li>\n"
            "</ul>\n</body></html>\n")
    assert _up(client, "page.html", page.encode()).status_code == 200

    pr = client.post(f"{P}/roster/delete-plan", json={"id": "stroller"}).json()
    deleted = [ln for ln in pr["diff"] if ln.startswith("-") and "走查角色" in ln]
    assert any("（stroller）" in ln and "灰斗篷" in ln for ln in deleted)      # the whole list item, not just its line
    assert not any("洛雅" in ln for ln in pr["diff"] if ln.startswith("-"))    # its neighbour stays

    ap = _apply(client, pr["id"])
    assert ap["conflicts"] == [] and "delete" in ap["applied"]
    after = _doc(client, "page.html").decode()
    assert "灰斗篷" not in after and "洛雅（luoya）" in after
    assert "谷里的人都认识走查角色" in after                                     # a mention stays a mention
    assert "（stroller）" not in after                                         # and no catalogue entry survives it


def test_quick_add_gives_every_name_an_id_of_its_own(client, monkeypatch):
    """A Chinese name gets `char_` plus six hex digits of that name, so two of them never share an id; an ascii name keeps its
    slug, and a clashing id gets a numeric suffix (§280 C)."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    _world(client, "# 雾谷\n雾从谷底升起来。\n")
    made = [client.post(f"{P}/roster/quick-add", json={"name": n, "idea": i}).json()
            for n, i in (("露铃", "露水上的铃铛精灵"), ("霜铃", "霜上的铃铛精灵"), ("Quiet Bell", "an ascii name"))]
    ids = [m["id"] for m in made]
    assert len(set(ids)) == 3 and all(i.isascii() for i in ids)
    assert all(re.fullmatch(r"char_[0-9a-f]{6}", i) for i in ids[:2])       # no more bare "char" for Chinese names
    assert ids[2] == "quiet_bell" and all(m["character_id"] == m["id"] for m in made)

    again = client.post(f"{P}/roster/quick-add", json={"name": "露铃", "idea": "同一个名字再来一个"}).json()
    assert again["id"] == f"{ids[0]}_2"                                     # taken already: a numeric suffix
    assert again["character_id"] == again["id"]
    roster = {e["id"] for e in client.get(f"{P}/roster").json()}
    assert set(ids) | {again["id"]} <= roster
    characters = {c["id"] for c in client.get(f"{P}/characters").json()}
    assert set(ids) | {again["id"]} <= characters


def test_doc_refs_lists_the_paragraphs_naming_a_character(client, monkeypatch, reserve):
    """The character card's 「文档段落」 comes from the documents' extracted text (§280)."""
    _world(client, "# 河口\n渡船人守着河口。\n\n上游是雨林。\n")
    reserve("t_echo", "ferry", "渡船人", "main_character")
    assert client.post(f"{P}/roster/build", json={"ids": ["ferry"], "confirm": True}).json()["created"] == ["ferry"]
    refs = client.get(f"{P}/characters/ferry/doc-refs").json()
    assert refs and refs[0]["doc"] == "lore.md" and "渡船人" in refs[0]["excerpt"] and refs[0]["line"] >= 1
    assert all("雨林" not in r["excerpt"] for r in refs)
    assert client.get(f"{P}/characters/nope/doc-refs").status_code == 404


def test_direct_writes_dismiss_and_quick_edit_with_rollback(client, monkeypatch):
    """§351: category / race / idea need no Codex pass; dismissing writes nothing; an entry's direct edit is a rollbackable proposal."""
    monkeypatch.setenv("PIXELPIPE_FAKE_AGENT", "1")
    for d in client.get(f"{P}/world").json()["docs"]:
        client.delete(f"{P}/world/docs/{d['name']}")
    _up(client, "lore.html", "<html><body><h1>铃村</h1><p>钟楼在村子中间，守钟人住在旁边。</p></body></html>".encode())
    pr = _plan(client, mode="add", request="钟童：守钟人的学徒")
    _apply(client, pr["id"])
    entry = next(e for e in client.get(f"{P}/roster").json() if e["name"] == "钟童")

    # an entry: changes at once, as an applied proposal that can be rolled back
    r = client.post(f"{P}/roster/quick", json={"ids": [entry["id"]], "fields": {"race": "山民", "idea": "新的设定"}})
    assert r.status_code == 200, r.text
    made = r.json()
    assert len(made) == 1 and made[0]["status"] == "applied" and not made[0]["diff"] or made[0]["status"] == "applied"
    now = next(e for e in client.get(f"{P}/roster").json() if e["id"] == entry["id"])
    assert now["race"] == "山民" and now["idea"] == "新的设定"
    assert client.post(f"{P}/roster/quick", json={"ids": [entry["id"]], "fields": {"name": "x"}}).status_code in (400, 422)
    back = client.post(f"{P}/roster/proposals/{made[0]['id']}/rollback")
    assert back.status_code == 200, back.text
    again = next(e for e in client.get(f"{P}/roster").json() if e["id"] == entry["id"])
    assert again["race"] == (entry["race"] or "") and again["idea"] == entry["idea"]

    # an analysis: candidates are edited in place and can be set aside / brought back
    an = _plan(client, mode="analyze")
    if an["add"]:
        cid = an["add"][0]["id"]
        q = client.post(f"{P}/roster/proposals/{an['id']}/candidates/quick", json={"ids": [cid], "fields": {"category": "prop"}})
        assert q.status_code == 200 and next(a for a in q.json()["add"] if a["id"] == cid)["category"] == "prop"
        d = client.post(f"{P}/roster/proposals/{an['id']}/candidates/dismiss", json={"ids": [cid], "dismissed": True})
        assert d.json()["dismissed"] == [cid]
        u = client.post(f"{P}/roster/proposals/{an['id']}/candidates/dismiss", json={"ids": [cid], "dismissed": False})
        assert u.json()["dismissed"] == []


@pytest.fixture()
def edited_catalog():
    from pixelpipe import worlddocs as wd

    return (f'<html><body><p>艾薇娜住在面包房。</p><img src="data:image/png;base64,keep-me">{wd.CATALOG_START}'
            '<details class="pixelpipe-asset-catalog"><summary>资产档案</summary>'
            '<h4>种族与势力</h4><p>人族、猫裔</p><h4>人物</h4><ul>'
            '<li>主角（hero_fixed）：原有主角。</li><li>艾薇娜（青梅竹马）：善良胆小，魔法天赋较高。</li>'
            '<li>童年男孩伙伴：姓名、性格与家庭尚未定稿。</li>'
            '<li>卢卡（人物设定，未单独绘制资产）：\n梦想经营自己的旅店。\n热情开朗。</li>'
            f'</ul></details>{wd.CATALOG_END}</body></html>')


def test_hand_edited_catalog_roundtrip_preserves_names_notes_and_ids(edited_catalog):
    from pixelpipe import worlddocs as wd

    rows, races = wd.parse_catalog("lore.html", edited_catalog)
    assert [r["name"] for r in rows] == ["主角", "艾薇娜", "童年男孩伙伴", "卢卡"]
    assert rows[0]["id"] == "hero_fixed" and races == ["人族", "猫裔"]
    assert rows[1]["idea"] == "青梅竹马；善良胆小，魔法天赋较高。"
    assert rows[2]["idea"] == "姓名、性格与家庭尚未定稿。"
    assert rows[3]["idea"] == "人物设定，未单独绘制资产；梦想经营自己的旅店。 热情开朗。"
    assert len({r["id"] for r in rows}) == 4
    assert all(re.fullmatch(r"[a-zA-Z0-9_-]+", r["id"]) for r in rows)

    # Adopting one entry rewrites the catalogue, retaining the other unregistered settings.
    after = wd.splice_catalog("lore.html", edited_catalog, [{**rows[1], "idea": "更新后的设定"}])
    parsed, after_races = wd.parse_catalog("lore.html", after)
    assert parsed == [rows[0], {**rows[1], "idea": "更新后的设定"}, *rows[2:]]
    assert after_races == races
    assert wd.strip_catalog(after) == wd.strip_catalog(edited_catalog)
    assert wd.splice_catalog("lore.html", after, []) == after


@pytest.mark.parametrize("content", [
    '<li>甲（same_id）：甲</li><li>乙（same_id）：乙</li>',
    '<li>甲（same_id）：甲</li><aside>不能丢掉的额外设定</aside>',
    '<li>甲（same_id）：甲<img src="portrait.png"></li>',
    '<li>：没有名称</li>',
])
def test_catalog_still_rejects_content_it_cannot_safely_preserve(content):
    from pixelpipe import worlddocs as wd

    text = f"{wd.CATALOG_START}<h4>人物</h4><ul>{content}</ul>{wd.CATALOG_END}"
    with pytest.raises(ValueError):
        wd.parse_catalog("lore.html", text)


def test_reanalysis_after_document_replacement_keeps_existing_assets(client, monkeypatch, edited_catalog):
    from pixelpipe import worlddocs as wd
    from pixelpipe.workbench import get_workbench

    _world(client, "# 旧世界观\n旧人物：旧版设定。\n")
    old_analysis = _plan(client, mode="analyze")
    assert client.delete(f"{P}/world/docs/lore.md").status_code == 200
    assert _up(client, "updated.html", edited_catalog.encode()).status_code == 200
    wb = get_workbench("t_echo")
    before_assets = {t: wb.db.all(f"SELECT * FROM {t}") for t in wb.LIBRARY_TABLES}
    before_roster = client.get(f"{P}/roster").json()

    def analyze(project, mode, request, roster, templates, categories, **kwargs):
        assert mode == "analyze" and "艾薇娜住在面包房" in kwargs["world"]
        assert "旧版设定" not in kwargs["world"]
        return {"add": [{"id": "new_evelina", "name": "艾薇娜", "template": next(iter(templates)),
                         "category": "character", "idea": "青梅竹马；善良胆小，魔法天赋较高。"}],
                "update": [], "remove": [], "edits": []}

    monkeypatch.setattr("pixelpipe.rosterplan.plan", analyze)
    analysis = _plan(client, mode="analyze")
    assert analysis["id"] != old_analysis["id"]
    assert _doc(client, "updated.html") == edited_catalog.encode()
    assert client.get(f"{P}/roster").json() == before_roster
    assert {t: wb.db.all(f"SELECT * FROM {t}") for t in wb.LIBRARY_TABLES} == before_assets

    candidate = analysis["add"][0]
    selected = client.post(f"{P}/roster/proposals/{analysis['id']}/select", json={"ids": [candidate["id"]]})
    assert selected.status_code == 200, selected.text
    result = _apply(client, selected.json()["id"])
    assert result["status"] == "applied" and result["conflicts"] == []
    adopted = next(e for e in client.get(f"{P}/roster").json() if e["name"] == "艾薇娜")
    assert adopted["id"] == candidate["id"]
    after = _doc(client, "updated.html").decode()
    assert {r["name"] for r in wd.parse_catalog("updated.html", after)[0]} >= {"主角", "艾薇娜", "童年男孩伙伴", "卢卡"}
    assert wd.strip_catalog(after) == wd.strip_catalog(edited_catalog)
    assert {t: wb.db.all(f"SELECT * FROM {t}") for t in wb.LIBRARY_TABLES} == before_assets
