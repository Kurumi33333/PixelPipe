"""Flow image jobs that draw a motion sheet directly in the signed-in browser."""
from __future__ import annotations

import time
from pathlib import Path

from . import generation, videojob
from .config import REPO_ROOT
from .flow_image_options import FlowImageOptions
from .prompt_common import DIRECTIONS_ZH

ENGINE = "flow_image"
BACKGROUND = "#FF00FF"
_ASSETS = REPO_ROOT / "backend" / "assets" / "flow"
_MOTIONS = {"idle": "待机", "walk": "行走", "run": "奔跑"}
STAGES = [("queue", "排队"), ("prepare", "准备参考图"), ("image", "Flow 生图"), ("download", "取回原图"), ("gates", "转像素与检查")]


def flow_image_guide_info(clip: str, direction: str) -> dict | None:
    if clip not in _MOTIONS or not (_ASSETS / f"{clip}_{direction}.png").is_file():
        return None
    if clip == "idle":
        return {"layout": (3, 1), "order": [1, 2, 3, 2], "durations": [240, 180, 240, 180]}
    return {"layout": (3, 2), "order": list(range(1, 7)), "durations": [130 if clip == "walk" else 80] * 6}


def run_images(folder: Path) -> list[Path]:
    return sorted(p for p in folder.glob("raw_*") if p.suffix in (".png", ".jpg", ".webp"))


def _build_flow_prompt(clip: str, direction: str, cols: int, rows: int) -> str:
    placement = "严格保持网格、姿势、顺序、间距、人物比例与脚底基线。"
    action = "按参考图逐格保留脚步、摆臂和动作相位。"
    size = "每帧角色的大小一致，保留动作本身的起伏。"
    if clip == "idle":
        action = (
            "第 1 帧严格对齐第二张参考图的站姿、朝向、体型与双脚位置。"
            "全部 3 帧腰带以下（裤腿与双靴）完全静止不动，双腿自然并拢贴合、两腿之间无空隙，严禁横向张腿、外八字或切换站姿。"
            "全部 3 帧头部、刘海、脸型、五官与双眼保持原地稳住不动（不上下大幅跳动、不重绘变形）。"
            "呼吸起伏集中在胸口、双肩、披风、衣摆与双臂：第 1 帧放松呼气，第 2 帧胸肩与双臂吸气上抬 1 个像素块，"
            "第 3 帧吸气到顶点上抬 2 个像素块、衣摆与披风随呼吸自然舒展，严禁三帧画成完全一样的静止图。"
        )
        if direction == "s":
            action += (
                "所有 3 帧的头部、刘海、五官与双眼大小位置必须与第二张参考图完全一致，"
                "保持对称清晰、不歪斜不扭曲。"
            )
        size = "全程保持同一角色的体型、头身比和像素块大小，与第二张参考图完全一致。"
    elif clip == "walk":
        placement = "保持参考图的网格与动作顺序，每格留足间距。"
        action = (
            "按参考图每格的步态相位和站距，给新角色自然重画姿势。"
            "六帧连起来是一个完整走路循环，能看清左右脚交替迈出、落地和抬起，双臂与腿自然反向摆动。"
            "双腿从身体下方交会的过渡帧保持参考图的窄站距，双脚靠近身体中线，一脚承重，另一脚从旁掠过。"
            "支撑脚踏在地面，摆动脚可以抬起，头肩和身体重心随步态轻微起伏。"
        )
        if direction in ("s", "n"):
            action += (
                "严格还原第一张图每格的双脚位置：第 2 帧和第 5 帧为双脚并拢靠近中线平稳落地的窄站距过渡帧，"
                "第 1/4 帧与第 3/6 帧双腿只沿前后方向交替迈出，严禁横向外张成八字或开合腿。"
            )
        if direction == "s":
            action += (
                "所有 6 帧的头部、刘海、五官与双眼大小位置必须与第二张参考图完全一致，"
                "保持对称清晰、不歪斜不扭曲，仅随步态做 0–1 像素整体上下起伏。"
            )
        size = "全程保持同一角色的体型、头身比和像素块大小，与第二张参考图完全一致，轮廓可随动作变化。"
    return (_ASSETS / "motion.md").read_text(encoding="utf-8").strip().format(
        motion=_MOTIONS[clip], direction=DIRECTIONS_ZH[direction], cols=cols, rows=rows, frames=cols * rows,
        background=BACKGROUND, placement=placement, action=action, size=size,
    )


