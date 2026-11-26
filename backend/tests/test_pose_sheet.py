"""One design reference and one draw supply the three combat-stance cells."""
from pathlib import Path

import pytest
import numpy as np
from PIL import Image

from conftest import _make_project
from pixelpipe.workbench import get_workbench
from pixelpipe.imaging.convert import Conversion
from pixelpipe.imaging.gates import run_static


@pytest.fixture
def bench(request, monkeypatch):
    _make_project(request.node.name)
    w = get_workbench(request.node.name)
    monkeypatch.setattr(w, "_enqueue_jobs", lambda *args, **kwargs: None)
    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "synthetic")
    w.p.cfg["animation_sets"]["humanoid_main"] = [
        {"clip": "view", "view": True, "frames": 1, "ms": 1000, "directions": ["s", "w", "n"]},
        {"clip": "stance", "pose_still": True, "frames": 1, "ms": 1000, "directions": ["s", "w", "n"]},
        {"clip": "battle_idle", "start": "stance", "frames": 6, "ms": 160, "loop": True, "directions": ["s", "w", "n"]},
    ]
    w.db.insert("roster", id="fighter", name="fighter", template="main_character", category="character")
    w.roster_build(["fighter"])
    raw = w.p.runs_dir / "design.png"
    raw.parent.mkdir(parents=True, exist_ok=True)
    Image.new("RGB", (300, 200), "magenta").save(raw)
    sheet = w.db.insert("sheets", character_id="fighter", status="done", raw_path=str(raw))
    w.db.update("characters", "fighter", sheet_id=sheet)
    monkeypatch.setattr(w, "process_candidate", lambda cid: None)
    return w


def test_one_draw_supplies_three_stances_from_design(bench):
    specs = bench._view_specs("fighter", "stance")
    spec = bench.spec(specs["w"]["id"])
    assert "exactly THREE views" in spec["prompt"]
    assert "front, side (facing the LEFT edge), back" in spec["prompt"]
    assert bench._refs(spec) == [bench._sheet_ref("fighter")]
    assert all(c["ready"] for c in bench.character_detail("fighter")["cells"] if c["still"])

    gid, = bench.draw(spec["id"], 1)
    job = bench.db.one("SELECT * FROM generations WHERE id = ?", gid)
    assert job["spec_id"] == specs["s"]["id"]
    assert job["meta"]["pose_specs"] == {d: specs[d]["id"] for d in ("s", "w", "n")}
    listed = next(g for g in bench.generations_list() if g["id"] == gid)
    assert set(listed["spec_ids"]) == {s["id"] for s in specs.values()}
    assert all(c["pending_draws"] == 1 for c in bench.character_detail("fighter")["cells"] if c["still"])
    bench.run_generation(gid)
    cuts = bench.db.all("SELECT spec_id, raw_path FROM candidates WHERE generation_id = ?", gid)
    assert {c["spec_id"] for c in cuts} == {s["id"] for s in specs.values()}
    assert all(Path(c["raw_path"]).is_file() for c in cuts)


def test_partial_stance_fill_keeps_other_cells(bench):
    specs = bench._view_specs("fighter", "stance")
    gid, = bench.draw(specs["n"]["id"], 1, only_views={"w", "n"})
    bench.run_generation(gid)
    cuts = bench.db.all("SELECT spec_id FROM candidates WHERE generation_id = ?", gid)
    assert {c["spec_id"] for c in cuts} == {specs[d]["id"] for d in ("w", "n")}


@pytest.mark.parametrize("height,raw_height,verdict", [(71, 89, "fail"), (89, 71, "pass")])
def test_stance_height_gate_checks_output_not_original(bench, height, raw_height, verdict):
    frame = np.full((height + 2, 44, 4), 255, dtype=np.uint8)
    conv = Conversion(frames=[frame], cell=(44, height + 2), block_px=(8, 8),
                      native_sizes=[(40, height)], palette=np.array([[0, 0, 0]]),
                      boxes=[(0, 0, 40, height)], raw_height=raw_height)
    sheet = Image.new("RGB", (100, 100), "magenta")
    result = run_static(sheet, conv, bench.p, {}, size_band=False, own_height=89)
    gate = result["gates"]["G6_size"]
    assert gate["native_height"] == height
    assert gate["verdict"] == verdict
    if verdict == "fail":
        assert result["overall"] == "fail"


def test_battle_video_snapshots_adopted_stances_and_requires_all_views(bench, monkeypatch):
    from pixelpipe import videojob
    from pixelpipe.imaging import pixel_pusher
    from pixelpipe.prompts import compile_video_prompt

    monkeypatch.setattr(pixel_pusher, "executable", lambda: Path("unused"))
    monkeypatch.setattr(videojob, "REAL", False)
    sid = bench._view_specs("fighter", "battle_idle")["s"]["id"]
    with pytest.raises(ValueError, match="战斗姿势"):
        bench.draw_video(sid)
    specs = bench._view_specs("fighter", "stance")
    colors = [(210, 55, 45), (45, 150, 35), (30, 55, 220)]
    for d, color in zip(("s", "w", "n"), colors):
        folder = bench.p.runs_dir / f"adopted-{d}"
        (folder / "frames").mkdir(parents=True)
        Image.new("RGBA", (20, 60), (*color, 255)).save(folder / "frames" / "01.png")
        gid = bench.db.insert("generations", spec_id=specs[d]["id"], status="done", engine="codex")
        bench.db.insert("candidates", spec_id=specs[d]["id"], generation_id=gid,
                        raw_path=str(folder / "frames" / "01.png"), conv_dir=str(folder), status="approved")
    gid, = bench.draw_video(sid)
    meta = bench.db.one("SELECT meta FROM generations WHERE id=?", gid)["meta"]
    reference = np.asarray(Image.open(meta["reference_image"]))
    for i, color in enumerate(colors):
        assert np.array_equal(reference[512, i * 512 + 256], color)
    # Replacing adopted artwork later does not change this already queued input.
    Image.new("RGBA", (20, 60), "yellow").save(bench.p.runs_dir / "adopted-s" / "frames" / "01.png")
    assert np.array_equal(np.asarray(Image.open(meta["reference_image"])), reference)
    spec = bench.spec(sid)
    prompt = compile_video_prompt(bench.p, ["s", "w", "n"], "battle_idle", clip_def=spec["clip_def"])
    assert "三面战斗姿势图" in prompt and "直接从它开始动" in prompt
