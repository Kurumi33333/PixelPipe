"""The character card's own operations (§436, module P3): the height table, rows per character, archive / restore and the
backed-up permanent delete. Height reads and writes go to their own copy of the game's table, never the repo file."""
import io
import json
import zipfile
from pathlib import Path

import pytest

from conftest import BENCH_RAW

P = "/api/projects/t_echo"
DEFAULT_ROWS = 48   # imaging.convert.CHARACTER_ROWS: what a character without a height is drawn in


@pytest.fixture()
def heights(tmp_path, monkeypatch):
    """The height table lives in the game project (game/Assets/Echo/character_heights.json): the tests use their own copy."""
    from pixelpipe import workbench

    f = tmp_path / "character_heights.json"
    f.write_text('[\n  {"id": "hero_child", "height": 1.6},\n  {"id": "luoya", "height": 1.5}\n]\n', encoding="utf-8")
    monkeypatch.setattr(workbench, "CHARACTER_HEIGHTS", f)
    return f


@pytest.fixture()
def hero(reserve):
    """A character of this test's own (the other tests share t_echo's adventurer); rebuilt if a test deleted it."""
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    if not wb.db.one("SELECT id FROM roster WHERE id = 'p3_hero'"):
        reserve("t_echo", "p3_hero", name="P3 英雄")
    if not wb.db.one("SELECT id FROM characters WHERE id = 'p3_hero'"):
        wb.build_reserved("p3_hero", "P3 英雄", "main_character")
    return "p3_hero"


def test_height_round_trip_and_rows(client, heights, hero):
    assert client.get(f"{P}/characters/{hero}/height").json() == {"id": hero, "height_m": None, "rows": DEFAULT_ROWS}

    r = client.put(f"{P}/characters/{hero}/height", json={"height_m": 1.8})
    assert r.status_code == 200, r.text
    assert r.json() == {"id": hero, "height_m": 1.8, "rows": 36}          # 1.8 m x 20 rows/m
    assert client.get(f"{P}/characters/{hero}/height").json()["rows"] == 36

    # the other entries are kept and the file stays one entry per line, as the game's script reads it
    assert {row["id"]: row["height"] for row in json.loads(heights.read_text(encoding="utf-8"))} == \
        {"hero_child": 1.6, "luoya": 1.5, hero: 1.8}
    text = heights.read_text(encoding="utf-8")
    assert text.startswith("[\n") and text.endswith("\n]\n") and '  {"id": "hero_child", "height": 1.6},\n' in text

    # short characters keep the minimum, tall ones are not clipped
    assert client.put(f"{P}/characters/{hero}/height", json={"height_m": 0.5}).json()["rows"] == 16
    assert client.put(f"{P}/characters/{hero}/height", json={"height_m": 3.0}).json()["rows"] == 60
    # out of range and unknown characters are refused, and nothing is written
    assert client.put(f"{P}/characters/{hero}/height", json={"height_m": 0.4}).status_code == 400
    assert client.put(f"{P}/characters/{hero}/height", json={"height_m": 3.1}).status_code == 400
    assert client.put(f"{P}/characters/nobody/height", json={"height_m": 1.7}).status_code == 404
    assert client.get(f"/api/projects/nope/characters/{hero}/height").status_code == 404
    assert client.get(f"{P}/characters/{hero}/height").json() == {"id": hero, "height_m": 3.0, "rows": 60}


