"""Exercise GridRoom file round trips outside the Unity project."""
import json

from pixelpipe import api_gridroom as rooms


def test_gridroom_roundtrip(client, monkeypatch, tmp_path):
    monkeypatch.setattr(rooms, "ROOMS_DIR", tmp_path)
    base = "/api/projects/t_echo/gridrooms"
    body = {"fileStem": "demo", "roomId": "Demo", "displayName": "林道"}
    assert client.post(base, json=body).status_code == 200
    assert client.post(base, json=body).status_code == 409
    path = tmp_path / "demo.json"
    plan = json.loads(path.read_text(encoding="utf-8"))
    assert len(plan["levelRows"]) == 18 and plan["surfaceRows"][0] == "G" * 26
    plan.update(
        landscape={"trail": [{"x": 1.25, "y": 2, "z": 3}], "candidates": 17},
        props=[{"id": "pine", "layer": "bg_forest", "gx": 1.75, "gz": 3.5}],
        portals=[{"targetRoom": "South", "direction": "South", "widthCells": 2}],
        structures=[{"id": "home", "prefabKeyword": "cottage", "addDoorLight": True}],
        overheadLines=[{"ax": 1, "bx": 2}], extension={"key": True},
    )
    path.write_text(json.dumps(plan), encoding="utf-8-sig")
    url = base + "/demo"
    assert client.get(url).json()["plan"] == plan
    plan["surfaceRows"][0] = "W" + "G" * 25
    assert client.put(url, json=plan).status_code == 200
    assert client.get(url).json()["plan"] == plan
    assert client.put(url, json={**plan, "levelRows": []}).status_code == 400
    assert client.get(url).json()["plan"] == plan
