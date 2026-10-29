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
