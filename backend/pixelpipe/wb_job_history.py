"""Generation history, inputs, restart and progress for a project."""
from __future__ import annotations

import time
from pathlib import Path

from . import videojob
from .wb_flow_image import ENGINE as FLOW_IMAGE_ENGINE
from .wb_flow_image import STAGES as FLOW_IMAGE_STAGES
from .wb_flow_image import run_images


class JobHistoryMixin:
    def _recover_jobs(self) -> None:
        """Resume interrupted draws; Flow image jobs use their saved result checkpoint without submitting twice."""
        for table, kind in (("generations", "gen"), ("sheets", "sheet")):
            engine = "engine" if kind == "gen" else "NULL AS engine"
            for r in self.db.all(f"SELECT id, status, meta, {engine}, run_dir FROM {table} WHERE status IN ('queued','running') ORDER BY id"):
                image_job = r["engine"] == FLOW_IMAGE_ENGINE
                run_dir = Path(r["run_dir"]) if r["run_dir"] else None
                checkpoint = run_dir / "raw_1.flow-state.json" if run_dir else None
                recovery_mode = (r["meta"] or {}).get("resume_mode")
                if image_job and (not run_dir or (r["status"] == "running" and not run_images(run_dir)
                                                   and not checkpoint.is_file() and recovery_mode != "latest")):
                    self.db.update(table, r["id"], status="failed", error="INTERRUPTED: 后端重启时 Flow 生图还没有取回结果")
                    continue
                if r["status"] == "running" and (r["meta"] or {}).get("kind") == "video":   # the video is made by Flow and paid for: keep it if it came in, else do not buy it twice
                    if not Path(self.p.runs_dir / f"gen_{r['id']:05d}" / "video.mp4").is_file():
                        self.db.update(table, r["id"], status="failed", error="INTERRUPTED: the backend restarted while the video was being made")
                        continue
                if r["status"] == "running":
                    self.db.update(table, r["id"], status="queued", meta={**(r["meta"] or {}), "resume": True})
                self._enqueue_jobs(kind, (r["id"],), video=image_job or (r["meta"] or {}).get("kind") == "video")

    def _origin(self, run_dir: str | None, meta: dict | None, engine: str | None = None, gen_id: int | None = None, inputs_of: str = "generations") -> dict:
        """Where a picture came from: the prompt we compiled, what the image tool really received, how long it took."""
        meta = meta or {}
        f = Path(run_dir) / "prompt.md" if run_dir else None
        sent = meta.get("sent_prompts") or []
        inputs = sorted(p.name for p in (Path(run_dir) / "inputs").glob("*")) if run_dir else []   # the pictures the model was given (§344)
        zh = Path(run_dir) / "prompt_zh.md" if run_dir else None
        return {"generation_id": gen_id, "inputs": inputs, "inputs_of": inputs_of, "prompt": f.read_text(encoding="utf-8") if f and f.is_file() else None,
                "prompt_zh": zh.read_text(encoding="utf-8") if zh and zh.is_file() else None, "sent_prompt": sent[-1] if sent else None,
                "verbatim": meta.get("prompt_verbatim"), "elapsed_s": meta.get("elapsed_s"), "engine": engine or meta.get("engine"),
                "images": len(meta.get("images") or []), "variation": meta.get("variation") or None,
                "look": meta.get("variation_parts") or None, "look_locked": meta.get("variation_locked") or [],
                "edit_of": meta.get("edit_of"), "edit_change": meta.get("edit_change"), "variant_of": meta.get("variant_of"),
                "rows_total": meta.get("rows_total"), "missing_rows": meta.get("missing_rows") or []}

    def _typical_s(self, table: str) -> float:
        """How long a draw usually takes here: the median of the last finished ones (90 s until there are enough to say)."""
        ts = sorted(t for r in self.db.all(f"SELECT meta FROM {table} WHERE status = 'done' AND {'engine != ' + repr('video') if table == 'generations' else '1'} ORDER BY id DESC LIMIT 20")
                    if isinstance(t := (r["meta"] or {}).get("elapsed_s"), (int, float)) and t > 5)
        return round(ts[len(ts) // 2], 1) if len(ts) >= 3 else 90.0

    def _progress(self, row: dict, typical: float) -> dict:
        """What the UI needs for an estimated progress bar: Codex reports no real percentage, only when the draw started."""
        m = row.get("meta") or {}
        out = {"started_at": m.get("started_at"), "typical_s": typical}
        if m.get("kind") == "video" or row.get("engine") == FLOW_IMAGE_ENGINE:
            stages = FLOW_IMAGE_STAGES if row.get("engine") == FLOW_IMAGE_ENGINE else videojob.STAGES
            out["stages"] = [{"key": k, "label": lb} for k, lb in stages]
            if row.get("engine") == FLOW_IMAGE_ENGINE and (m.get("flow_image_options") or {}).get("agent"):
                next(stage for stage in out["stages"] if stage["key"] == "image")["label"] = "Agent 生图 · 若提示确认，请在 Flow 窗口确认"
            out["stage"], out["stage_pct"], out["stage_log"] = m.get("stage"), m.get("stage_pct"), m.get("stage_log") or []
        return out

    def generations_list(self, gid: int | None = None) -> list[dict]:
        typical = self._typical_s("generations")
        sql = "SELECT id, spec_id, status, error, created_at, engine, run_dir, meta FROM generations"
        rows = self.db.all(sql + " ORDER BY id DESC LIMIT 100") if gid is None else self.db.all(sql + " WHERE id = ?", gid)
        out = []
        for r in rows:
            run_dir = Path(r["run_dir"]) if r.get("run_dir") else None
            error = str(r.get("error") or "")
            meta = r["meta"] or {}
            recovery_mode = None
            if r["engine"] == FLOW_IMAGE_ENGINE and r["status"] == "failed":
                has_checkpoint = bool(run_dir and (run_dir / "raw_1.flow-state.json").is_file())
                has_raw_images = bool(run_dir and run_images(run_dir))
                if has_checkpoint or has_raw_images:
                    recovery_mode = "checkpoint"
                elif (meta.get("resume_mode") == "latest" or "no verdict" in error.lower()
                      or error.upper().startswith("TIMEOUT:")):
                    recovery_mode = "latest"
            recoverable = recovery_mode is not None
            out.append({**{k: r[k] for k in ("id", "spec_id", "status", "error", "created_at", "engine")}, "progress": self._progress(r, typical),
                        "spec_ids": list((meta.get("video_specs") or meta.get("pose_specs") or {}).values()) or None,
                        "has_video": bool(meta.get("video") or (run_dir and (run_dir / "video.mp4").is_file())),
                        "recoverable": recoverable, "recovery_mode": recovery_mode,
                        "edit_of": meta.get("edit_of"), "row": meta.get("row"), "group": meta.get("group")})
        return out

    def generation_input(self, gen_id: int, name: str) -> Path:
        """One picture a draw was given (§344)."""
        g = self.db.one("SELECT run_dir FROM generations WHERE id = ?", gen_id) or {}
        f = Path(g.get("run_dir") or "") / "inputs" / Path(name).name
        if not g.get("run_dir") or not f.is_file():
            raise KeyError("unknown input picture")
        return f

    def sheet_input(self, sid: int, name: str) -> Path:
        """One picture a design-sheet draw was given."""
        s = self.db.one("SELECT run_dir FROM sheets WHERE id = ?", sid) or {}
        f = Path(s.get("run_dir") or "") / "inputs" / Path(name).name
        if not s.get("run_dir") or not f.is_file():
            raise KeyError("unknown input picture")
        return f

    def generation_video(self, gen_id: int) -> Path:
        """The video a video job downloaded from Flow (kept next to the frames made from it)."""
        g = self.db.one("SELECT run_dir, meta FROM generations WHERE id = ?", gen_id)
        f = Path((g or {}).get("run_dir") or "", "video.mp4")
        if not g or not f.is_file() or self._inside(f) is None:
            raise KeyError(f"generation {gen_id} has no video")
        return f

    def retry_video_processing(self, gen_id: int, *, only_specs: set[int] | None = None) -> dict:
        """Retry a failed video's local conversion without asking Flow to generate it again."""
        g = self.db.one("SELECT status, meta, spec_id FROM generations WHERE id = ?", gen_id)
        if not g:
            raise KeyError(f"generation {gen_id} not found")
        meta = g["meta"] or {}
        if meta.get("kind") != "video":
            raise ValueError("this generation is not a video")
        if g["status"] in ("queued", "running"):
            raise ValueError("this video is already processing")
        if g["status"] != "failed" and not (only_specs is not None and g["status"] == "done"):
            raise ValueError("only failed video generations can be retried")
        if only_specs is not None:
            ids = set((meta.get("video_specs") or {}).values()) or {g["spec_id"]}
            if not only_specs & ids:
                raise ValueError("这段视频没有需要补全的方向")
            meta = {**meta, "retry_specs": sorted(only_specs & ids), "retry_cut": f"batch_cut_{time.time_ns()}"}
        else:
            meta = {k: v for k, v in meta.items() if k not in ("retry_specs", "retry_cut")}
        self.generation_video(gen_id)  # verifies the downloaded file still exists inside this project
        queued_at = time.time()
        self.db.update("generations", gen_id, status="queued", error=None,
                       meta={**meta, "stage": "queue", "stage_pct": None,
                             "stage_log": [*(meta.get("stage_log") or []), ["queue", queued_at]]})
        self._enqueue_jobs("gen", (gen_id,), video=True)
        return {"generation": gen_id, "video_reused": True}

    def dismiss_generation(self, gen_id: int) -> dict:
        """Give up on a failed generation: it leaves the wall (its files stay on disk)."""
        g = self.db.one("SELECT status FROM generations WHERE id = ?", gen_id)
        if not g:
            raise KeyError(f"generation {gen_id} not found")
        if g["status"] != "failed":
            raise ValueError("only failed generations can be given up")
        self.db.update("generations", gen_id, status="dismissed")
        return {"generation": gen_id}

    def _gen_origin(self, gen_id: int, cache: dict | None = None) -> dict:
        if cache is not None and gen_id in cache:
            return cache[gen_id]
        g = self.db.one("SELECT run_dir, meta, engine FROM generations WHERE id = ?", gen_id) or {}
        out = self._origin(g.get("run_dir"), g.get("meta"), g.get("engine"), gen_id)
        if cache is not None:
            cache[gen_id] = out
        return out
