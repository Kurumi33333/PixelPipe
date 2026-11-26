import importlib.util
import os
import sys
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[2] / "scripts" / "clean_tmp.py"


@pytest.fixture
def cleaner(tmp_path, monkeypatch):
    spec = importlib.util.spec_from_file_location("cleanup_under_test", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    monkeypatch.setattr(module, "ROOT", tmp_path)
    monkeypatch.setattr(sys, "argv", [str(SCRIPT)])
    return module


def old_file(path):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text("fixture")
    os.utime(path, (1, 1))
    os.utime(path.parent, (1, 1))
    return path


def test_cleanup_only_removes_expired_scratch(cleaner, tmp_path):
    expired = old_file(tmp_path / "local/expired/probe.txt")
    retained = [old_file(tmp_path / f"local/{name}/keep.txt") for name in ("keep", "backup", "bin")]
    retained += [old_file(tmp_path / "projects/echo/local/pixelpipe.db"), old_file(tmp_path / "game/Build/Echo.exe")]
    recent = old_file(tmp_path / "local/active/new.txt")
    os.utime(recent, None)
    assert cleaner.main() == 0
    assert not expired.exists()
    assert all(path.exists() for path in retained + [recent])


def test_dry_run_and_invalid_age_do_not_delete(cleaner, tmp_path, monkeypatch):
    path = old_file(tmp_path / "local/old/file.txt")
    monkeypatch.setattr(sys, "argv", [str(SCRIPT), "--dry"])
    assert cleaner.main() == 0
    assert path.exists()
    monkeypatch.setattr(sys, "argv", [str(SCRIPT), "--days", "0"])
    with pytest.raises(SystemExit):
        cleaner.main()
    assert path.exists()


def test_cleanup_failure_is_reported(cleaner, tmp_path, monkeypatch):
    path = old_file(tmp_path / "local/old/file.txt")
    def denied(_):
        raise PermissionError("fixture lock")
    monkeypatch.setattr(cleaner.shutil, "rmtree", denied)
    assert cleaner.main() == 1
    assert path.exists()


def test_cleanup_does_not_follow_external_link(cleaner, tmp_path):
    outside = old_file(tmp_path / "outside/retained.txt")
    (tmp_path / "local").mkdir()
    try:
        (tmp_path / "local/link").symlink_to(outside.parent, target_is_directory=True)
    except OSError:
        pytest.skip("Creating symlinks requires Windows developer mode")
    assert cleaner.main() == 0
    assert outside.exists()
