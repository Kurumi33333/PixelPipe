"""Project batch orchestration with real persisted jobs and offline candidate fixtures."""
from pathlib import Path

import pytest
from conftest import _make_project
from PIL import Image

from pixelpipe import wb_video
from pixelpipe.imaging import pixel_pusher
from pixelpipe.wb_batch import resume_batch_projects
from pixelpipe.workbench import get_workbench


@pytest.fixture
def bench(request, monkeypatch):
    pid = request.node.name
    _make_project(pid)
    bench = get_workbench(pid)
    monkeypatch.setattr(bench, "_resume_batch_production", lambda: None)
    monkeypatch.setattr(bench, "_enqueue_jobs", lambda *args, **kwargs: None)
    monkeypatch.setattr(pixel_pusher, "executable", lambda: Path("unused-pixel-pusher"))
    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    bench.p.cfg["animation_sets"]["humanoid_main"] = [
        {"clip": "view", "view": True, "frames": 1, "ms": 1000, "loop": False, "directions": ["s", "w", "n"]},
        {"clip": "idle", "frames": 2, "ms": 120, "loop": True, "directions": ["s", "w", "n"]},
    ]
    return bench


def _cast(bench, cid):
    bench.db.insert("roster", id=cid, name=cid, template="main_character", category="character")


def _design(bench, sheet_id):
    path = bench.p.runs_dir / f"test-sheet-{sheet_id}.png"
    path.parent.mkdir(parents=True, exist_ok=True)
    Image.new("RGB", (8, 8), "orange").save(path)
    bench.db.update("sheets", sheet_id, status="done", raw_path=str(path))


def _candidate(bench, cid, clip, direction, generation=None, verdict="pass"):
    spec = bench.db.one("SELECT id FROM specs WHERE character_id=? AND clip=? AND direction=?", cid, clip, direction)["id"]
    if generation is None:
        generation = bench.db.insert("generations", spec_id=spec, status="done", engine="codex")
    folder = bench.p.runs_dir / f"test-{generation}-{spec}"
    (folder / "frames").mkdir(parents=True)
    image = Image.new("RGBA", (8, 8), "orange")
    for file in ("raw.png", "sheet.png", "preview.gif", "frames/01.png"):
        image.save(folder / file)
    return bench.db.insert(
        "candidates", generation_id=generation, spec_id=spec, raw_path=str(folder / "raw.png"), conv_dir=str(folder),
        status="pending", play_order=[1], report={"overall": verdict, "gates": {}, "order": {"mean_step": 0},
                                                  "conversion": {"cell": [8, 8], "native_sizes": [[8, 8]]}},
    )


def test_batch_waits_for_design_then_completes_only_missing_cells(bench, client):
    _cast(bench, "unfinished")
    _cast(bench, "already_done")
    bench.roster_build(["already_done"])
    lock = bench._passed_file("already_done")
    lock.parent.mkdir(parents=True)
    lock.write_text("{}", encoding="utf-8")
    endpoint = f"/api/projects/{bench.p.id}/batch-production"
    response = client.post(endpoint)
    assert response.status_code == 200
    assert response.json()["total"] == 2
    bench._batch_tick()
    bench._batch_tick()
    sheets = bench.db.all("SELECT id FROM sheets WHERE character_id='unfinished' ORDER BY id")
    assert len(sheets) == 2
    sheet, extra = (s["id"] for s in sheets)
    _design(bench, sheet)
    bench.db.update("sheets", extra, status="failed")
    bench._batch_tick()
    assert client.get(endpoint).json()["review"][0]["character_id"] == "unfinished"
    assert not bench.db.all("SELECT id FROM generations")
    assert client.post(f"/api/projects/{bench.p.id}/characters/unfinished/sheets/{sheet}/approve").status_code == 200
    south_view = _candidate(bench, "unfinished", "view", "s")
    bench.approve(south_view)
    bench._batch_tick()
    generation = bench.db.one("SELECT * FROM generations WHERE status='queued'")
    assert generation["meta"]["only_views"] == ["n", "w"]
    bench.db.update("generations", generation["id"], status="done")
    for direction in "wn":
        _candidate(bench, "unfinished", "view", direction, generation["id"])
    south_idle = _candidate(bench, "unfinished", "idle", "s")
    bench.approve(south_idle)
    for _ in range(3):
        bench._batch_tick()
    motion = bench.db.one("SELECT * FROM generations WHERE engine='video'")
    assert set(motion["meta"]["video_specs"]) == {"w", "n"}
    bench.db.update("generations", motion["id"], status="done")
    for direction in "wn":
        _candidate(bench, "unfinished", "idle", direction, motion["id"])
    for _ in range(3):
        bench._batch_tick()
    assert client.get(endpoint).json() == {"total": 2, "working": 0, "done": 2, "review": [], "errors": []}
    assert all(bench.candidate(i)["status"] == "approved" for i in (south_view, south_idle))
    assert lock.read_text(encoding="utf-8") == "{}"
    assert client.post(endpoint).status_code == 200
    bench._batch_tick()
    assert len(bench.db.all("SELECT id FROM generations WHERE engine='video'")) == 1


