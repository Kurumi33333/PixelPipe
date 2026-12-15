from types import SimpleNamespace

import pytest

from pixelpipe import api_draws, cli


def run(*argv):
    return cli.execute(cli.parser().parse_args(argv))


@pytest.mark.parametrize(("command", "suffix", "body"), [
    (["draw", "4"], "/draw", {"n": 1, "engine": "codex"}),
    (["draw", "4", "--engine", "flow"], "/draw", {"n": 1, "engine": "flow_image"}),
    (["video", "4"], "/draw-video", {"n": 1}),
])
def test_dry_run_then_single_submit(monkeypatch, command, suffix, body):
    writes = []

    def request(url, data=None):
        if data is None:
            return {"id": 4, "character_id": "hero", "large": "hidden"}
        writes.append((url, data))
        return {"generations": [9]}

    monkeypatch.setattr(cli, "request", request)
    assert run(*command)["submitted"] is False
    assert not writes
    assert run("-p", "demo", *command, "--submit") == {"generations": [9]}
    assert writes == [(cli.BASE + "/projects/demo/specs/4" + suffix, body)]


def test_texture_reuse_and_follow(monkeypatch):
    writes = []

    def request(url, data=None):
        if url.endswith("/66"):
            return {"id": 66, "status": "approved", "texture_id": "tile"}
        if data:
            writes.append({**data, "id": 66, "status": "queued"})
            return writes[-1]
        return {"items": writes, "families": {"soil": "泥土"}}

    monkeypatch.setattr(cli, "request", request)
    command = ["texture", "soil", "tile", "潮湿泥土", "--submit"]
    assert run(*command)["id"] == 66
    assert run(*command)["reused"]
    assert len(writes) == 1
    assert run("job", "texture", "66")["albedo"].endswith("/tile/file/albedo")


def test_search_and_export(monkeypatch):
    def request(url, data=None):
        if data is None:
            return {"items": [{"id": "a", "name": "草地", "large": [1, 2]}, {"id": "b", "name": "石砖"}]}
        assert url.endswith("/tools/textures/a/export")
        assert data == {"name": "草地", "directory": "textures"}
        return {"written": ["tile_d.png"], "item": {}}

    monkeypatch.setattr(cli, "request", request)
    assert run("search", "texture", "草") == {"total": 1, "items": [{"id": "a", "name": "草地"}]}
    assert run("export", "a") == {"written": ["tile_d.png"]}


def test_job_keeps_both_verdicts(monkeypatch, client):
    workbench = SimpleNamespace(
        generations_list=lambda gid: [{"id": gid, "status": "done"}] if gid == 8 else [],
        db=SimpleNamespace(all=lambda sql, gid: [{"id": 3, "spec_id": 4, "status": "approved", "report": {"overall": "fail"}}]),
    )
    monkeypatch.setattr(api_draws, "wb", lambda pid: workbench)
    monkeypatch.setattr(cli, "request", lambda url: client.get(url.replace(cli.BASE, '/api')).json())
    candidate = run("job", "generation", "8")["candidates"][0]
    assert candidate["status"] == "approved" and candidate["gate"] == "fail"
    assert client.get("/api/projects/echo/generations/9999").status_code == 404


def test_character_and_candidate_list(monkeypatch):
    def request(url, data=None, method=None):
        if url.endswith("/characters/melia"):
            return {
                "id": "melia",
                "name": "梅莉娅",
                "variant_name": "成年",
                "template": "npc",
                "sheet_id": 359,
                "progress": {"approved": 9, "total": 9},
                "step_states": {"sheet": "done"},
                "sheets": [{"id": 359, "status": "done", "pick": "approved", "raw_path": "huge"}],
                "cells": [{"spec_id": 1302, "clip": "view", "direction": "s", "status": "approved", "pending_draws": 0, "extra": 1}],
            }
        assert url.endswith("/specs/1450/candidates")
        return [{"id": 1398, "status": "pending", "engine": "flow_image", "report": {"overall": "pass"}}]

    monkeypatch.setattr(cli, "request", request)
    ch = run("character", "melia")
    assert ch["id"] == "melia" and ch["sheets"] == [{"id": 359, "status": "done", "pick": "approved"}]
    assert ch["cells"] == [{"spec_id": 1302, "clip": "view", "direction": "s", "status": "approved", "pending_draws": 0}]
    assert run("candidate", "list", "1450") == [{"id": 1398, "status": "pending", "engine": "flow_image", "gate": "pass"}]


def test_restart_and_purge_dry_run_and_submit(monkeypatch):
    calls = []

    def request(url, data=None, method=None):
        calls.append((method, url, data))
        return {"ok": True}

    monkeypatch.setattr(cli, "request", request)
    assert run("restart", "melia")["submitted"] is False
    assert run("purge", "melia", "motions")["submitted"] is False
    assert not calls

    assert run("restart", "melia", "--submit") == {"ok": True}
    assert run("purge", "melia", "motions", "--submit") == {"ok": True}
    assert calls == [
        ("POST", cli.BASE + "/projects/echo/characters/melia/restart", None),
        (None, cli.BASE + "/projects/echo/characters/melia/purge-rejected", {"scope": "motions"}),
    ]


