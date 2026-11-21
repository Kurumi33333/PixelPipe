import json
import os
import shutil
import tempfile
import time
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
FIXTURES = Path(__file__).parent / "fixtures"
BENCH_RAW = FIXTURES / "bench_walk_s_raw.png"
FZ2_RAW = FIXTURES / "fz2_walk_s_raw.png"

# Point the tool at a throw-away projects dir BEFORE pixelpipe is imported.
_TMP = Path(tempfile.mkdtemp(prefix="pixelpipe-test-"))
os.environ["PIXELPIPE_PROJECTS"] = str(_TMP)
os.environ["PIXELPIPE_FAKE_AGENT"] = "1"  # no Codex calls for bible drafts in tests
os.environ["PIXELPIPE_DISABLE_GENERATION"] = "1"  # tests must stub generation.generate; never spend quota


def _make_project(pid: str) -> Path:
    root = _TMP / pid
    root.mkdir()
    shutil.copy(FIXTURES / "project.json", root / "project.json")
    (root / "characters").mkdir()
    shutil.copy(FIXTURES / "adventurer.json", root / "characters" / "adventurer.json")
    cfg = json.loads((root / "project.json").read_text(encoding="utf-8"))
    cfg["id"] = pid
    cfg.setdefault("gates", {})["gait"] = False   # the fake generator draws stick figures: not a gait calibration set
    (root / "project.json").write_text(json.dumps(cfg), encoding="utf-8")
    return root


_make_project("t_echo")
_make_project("t_other")


@pytest.fixture(scope="session")
def client():
    from fastapi.testclient import TestClient

    from pixelpipe.api import app

    return TestClient(app)


@pytest.fixture(scope="session")
def reserve():
    """Assets are only built from the roster; tests that need one directly reserve its entry here (the app does it via a reviewed proposal)."""
    from pixelpipe.workbench import get_workbench

    def go(pid: str, rid: str, name: str = "", template: str = "main_character", category: str | None = None) -> None:
        get_workbench(pid).db.insert("roster", id=rid, name=name or rid, template=template, category=category)

    return go


@pytest.fixture(scope="session")
def tmp_projects() -> Path:
    return _TMP


@pytest.fixture
def adopt_creature_views(client, monkeypatch):
    def adopt(pid: str, cid: str) -> dict:
        project = f"/api/projects/{pid}"
        url = f"{project}/characters/{cid}"
        detail = client.get(url).json()
        views = [c for c in detail["cells"] if c["clip"] == "view"]
        with monkeypatch.context() as fake:
            fake.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
            if detail["sheet_id"] is None:
                sheet = client.post(f"{url}/sheets", json={"n": 1}).json()["sheets"][0]
                deadline = time.monotonic() + 30
                while time.monotonic() < deadline:
                    state = client.get(url).json()["sheets"][-1]["status"]
                    if state in ("done", "failed"):
                        break
                    time.sleep(0.1)
                response = client.post(f"{url}/sheets/{sheet}/approve")
                assert response.status_code == 200, response.text
            response = client.post(f"{project}/specs/{views[0]['spec_id']}/draw", json={"n": 1})
            assert len(response.json()["generations"]) == 1, response.text
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline:
                detail = client.get(url).json()
                views = [c for c in detail["cells"] if c["clip"] == "view"]
                if all(c["status"] == "review" for c in views):
                    break
                time.sleep(0.1)
            assert all(c["status"] == "review" for c in views), views
        sets = client.get(f"{url}/view-sets").json()
        assert len(sets) == 1 and set(sets[0]["views"]) == {"s", "w", "n"}
        result = client.post(f"{project}/candidates/{sets[0]['views']['w']['id']}/approve-set").json()
        assert all(c["status"] == "approved" for c in result["cells"] if c["clip"] == "view")
        return result

    return adopt


def pytest_sessionfinish(session, exitstatus):
    shutil.rmtree(_TMP, ignore_errors=True)