def test_batch_reports_unusable_candidates_without_stopping_other_characters(bench):
    for cid in ("bad", "other"):
        _cast(bench, cid)
        bench.roster_build([cid])
    sheet = bench.db.insert("sheets", character_id="bad", status="done")
    _design(bench, sheet)
    bench.approve_sheet("bad", sheet)
    bench.start_batch_production()
    bench._batch_tick()
    job = bench.db.one("SELECT id FROM generations WHERE status='queued'")
    bench.db.update("generations", job["id"], status="done")
    failed = _candidate(bench, "bad", "view", "s", job["id"], verdict="warn")
    bench._batch_tick()
    status = bench.batch_production_status()
    assert status["working"] == 1 and status["errors"][0]["id"] == "bad"
    assert bench.candidate(failed)["status"] == "pending"
    assert bench.db.one("SELECT id FROM sheets WHERE character_id='other' AND status='queued'")


def test_batch_restart_reuses_existing_video_for_missing_directions(bench, monkeypatch):
    _cast(bench, "reuse")
    bench.roster_build(["reuse"])
    sheet = bench.db.insert("sheets", character_id="reuse", status="done")
    _design(bench, sheet)
    bench.approve_sheet("reuse", sheet)
    for direction in "swn":
        bench.approve(_candidate(bench, "reuse", "view", direction))
    south = _candidate(bench, "reuse", "idle", "s")
    bench.approve(south)
    ids = {r["direction"]: r["id"] for r in bench.db.all(
        "SELECT id, direction FROM specs WHERE character_id='reuse' AND clip='idle' AND direction != 'e'"
    )}
    gid = bench.db.insert("generations", spec_id=ids["s"], status="done", engine="video",
                          meta={"kind": "video", "video_specs": ids, "view_order": list("swn")})
    folder = bench.p.runs_dir / f"gen_{gid:05d}"
    folder.mkdir()
    (folder / "video.mp4").write_bytes(b"saved video")
    bench.db.update("generations", gid, run_dir=str(folder))
    bench.start_batch_production()
    resumed = []
    resume_batch_projects(resumed.append)
    assert bench.p.id in resumed
    bench._batch_tick()
    job = bench.db.one("SELECT * FROM generations WHERE id=?", gid)
    assert job["status"] == "queued"
    assert set(job["meta"]["retry_specs"]) == {ids["w"], ids["n"]}
    assert job["meta"]["retry_cut"].startswith("batch_cut_")
    assert bench.candidate(south)["status"] == "approved"
    assert [g["id"] for g in bench.db.all("SELECT id FROM generations WHERE engine='video'")] == [gid]
    converted = []
    monkeypatch.setattr(wb_video, "split_video_views", lambda path, count: [[] for _ in range(count)])
    monkeypatch.setattr(bench, "_write_video_cut", lambda source, spec, raw, chroma, **kw: raw.write_bytes(b"new cut"))
    monkeypatch.setattr(bench, "_add_candidate", lambda gen, spec, raw: converted.append((spec, raw)))
    bench.run_video(gid)
    assert bench.db.one("SELECT status FROM generations WHERE id=?", gid)["status"] == "done"
    assert {spec for spec, _ in converted} == {ids["w"], ids["n"]}
    assert all(raw.parent.name == job["meta"]["retry_cut"] for _, raw in converted)
    assert not (folder / "raw_s.png").exists()