def test_conversion_uses_the_height_rows(client, heights, hero):
    """A motion with no adopted view to scale to is converted on the coarse grid of its own height (§436 E)."""
    spec = client.post(f"{P}/specs", json={"character_id": hero, "clip": "walk", "direction": "s"}).json()
    assert client.put(f"{P}/characters/{hero}/height", json={"height_m": 1.2}).json()["rows"] == 24
    cid = client.post(f"{P}/specs/{spec['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    cand = next(c for c in client.get(f"{P}/specs/{spec['id']}/candidates").json() if c["id"] == cid)
    assert "coarse grid to 24 rows" in " ".join(cand["report"]["conversion"]["notes"])


def test_archive_hides_the_character_and_restore_brings_it_back(client, heights, hero):
    assert hero in [c["id"] for c in client.get(f"{P}/characters").json()]
    assert client.post(f"{P}/characters/{hero}/archive").json() == {"id": hero, "archived": True}

    listed = client.get(f"{P}/characters").json()
    assert hero not in [c["id"] for c in listed] and all(c["archived"] == 0 for c in listed)
    everything = client.get(f"{P}/characters", params={"archived": True}).json()
    assert all("archived" in c for c in everything)
    assert next(c for c in everything if c["id"] == hero)["archived"] == 1
    assert client.get(f"{P}/characters/{hero}").status_code == 200   # archived, not deleted: its work is all still there

    assert client.post(f"{P}/characters/{hero}/restore").json() == {"id": hero, "archived": False}
    assert hero in [c["id"] for c in client.get(f"{P}/characters").json()]
    assert next(c for c in client.get(f"{P}/characters").json() if c["id"] == hero)["archived"] == 0
    assert client.post(f"{P}/characters/nobody/archive").status_code == 404


def test_export_pack_skips_archived_characters(client, heights, hero):
    """An archived character keeps its work but leaves the pack: not in the whole pack, and its own download is the same
    404 as a character with nothing approved (§436 B)."""
    spec = client.post(f"{P}/specs", json={"character_id": hero, "clip": "walk", "direction": "s"}).json()
    cand = client.post(f"{P}/specs/{spec['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    assert client.post(f"{P}/candidates/{cand}/approve").status_code == 200

    before = client.get(f"{P}/export/pack", params={"character": hero})
    assert before.status_code == 200 and any(n.startswith(f"{hero}/") for n in zipfile.ZipFile(io.BytesIO(before.content)).namelist())

    assert client.post(f"{P}/characters/{hero}/archive").json() == {"id": hero, "archived": True}
    assert client.get(f"{P}/characters/{hero}").json()["pack_clips"] == 0
    whole = client.get(f"{P}/export/pack")
    if whole.status_code == 200:   # other tests may have left their own approved clips in this shared project
        assert not any(n.startswith(f"{hero}/") for n in zipfile.ZipFile(io.BytesIO(whole.content)).namelist())
    else:
        assert whole.status_code == 404   # the archived character was the only thing in the pack
    own = client.get(f"{P}/export/pack", params={"character": hero})
    assert own.status_code == 404 and "no approved clips" in own.json()["detail"]

    assert client.post(f"{P}/characters/{hero}/restore").json() == {"id": hero, "archived": False}
    assert client.get(f"{P}/export/pack", params={"character": hero}).status_code == 200   # back in the pack


def test_delete_is_refused_while_a_draw_is_running(client, heights, hero):
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    sid = wb.db.insert("sheets", character_id=hero, status="running")
    assert client.delete(f"{P}/characters/{hero}").status_code == 409
    assert client.get(f"{P}/characters/{hero}").status_code == 200   # a refused delete leaves everything as it was
    wb.db.update("sheets", sid, status="failed")


def test_delete_zips_the_backup_first(client, heights, hero, tmp_projects):
    root = tmp_projects / "t_echo"
    spec = client.post(f"{P}/specs", json={"character_id": hero, "clip": "walk", "direction": "s"}).json()
    cand = client.post(f"{P}/specs/{spec['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    assert client.post(f"{P}/candidates/{cand}/approve").status_code == 200
    approved = root / "assets" / "approved" / hero
    assert approved.is_dir() and (root / "characters" / f"{hero}.json").is_file()

    r = client.delete(f"{P}/characters/{hero}")
    assert r.status_code == 200, r.text
    out = r.json()
    backup = Path(out["backup"])
    assert backup.is_file() and backup.parent == root / "trash"      # the recycle bin (§576), not a side folder
    assert out["removed"]["characters"] == 3 and out["removed"]["specs"] >= 1 and out["removed"]["candidates"] >= 1
    assert out["removed"]["files"] >= 3

    z = zipfile.ZipFile(backup)
    manifest = json.loads(z.read("trash.json"))
    rows = manifest["rows"]
    assert rows["characters"][0]["id"] == hero and rows["specs"] and rows["candidates"] and manifest["meta"]["roster"]
    assert f"characters/{hero}.json" in z.namelist()
    assert any(n.startswith(f"assets/approved/{hero}/") for n in z.namelist())

    # gone from the store, the folder and the roster link
    assert client.get(f"{P}/characters/{hero}").status_code == 404
    assert not (root / "characters" / f"{hero}.json").exists() and not approved.exists()
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    assert wb.db.all("SELECT id FROM specs WHERE character_id = ?", hero) == []
    assert wb.db.one("SELECT character_id FROM roster WHERE id = ?", hero)["character_id"] is None
    assert client.delete(f"{P}/characters/{hero}").status_code == 404


def test_delete_takes_the_height_row_with_it(client, heights, hero):
    """A character deleted for good leaves no height behind: its one row goes out of the game's table, the other entries and
    the file's one-entry-per-line layout stay, and the backup says what it took (§436 E)."""
    assert client.put(f"{P}/characters/{hero}/height", json={"height_m": 1.7}).json()["rows"] == 34
    assert hero in {row["id"] for row in json.loads(heights.read_text(encoding="utf-8"))}

    out = client.delete(f"{P}/characters/{hero}").json()
    rows = json.loads(heights.read_text(encoding="utf-8"))
    assert [row["id"] for row in rows] == ["hero_child", "luoya"]        # only that one entry went
    text = heights.read_text(encoding="utf-8")
    assert text.startswith("[\n") and text.endswith("\n]\n") and '  {"id": "luoya", "height": 1.5}\n' in text
    assert out["removed"]["heights"] == 1
    assert json.loads(zipfile.ZipFile(Path(out["backup"])).read("trash.json"))["meta"]["heights"] == \
        [{"id": hero, "height": 1.7}]


def test_humanoid_has_the_three_ages_by_default(client, heights, hero):
    """§581: a humanoid family always has 幼年 / 成年 / 老年 (the character itself is the adult); skipping one is archiving it."""
    chars = {c["variant_name"]: c for c in client.get(f"{P}/characters").json() if c["family_id"] == hero}
    assert set(chars) == {"幼年", "成年", "老年"}
    assert chars[hero]["variant_name"] == "成年" if hero in chars else True
    assert [chars[n]["life_stage_order"] for n in ("幼年", "成年", "老年")] == [0, 1, 2]


def test_sheet_draws_in_flight_do_not_lock_adopting_or_discarding_sheets(heights, hero):
    """Drawing more design sheets must not lock the finished ones: only views / motions work counts for adopt and discard."""
    import pytest
    from pixelpipe.workbench import CharacterBusy, get_workbench

    wb = get_workbench("t_echo")
    wb.db.insert("sheets", character_id=hero, status="running", meta={})
    try:
        with pytest.raises(CharacterBusy):
            wb._assert_character_idle(hero)                 # reset / delete still wait for it
        wb._assert_character_idle(hero, sheets=False)       # adopt / discard do not
    finally:
        with wb.db.conn() as conn:
            conn.execute("DELETE FROM sheets WHERE character_id = ? AND status = 'running'", (hero,))