def test_sheet_lifecycle_dry_run_and_submit(monkeypatch, tmp_path):
    calls = []
    img = tmp_path / "melia.png"
    img.write_bytes(b"png")

    def request(url, data=None, method=None):
        calls.append((method, url, data))
        return {"ok": True}

    monkeypatch.setattr(cli, "request", request)
    assert run("sheet", "melia", "draw", "--n", "2", "--engine", "flow")["submitted"] is False
    assert run("sheet", "melia", "delete", "360")["submitted"] is False
    assert not calls

    run("sheet", "melia", "draw", "--n", "2", "--engine", "flow", "--submit")
    run("sheet", "melia", "import", str(img), "--submit")
    run("sheet", "melia", "approve", "359", "--submit")
    run("sheet", "melia", "reject", "360", "--submit")
    run("sheet", "melia", "delete", "360", "--submit")
    assert calls == [
        (None, cli.BASE + "/projects/echo/characters/melia/sheets", {"n": 2, "engine": "flow"}),
        (None, cli.BASE + "/projects/echo/characters/melia/sheets/import", {"path": str(img.resolve()), "approve": False}),
        ("POST", cli.BASE + "/projects/echo/characters/melia/sheets/359/approve", None),
        ("POST", cli.BASE + "/projects/echo/characters/melia/sheets/360/reject", None),
        ("DELETE", cli.BASE + "/projects/echo/characters/melia/sheets/360", None),
    ]


def test_candidate_lifecycle_and_draw_options(monkeypatch, tmp_path):
    calls = []
    img = tmp_path / "view_s.png"
    img.write_bytes(b"png")

    def request(url, data=None, method=None):
        if data is None and method is None:
            return {"id": 4, "character_id": "hero", "clip": "idle", "direction": "s"}
        calls.append((method, url, data))
        return {"ok": True}

    monkeypatch.setattr(cli, "request", request)
    assert run("candidate", "delete", "99")["submitted"] is False
    assert not calls

    run("candidate", "import", "1446", str(img), "--submit")
    run("candidate", "approve", "99", "--force", "--submit")
    run("candidate", "unapprove", "99", "--submit")
    run("candidate", "reject", "99", "--reason", "比例不对", "--submit")
    run("candidate", "delete", "99", "--submit")
    run("draw", "4", "--engine", "flow", "--submit")
    run("draw", "4", "--engine", "flow", "--model", "Nano Banana 3", "--thinking", "高", "--confirm-cooldown", "123.5", "--submit")
    assert calls == [
        (None, cli.BASE + "/projects/echo/specs/1446/import", {"path": str(img.resolve())}),
        ("POST", cli.BASE + "/projects/echo/candidates/99/approve?force=true", None),
        ("POST", cli.BASE + "/projects/echo/candidates/99/unapprove", None),
        (None, cli.BASE + "/projects/echo/candidates/99/reject", {"reasons": ["比例不对"]}),
        ("DELETE", cli.BASE + "/projects/echo/candidates/99", None),
        (None, cli.BASE + "/projects/echo/specs/4/draw", {"n": 1, "engine": "flow_image"}),
        (
            None,
            cli.BASE + "/projects/echo/specs/4/draw",
            {
                "n": 1,
                "engine": "flow_image",
                "flow_image_options": {"model": "Nano Banana 3", "thinking": "高"},
                "confirmed_cooldown_until": 123.5,
            },
        ),
    ]


def test_sheet_import_waits_for_review_even_with_existing_pick(client, reserve, monkeypatch, tmp_path):
    from PIL import Image

    reserve("t_echo", "cli_import", "验收测试", "small_creature")
    result = client.post("/api/projects/t_echo/characters", json={
        "id": "cli_import", "name": "验收测试", "template": "small_creature",
    })
    assert result.status_code == 200, result.text
    cid = result.json()["id"]
    img = tmp_path / "test.png"
    Image.new("RGB", (32, 32), "green").save(img)

    def request(url, data=None, method=None):
        response = client.request(method or "POST", "/api" + url.removeprefix(cli.BASE), json=data)
        assert response.status_code == 200, response.text
        return response.json()

    monkeypatch.setattr(cli, "request", request)
    command = ("-p", "t_echo", "sheet", cid)
    preview = run(*command, "import", str(img))
    assert not preview["submitted"] and not preview["body"]["approve"]
    first = run(*command, "import", str(img), "--submit")
    assert not first["sheet_id"] and len(first["review_sheets"]) == 1
    sid = first["review_sheets"][0]
    run(*command, "approve", str(sid), "--submit")
    second = run(*command, "import", str(img), "--submit")
    assert second["sheet_id"] == sid
    assert len(second["sheets"]) == 2
    assert any(s["id"] != sid and s["pick"] == "pending" for s in second["sheets"])
