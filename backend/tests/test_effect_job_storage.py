import json

from pixelpipe import effects_generate as effects


def test_effect_job_state_moves_to_project_local(tmp_path, monkeypatch):
    monkeypatch.setattr(effects, "_roots", {})
    monkeypatch.setattr(effects, "_loaded", set())
    monkeypatch.setattr(effects, "_jobs", {})
    legacy = tmp_path / "assets/effects-jobs.json"
    legacy.parent.mkdir()
    legacy.write_text(json.dumps([{"id": "failed", "pid": "echo", "status": "failed", "started": 1, "request": "preserve me"}]))
    assert effects.jobs(tmp_path, "echo")[0]["request"] == "preserve me"
    assert (tmp_path / "local/effects-jobs.json").exists()
    assert not legacy.exists()


def test_current_job_state_takes_precedence(tmp_path, monkeypatch):
    monkeypatch.setattr(effects, "_roots", {})
    monkeypatch.setattr(effects, "_loaded", set())
    monkeypatch.setattr(effects, "_jobs", {})
    current = tmp_path / "local/effects-jobs.json"
    current.parent.mkdir()
    current.write_text("[]")
    legacy = tmp_path / "assets/effects-jobs.json"
    legacy.parent.mkdir()
    legacy.write_text("invalid obsolete content")
    assert effects.jobs(tmp_path, "echo") == []
    assert current.read_text() == "[]"
