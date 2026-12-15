"""Playtest review (§176): the measured cells, the saved size fixes, and the fixes reaching the asset pack manifest."""
import io
import json
import zipfile

from PIL import Image

from conftest import _TMP


def _approve_fake(cid: str, cell: str, h: int):
    d = _TMP / "t_echo" / "assets" / "approved" / cid / cell
    (d / "frames").mkdir(parents=True, exist_ok=True)
    for i in (1, 2):
        im = Image.new("RGBA", (40, 60), (0, 0, 0, 0))
        im.paste((200, 50, 50, 255), (10, 60 - h, 30, 60))   # a figure h px tall standing on the bottom edge
        im.save(d / "frames" / f"{i:02d}.png")
    Image.new("RGBA", (80, 60), (0, 0, 0, 0)).save(d / "sheet.png")
    clip, _, direction = cell.rpartition("_")
    (d / "asset.json").write_text(json.dumps({
        "asset_id": f"{cid}/{cell}", "character": cid, "clip": clip, "direction": direction, "cell": [40, 60],
        "playback": {"order": [1, 2], "duration_ms": 100, "loop": True}}), encoding="utf-8")


def test_playtest_measures_and_keeps_fixes(client):
    client.post("/api/projects/t_echo/characters/sync")
    cid = client.get("/api/projects/t_echo/characters").json()[0]["id"]
    _approve_fake(cid, "idle_s", 50)
    _approve_fake(cid, "walk_w", 54)
    r = client.get(f"/api/projects/t_echo/characters/{cid}/playtest").json()
    by = {c["name"]: c for c in r["cells"]}
    assert by["idle_s"]["body_h"] == 50 and by["walk_w"]["body_h"] == 54 and by["idle_s"]["feet"] == 0 and r["tuning"] == {}

    assert by["walk_w"]["sw"] == 100 and by["walk_w"]["sh"] == 100 and by["walk_w"]["rev"] > 0
    # fatter / taller needs the cell's candidate: a hand-made cell has none, so the edit is refused
    assert client.put(f"/api/projects/t_echo/characters/{cid}/cells/walk_w/body", json={"sw": 90, "sh": 110}).status_code >= 400

    fix = {"cells": {"walk_w": {"scale": 0.926, "dx": 2, "dy": 0}}}
    assert client.put(f"/api/projects/t_echo/characters/{cid}/tuning", json=fix).json()["walk_w"]["scale"] == 0.926
    assert client.get(f"/api/projects/t_echo/characters/{cid}/playtest").json()["tuning"]["walk_w"]["dx"] == 2
    assert client.get(f"/api/projects/t_echo/characters/{cid}/approved/walk_w/frames/01.png").status_code == 200
    assert client.get(f"/api/projects/t_echo/characters/{cid}/approved/walk_w/frames/../../x.png").status_code == 404

    pack = zipfile.ZipFile(io.BytesIO(client.get(f"/api/projects/t_echo/export/pack?character={cid}").content))
    m = json.loads(pack.read(f"{cid}/walk_w.pixelpipe.json"))
    assert m["scale"] == 0.926 and m["offset"] == [2, 0]
    assert json.loads(pack.read(f"{cid}/idle_s.pixelpipe.json"))["scale"] == 1.0

    # back to the drawn size: nothing is remembered
    client.put(f"/api/projects/t_echo/characters/{cid}/tuning", json={"cells": {"walk_w": None}})
    assert client.get(f"/api/projects/t_echo/characters/{cid}/playtest").json()["tuning"] == {}


def test_manual_acceptance_and_pack_counts(client, monkeypatch, tmp_path, reserve):
    from pixelpipe import wb_playtest

    monkeypatch.setattr(wb_playtest, "REPO_ROOT", tmp_path)
    base = "/api/projects/t_echo/characters"
    cid = "receipt_test"
    reserve("t_echo", cid, "回执测试", "small_creature")
    assert client.post(base, json={"id": cid, "name": "回执测试", "template": "small_creature"}).status_code == 200
    url = f"{base}/{cid}/playtest"
    _approve_fake(cid, "walk_w", 50)
    _approve_fake(cid, "view_s", 50)
    assert client.get(f"{base}/{cid}").json()["pack_clips"] == 2
    assert next(c for c in client.get(base).json() if c["id"] == cid)["pack_clips"] == 2
    assert not client.get(url).json()["passed"]

    def accept(passed=True):
        return client.put(f"{url}-passed", json={"passed": passed})

    first = accept().json()
    assert first["passed"] and first["publish"]["note"] and not first["publish"]["written"]
    assert client.get(url).json()["publish"] == first["publish"]
    assert client.get(f"{base}/{cid}").json()["playtest_locked"]
    assert client.post(f"{base}/{cid}/restart").status_code == 409
    assert client.get(f"{base}/{cid}").json()["pack_clips"] == 2
    assert accept(False).json() == {"passed": False, "publish": None}

    def fail(self, character):
        raise ValueError("test export failure")

    monkeypatch.setattr(wb_playtest.PlaytestMixin, "publish_to_game", fail)
    assert 400 <= accept().status_code < 500
    assert not client.get(url).json()["passed"]
    result = {"clips": 2, "written": 0, "note": ""}
    monkeypatch.setattr(wb_playtest.PlaytestMixin, "publish_to_game", lambda self, character: result)
    assert accept().json() == {"passed": True, "publish": result}
    assert client.get(url).json()["publish"] == result
    assert not accept(False).json()["passed"]
    assert client.get(url).json()["publish"] is None
    assert not client.get(f"{base}/{cid}").json()["playtest_locked"]
