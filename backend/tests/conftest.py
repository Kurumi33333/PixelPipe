import json
import os
import shutil
import tempfile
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


def pytest_sessionfinish(session, exitstatus):
    shutil.rmtree(_TMP, ignore_errors=True)
