"""Recovery contracts shared by workbench operations and the file transaction."""
import json
import zipfile
from contextlib import ExitStack
from pathlib import Path

import pytest

from pixelpipe import wb_library
from pixelpipe.config import DEFAULTS, Project
from pixelpipe.wb_files import FileMutationBatch
from pixelpipe.workbench import Workbench


@pytest.fixture
def open_bench(tmp_path):
    project = Project("recovery", tmp_path, DEFAULTS)
    with ExitStack() as stack:
        def open_project():
            bench = Workbench(project)
            stack.callback(bench.db.conn().close)
            return bench

        yield open_project


@pytest.fixture
def populated_library(open_bench):
    bench = open_bench()
    asset = bench.p.approved_dir / "unit" / "frame.png"
    asset.parent.mkdir(parents=True)
    asset.write_bytes(b"original frame")
    bench.p.characters_dir.mkdir()
    bench.db.insert("roster", id="unit", name="Unit", template="main_character")
    return bench, asset


def test_failed_clear_restores_files_and_database(populated_library, monkeypatch):
    bench, asset = populated_library
    replace = wb_library.os.replace

    def fail_after_first_move(source, target):
        if Path(source) == bench.p.characters_dir:
            raise OSError("injected staging failure")
        return replace(source, target)

    with monkeypatch.context() as patch:
        patch.setattr(wb_library.os, "replace", fail_after_first_move)
        with pytest.raises(OSError, match="injected staging failure"):
            bench.clear_library(roster=True)

    assert asset.read_bytes() == b"original frame"
    assert bench.db.one("SELECT name FROM roster WHERE id = 'unit'")["name"] == "Unit"
    assert not bench.db.all("SELECT id FROM library_clear_ops")


def test_restart_finalizes_committed_clear(populated_library, open_bench, monkeypatch):
    bench, asset = populated_library
    rmtree = wb_library.shutil.rmtree

    def fail_cleanup(path, *args, **kwargs):
        if Path(path).name.endswith(".staging"):
            raise PermissionError("injected cleanup failure")
        return rmtree(path, *args, **kwargs)

    with monkeypatch.context() as patch:
        patch.setattr(wb_library.shutil, "rmtree", fail_cleanup)
        result = bench.clear_library(roster=True)

    stage = Path(result["staging"])
    assert result["cleanup_pending"] and stage.is_dir()
    with zipfile.ZipFile(result["backup"]) as archive:
        assert archive.read(asset.relative_to(bench.p.root).as_posix()) == b"original frame"

    restarted = open_bench()
    assert not stage.exists()
    assert not asset.exists()
    assert not restarted.db.all("SELECT id FROM library_clear_ops")


def test_restart_restores_uncommitted_clear(populated_library, open_bench):
    bench, asset = populated_library
    backup_dir = bench._library_backup_dir(create=True)
    backup = backup_dir / "before.zip"
    with zipfile.ZipFile(backup, "w") as archive:
        archive.write(asset, asset.relative_to(bench.p.root).as_posix())
    stage = backup_dir / ".cafebabe.staging"
    rel = bench.p.approved_dir.relative_to(bench.p.root)
    (stage / rel).parent.mkdir(parents=True)
    bench.p.approved_dir.rename(stage / rel)
    (stage / "manifest.json").write_text(json.dumps({
        "backup": backup.relative_to(bench.p.root).as_posix(),
        "directories": [rel.as_posix()],
        "documents": [],
    }), encoding="utf-8")

    restarted = open_bench()
    assert asset.read_bytes() == b"original frame"
    assert not stage.exists()
    assert restarted.db.one("SELECT name FROM roster WHERE id = 'unit'")["name"] == "Unit"


def test_roster_file_transaction_rolls_back_after_files_were_written(open_bench, monkeypatch):
    bench = open_bench()
    doc = bench.p.world_path
    doc.write_bytes(b"original text")
    commit = FileMutationBatch.commit

    def fail_before_database_commit(batch):
        commit(batch)
        assert doc.read_bytes() == b"edited text"
        raise OSError("injected failure before database commit")

    monkeypatch.setattr(FileMutationBatch, "commit", fail_before_database_commit)
    with pytest.raises(OSError, match="injected failure before database commit"):
        with bench._roster_file_transaction():
            bench.db.insert("roster", id="unit", name="Unit", template="main_character")
            bench._write_project_file(doc, b"edited text")

    assert doc.read_bytes() == b"original text"
    assert bench.db.one("SELECT id FROM roster WHERE id = 'unit'") is None
    assert not bench.db.all("SELECT id FROM roster_apply_ops")