class FlowImageMixin:
    def draw_flow_image(self, spec: dict, n: int, options: FlowImageOptions | None = None,
                        confirmed_cooldown_until: float | None = None) -> list[int]:
        if not 1 <= n <= 4:
            raise ValueError("Flow 生图一次可抽 1–4 张")
        clip, direction = spec["clip"], spec["direction"]
        preset = flow_image_guide_info(clip, direction)
        if not preset:
            raise ValueError("这个动作和朝向还没有 Flow 生图参考")
        project = self.p.with_chroma(BACKGROUND)
        ref = self._view_ref(spec["character_id"], spec["direction"], spec["clip_def"].get("start", "view"), project)
        if not ref:
            raise ValueError("先采用该朝向的角色视图，再生成动作帧")
        guide = _ASSETS / f"{clip}_{direction}.png"
        cols, rows = preset["layout"]
        prompt = _build_flow_prompt(clip, direction, cols, rows)
        gid = self.db.insert("generations", spec_id=spec["id"], status="queued", engine=ENGINE,
                             meta={"chroma_key": BACKGROUND, "sheet_layout": preset["layout"], "image_count": n,
                                   "flow_image_options": (options or FlowImageOptions()).model_dump(),
                                   "confirmed_cooldown_until": confirmed_cooldown_until,
                                   "stage": "queue", "stage_log": [["queue", time.time()]]})
        folder = self.p.runs_dir / f"gen_{gid:05d}"
        try:
            generation.record_inputs([guide, ref], folder)
            (folder / "prompt.md").write_text(prompt, encoding="utf-8")
            self.db.update("generations", gid, run_dir=str(folder))
        except Exception as e:
            self.db.update("generations", gid, status="failed", error=str(e), run_dir=str(folder))
            raise
        self._enqueue_jobs("gen", [gid], video=True)
        return [gid]

    def flow_image_guide(self, spec_id: int) -> Path | None:
        spec = self.spec(spec_id)
        clip, direction = spec["clip"], spec["direction"]
        return _ASSETS / f"{clip}_{direction}.png" if flow_image_guide_info(clip, direction) else None

    def recover_flow_image(self, gid: int) -> dict:
        job = self.db.one("SELECT status, engine, run_dir, meta, error FROM generations WHERE id = ?", gid)
        if not job:
            raise KeyError(f"generation {gid} not found")
        if job["engine"] != ENGINE:
            raise ValueError("only Flow image jobs can recover Flow results")
        if job["status"] in ("queued", "running"):
            raise ValueError("this generation is already processing")
        if job["status"] != "failed":
            raise ValueError("only failed Flow image jobs can recover results")
        if not job["run_dir"]:
            raise ValueError("this generation has no local run folder")

        folder = Path(job["run_dir"])
        checkpoint = folder / "raw_1.flow-state.json"
        if checkpoint.is_file() or run_images(folder):
            mode = "checkpoint"
        elif ((job["meta"] or {}).get("resume_mode") == "latest" or "no verdict" in str(job["error"] or "").lower()
              or str(job["error"] or "").upper().startswith("TIMEOUT:")):
            mode = "latest"
        else:
            raise ValueError("this failure has no saved Flow result to recover")

        meta = dict(job["meta"] or {})
        meta.pop("resume", None)
        meta["resume_mode"] = mode
        meta["stage"] = "queue"
        meta["stage_pct"] = None
        meta["stage_log"] = [*(meta.get("stage_log") or []), ["queue", time.time()]]
        self.db.update("generations", gid, status="queued", error=None, meta=meta)
        self._enqueue_jobs("gen", (gid,), video=True)
        return {"generation": gid, "recovery": mode}

    def run_flow_image(self, gid: int, job: dict) -> None:
        if job["status"] not in ("queued", "running"):
            return
        folder = Path(job["run_dir"])
        prompt = folder / "prompt.md"
        refs = sorted((folder / "inputs").glob("*.png"))
        meta = dict(job["meta"])
        recovery = meta.get("resume_mode") or ("checkpoint" if meta.pop("resume", False) else None)
        self.db.update("generations", gid, status="running", meta={**meta, "started_at": time.time()})
        result = {}
        images = run_images(folder)
        checkpoint = folder / "raw_1.flow-state.json"
        if not images or (recovery == "checkpoint" and checkpoint.is_file()):
            try:
                result = videojob.run_flow_images(refs, prompt, folder / "raw_1.png", lambda k, pct: self._vstage(gid, k, pct),
                                                  count=job["meta"].get("image_count"), recover=recovery,
                                                  options=FlowImageOptions.model_validate(meta.get("flow_image_options") or {}),
                                                  confirmed_cooldown_until=meta.get("confirmed_cooldown_until"))
            except videojob.FlowFailed as e:
                self.db.update("generations", gid, error=str(e))
            images = run_images(folder)
        if not images:
            error = self.db.one("SELECT error FROM generations WHERE id = ?", gid)["error"]
            self.db.update("generations", gid, status="failed", error=error or "DOWNLOAD: Flow 没有保存任何图片")
            return
        self._vstage(gid, "gates")
        existing = {row["raw_path"]: row for row in self.db.all("SELECT id, raw_path, report FROM candidates WHERE generation_id = ?", gid)}
        for image in images:
            candidate = existing.get(str(image))
            if candidate is None:
                self._add_candidate(gid, job["spec_id"], image)
            elif candidate["report"] is None:
                try:
                    self.process_candidate(candidate["id"])
                except Exception as e:
                    self.db.update("candidates", candidate["id"], status="error", report={"error": str(e)})
        meta = self.db.one("SELECT meta FROM generations WHERE id = ?", gid)["meta"]
        self.db.update("generations", gid, status="done", meta={**meta, "images": [str(image) for image in images],
                                                                "sent_prompts": [result.get("sent_prompt") or prompt.read_text(encoding="utf-8")], "prompt_verbatim": True,
                                                                "settings": result.get("settings"), "flow_points": {"cost": result.get("cost")},
                                                                "missing_images": result.get("failed"),
                                                                "elapsed_s": round(time.time() - meta["started_at"], 1)})
