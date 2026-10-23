import json
import os
import shutil
import sys
import tempfile
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
BENCH_RAW = REPO / "projects" / "echo" / "assets" / "approved" / "adventurer_bench" / "walk_s" / "source_raw.png"
FZ2_RAW = REPO / "projects" / "echo" / "assets" / "approved" / "adventurer_fz2" / "walk_s" / "source_raw.png"

# Point the tool at a throw-away projects dir BEFORE pixelpipe is imported.
_TMP = Path(tempfile.mkdtemp(prefix="pixelpipe-test-"))
os.environ["PIXELPIPE_PROJECTS"] = str(_TMP)
os.environ["PIXELPIPE_FAKE_AGENT"] = "1"  # no Codex calls for bible drafts in tests
os.environ["PIXELPIPE_DISABLE_GENERATION"] = "1"  # tests must stub generation.generate; never spend quota


def _make_project(pid: str) -> Path:
    root = _TMP / pid
    root.mkdir()
    shutil.copy(REPO / "projects" / "echo" / "project.json", root / "project.json")
    (root / "characters").mkdir()
    shutil.copy(REPO / "projects" / "echo" / "characters" / "adventurer.json", root / "characters" / "adventurer.json")
    cfg = json.loads((root / "project.json").read_text(encoding="utf-8"))
    cfg["id"] = pid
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
def tmp_projects() -> Path:
    return _TMP


def pytest_sessionfinish(session, exitstatus):
    shutil.rmtree(_TMP, ignore_errors=True)
