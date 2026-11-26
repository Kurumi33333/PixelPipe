import os
import subprocess
import time

from pixelpipe import effects


def test_effect_updates_keep_local_edits_and_check_once_daily(tmp_path, monkeypatch):
    def git(repo, *args):
        return subprocess.check_output(["git", "-C", str(repo), *args], text=True).strip()

    def commit(name, content):
        (remote / name).write_text(content, encoding="utf-8")
        git(remote, "add", name)
        git(remote, "-c", "user.name=PixelPipe Test", "-c", "user.email=test@example.com", "commit", "-m", name)

    remote = tmp_path / "upstream"
    remote.mkdir()
    git(remote, "init", "-b", "main")
    commit("render.mjs", "original")
    local = tmp_path / "checkout"
    git(tmp_path, "clone", str(remote), str(local))
    (local / "render.mjs").write_text("local changes", encoding="utf-8")

    monkeypatch.setattr(effects, "FX_REPO", local)
    monkeypatch.setattr(effects, "CACHE", tmp_path / "cache")
    monkeypatch.setattr(effects, "available", lambda: True)
    monkeypatch.setattr(effects, "_catalog", {"revision": 0})
    monkeypatch.setattr(effects, "_read_catalog", lambda: {"revision": int(git(local, "rev-parse", "--short=12", "HEAD"), 16)})

    commit("new-effect.js", "new effect")
    effects.check_upstream()
    assert (local / "new-effect.js").is_file()
    assert (local / "render.mjs").read_text(encoding="utf-8") == "local changes"
    revision = effects.catalog()["revision"]
    assert revision and effects._render_cache("fire/torch").name == f"stock-{revision}"

    commit("another-effect.js", "another effect")
    effects.check_upstream()
    assert not (local / "another-effect.js").exists()

    commit("render.mjs", "conflicting upstream changes")
    marker = next(effects.CACHE.glob("pixelfx-checked-*"))
    past = time.time() - effects.UPDATE_INTERVAL - 1
    os.utime(marker, (past, past))
    effects.check_upstream()
    assert (local / "render.mjs").read_text(encoding="utf-8") == "local changes"
    assert not (local / "another-effect.js").exists()
    assert effects.catalog()["revision"] == revision
