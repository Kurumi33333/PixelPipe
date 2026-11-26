import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))

import export_openapi  # noqa: E402


def test_openapi_snapshot_is_current():
    """frontend/openapi.json feeds the generated front-end types; a changed API must be re-exported (scripts/export_openapi.py)."""
    out = export_openapi.OUT
    assert out.exists() and out.read_text(encoding="utf-8").replace("\r\n", "\n") == export_openapi.current(), \
        "frontend/openapi.json is stale: run `uv run python scripts/export_openapi.py` and `npm run gen:api` in frontend/"


def test_workflow_graph(client):
    P = "/api/projects/t_echo"
    wf = client.get(f"{P}/workflow").json()
    ids = [n["id"] for n in wf["nodes"]]
    assert ids == ["world", "roster", "sheets", "views", "cells", "review", "export"]
    assert wf["edges"] == [list(p) for p in zip(ids, ids[1:])]
    assert all(n["state"] in ("todo", "active", "done", "blocked") and n["hint"] for n in wf["nodes"])
    assert sum(n["state"] == "active" for n in wf["nodes"]) >= 1                  # there is always a next step to point at
    before = next(n for n in wf["nodes"] if n["id"] == "world")
    assert before["state"] == "active"

    client.post(f"{P}/world/docs", json={"name": "w.txt", "data": "5LiW55WM6KeC"})   # base64 of "世界观"
    after = {n["id"]: n for n in client.get(f"{P}/workflow").json()["nodes"]}
    assert after["world"]["state"] == "done" and after["world"]["count"] == 1
    assert client.get("/api/projects/nope/workflow").status_code == 404
    client.delete(f"{P}/world/docs/w.txt")  # the client is session-wide: leave the world docs as other tests expect them


def test_review_inbox_is_gone(client):
    """The inbox page is gone (§435): its route answers 404, the old Unity export too, and no hint text points at it."""
    assert client.get("/api/projects/t_echo/review").status_code == 404
    assert client.post("/api/projects/t_echo/export/unity", json={"assets_dir": "x"}).status_code == 404
    hints = " ".join(n["hint"] for n in client.get("/api/projects/t_echo/workflow").json()["nodes"])
    assert "收件箱" not in hints


def test_effect_preview_only_serves_stock_modules(client, tmp_path, monkeypatch):
    from pixelpipe import effects

    monkeypatch.setattr(effects, "FX_REPO", tmp_path)
    src = tmp_path / "src"
    for relative in ("core/index.js", "fx/fire/torch.js", "fx/custom/echo--effect.js"):
        module = src / relative
        module.parent.mkdir(parents=True, exist_ok=True)
        module.write_text("export const test = true;", encoding="utf-8")
    base = "/api/effects/preview/module"
    for relative in ("core/index.js", "fx/fire/torch.js", "123/core/index.js", "123/fx/fire/torch.js"):
        response = client.get(f"{base}/{relative}")
        assert response.status_code == 200
        assert response.headers["content-type"].startswith("text/javascript")
    assert client.get(f"{base}/fx/custom/echo--effect.js").status_code == 404
    assert client.get(f"{base}/123/fx/custom/echo--effect.js").status_code == 404
    assert client.get(f"{base}/fx/%2e%2e/core/index.js").status_code == 404
