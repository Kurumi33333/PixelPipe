"""The recycle bin (handbook §576): every user-facing delete lands in `<project>/trash/`, can be listed, restored and purged."""
import json
from pathlib import Path

import pytest

from conftest import BENCH_RAW

P = "/api/projects/t_echo"


@pytest.fixture()
def hero(reserve):
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    if not wb.db.one("SELECT id FROM roster WHERE id = 'trash_hero'"):
        reserve("t_echo", "trash_hero", name="回收站英雄")
    if not wb.db.one("SELECT id FROM characters WHERE id = 'trash_hero'"):
        wb.build_reserved("trash_hero", "回收站英雄", "main_character")
    return "trash_hero"


def _built(client, hero, tmp_projects):
    spec = client.post(f"{P}/specs", json={"character_id": hero, "clip": "walk", "direction": "s"}).json()
    cand = client.post(f"{P}/specs/{spec['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    assert client.post(f"{P}/candidates/{cand}/approve").status_code == 200
    return tmp_projects / "t_echo"


def test_character_delete_goes_to_the_bin_and_comes_back(client, hero, tmp_projects):
    root = _built(client, hero, tmp_projects)
    approved = root / "assets" / "approved" / hero
    assert approved.is_dir()
    out = client.delete(f"{P}/characters/{hero}").json()
    assert not approved.exists() and client.get(f"{P}/characters/{hero}").status_code == 404

    listing = client.get(f"{P}/trash").json()
    item = next(i for i in listing["items"] if i["id"] == out["trash_id"])
    assert item["kind"] == "character" and item["file_count"] >= 3 and item["row_counts"]["characters"] == 3

    assert client.post(f"{P}/trash/{item['id']}/restore").status_code == 200
    assert approved.is_dir() and client.get(f"{P}/characters/{hero}").status_code == 200
    assert all(i["id"] != item["id"] for i in client.get(f"{P}/trash").json()["items"])   # a restored item leaves the bin


def test_restore_refuses_to_overwrite_newer_work(client, hero, tmp_projects):
    root = _built(client, hero, tmp_projects)
    item_id = client.delete(f"{P}/characters/{hero}").json()["trash_id"]
    (root / "characters").mkdir(exist_ok=True)
    (root / "characters" / f"{hero}.json").write_text("{}", encoding="utf-8")   # something new sits where the old file was
    r = client.post(f"{P}/trash/{item_id}/restore")
    assert r.status_code == 400 and "同名" in r.json()["detail"]
    assert (root / "characters" / f"{hero}.json").read_text(encoding="utf-8") == "{}"   # untouched
    assert any(i["id"] == item_id for i in client.get(f"{P}/trash").json()["items"])    # and still in the bin
    (root / "characters" / f"{hero}.json").unlink()
    assert client.delete(f"{P}/trash/{item_id}").status_code == 200                    # purge: the only real delete
    assert client.post(f"{P}/trash/{item_id}/restore").status_code == 400


def test_rejected_candidate_and_sheet_go_to_the_bin(client, hero, tmp_projects):
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    root = _built(client, hero, tmp_projects)
    spec = client.post(f"{P}/specs", json={"character_id": hero, "clip": "walk", "direction": "n"}).json()
    cand = client.post(f"{P}/specs/{spec['id']}/import", json={"path": str(BENCH_RAW)}).json()["candidate"]
    assert client.post(f"{P}/candidates/{cand}/reject", json={"reasons": []}).status_code == 200
    assert client.delete(f"{P}/candidates/{cand}").status_code == 200
    assert wb.db.one("SELECT id FROM candidates WHERE id = ?", cand) is None
    item = next(i for i in wb.trash.list() if i["kind"] == "candidate" and i["meta"]["candidate"] == cand)
    wb.trash.restore(item["id"])
    assert wb.db.one("SELECT id FROM candidates WHERE id = ?", cand) is not None


def test_scrap_needs_a_reason_and_discard_ignores_paths_outside_the_project(client, hero, tmp_projects, tmp_path):
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    outside = tmp_path / "keep_me.txt"
    outside.write_text("x", encoding="utf-8")
    assert wb.trash.discard("junk", "outside", paths=[outside]) == {}
    assert outside.exists()
    with pytest.raises(TypeError):
        wb.trash.scrap(outside, "")
    tmp = tmp_projects / "t_echo" / "local" / "scratch.tmp"
    tmp.parent.mkdir(parents=True, exist_ok=True)
    tmp.write_text("x", encoding="utf-8")
    assert wb.trash.scrap(tmp, "scratch file of this test") and not tmp.exists()


def test_empty_and_legacy_backups(client, hero, tmp_projects):
    from pixelpipe.workbench import get_workbench

    wb = get_workbench("t_echo")
    _built(client, hero, tmp_projects)
    client.delete(f"{P}/characters/{hero}")
    legacy = tmp_projects / "t_echo" / "backups" / "characters" / "old.zip"
    legacy.parent.mkdir(parents=True, exist_ok=True)
    legacy.write_bytes(b"zip")
    listing = client.get(f"{P}/trash").json()
    assert any(b["path"] == "backups/characters/old.zip" for b in listing["legacy"])
    assert client.post(f"{P}/trash/legacy/purge", json={"path": "backups/characters/old.zip"}).status_code == 200
    assert client.post(f"{P}/trash/legacy/purge", json={"path": "project.json"}).status_code == 400
    assert not legacy.exists() and (tmp_projects / "t_echo" / "project.json").exists()
    assert client.post(f"{P}/trash/empty", json={"older_than_days": 1}).json()["purged"] == 0   # nothing that old
    assert client.post(f"{P}/trash/empty", json={}).json()["purged"] >= 1
    assert wb.trash.list() == []
