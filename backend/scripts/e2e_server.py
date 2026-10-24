"""Backend for Playwright e2e tests: a throw-away projects dir with one project ("e2e")
cloned from projects/echo (config + characters only), served on 127.0.0.1:8010.

Usage: uv run python scripts/e2e_server.py [--port 8010]
"""
import argparse
import json
import os
import shutil
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8010)
    args = ap.parse_args()

    tmp = Path(tempfile.mkdtemp(prefix="pixelpipe-e2e-"))
    root = tmp / "e2e"
    (root / "characters").mkdir(parents=True)
    cfg = json.loads((REPO / "projects" / "echo" / "project.json").read_text(encoding="utf-8"))
    cfg.update(id="e2e", name="E2E 测试项目")
    # The imported bench / fz2 fixtures are plain walk sheets: they predate the pose-guided walk, mirrored second half and gait gate.
    # Review-flow tests need their original pass / fail verdicts, so the clone drops those project-specific refinements.
    for clips in cfg.get("animation_sets", {}).values():
        for clip in clips:
            clip.pop("pose_guide", None)
            clip.pop("mirror_half", None)
    # The fixtures are 68-81px figures; echo's humanoids are now locked to a 64x64 cell, so the clone keeps the roomier test class.
    for k in ("humanoid_adult", "humanoid_child", "humanoid_elder"):
        cfg["classes"][k].update(native_height_px=[60, 72], cell=[64, 96])
    (root / "project.json").write_text(json.dumps(cfg, ensure_ascii=False), encoding="utf-8")
    for f in (REPO / "backend" / "tests" / "fixtures").glob("*.json"):
        shutil.copy(f, root / "characters" / f.name)
    os.environ["PIXELPIPE_PROJECTS"] = str(tmp)
    os.environ["PIXELPIPE_DISABLE_GENERATION"] = "1"  # e2e never spends real quota
    os.environ["PIXELPIPE_FAKE_GENERATION"] = "synthetic"  # ...but the draw button works (offline sheets)
    os.environ.setdefault("PIXELPIPE_FAKE_PROFILE", "good")  # deterministic keepers
    os.environ["PIXELPIPE_FAKE_AGENT"] = "1"  # deterministic bible drafts
    print(f"e2e projects dir: {tmp}", flush=True)

    # The gait gate is calibrated on real clips; the procedural offline sheets are not gait-realistic and must not block approval.
    from pixelpipe.workbench import Workbench

    Workbench.BLOCKING_GATES = tuple(g for g in Workbench.BLOCKING_GATES if g != "G8_gait")

    import uvicorn  # imported after the env var so pixelpipe.config picks it up

    try:
        uvicorn.run("pixelpipe.api:app", host="127.0.0.1", port=args.port, log_level="warning")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main()
