"""Video job execution, loop selection and candidate rebuild."""
from __future__ import annotations

import json
import time
from collections.abc import Callable
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

from . import flow_video_account, flowpoints, generation, videojob
from .config import motion_directions
from .imaging import pixel_pusher
from .imaging.convert import chroma_mask
from .imaging.gates import LOCOMOTION, gate_profile
from .imaging.sheetcheck import normalise, view_boxes
from .imaging.video_views import split_video_views
from .imaging.videoframes import VideoError, video_to_frames
from .prompts import DRAWN_VIEW_ORDER, VIEW_ORDER, compile_video_prompt

VIDEO_CHROMA = "#FF00FF"


def video_cut_path(raw: str | Path) -> Path:
    return Path(raw).with_suffix(".video.json")


def video_cut_data(cand: dict, meta: dict) -> dict:
    path = video_cut_path(cand["raw_path"])
    if path.is_file():
        return json.loads(path.read_text(encoding="utf-8"))
    return {"info": meta.get("video_info") or {}, "loop_manual": meta.get("loop_manual")}


class VideoMixin:
    def video_reference(self, spec_id: int) -> Path:
        """The same three-view input used by the preview and the grouped video job."""
        spec = self.spec(spec_id)
        start = spec["clip_def"].get("start", "view")
        folder = self.p.runs_dir / "video_references" / spec["character_id"]
        folder.mkdir(parents=True, exist_ok=True)
        if start == "view":
            sheet_id = self.character(spec["character_id"])["sheet_id"]
            if not sheet_id:
                raise ValueError("请先采用设计稿")
            return self._flow_sheet(sheet_id, folder)
        rows = self.db.all(
            "SELECT c.*, s.direction FROM candidates c JOIN specs s ON s.id=c.spec_id "
            "WHERE s.character_id=? AND s.clip=? AND c.status='approved'", spec["character_id"], start)
        views = {r["direction"]: r for r in rows}
        if any(d not in views for d in DRAWN_VIEW_ORDER):
            raise ValueError("请先采用同一握法的正面、左侧和背面战斗姿势")
        revision = "_".join(f"{views[d]['id']}-{self._rev(views[d])}" for d in DRAWN_VIEW_ORDER)
        target = folder / f"{start}_{revision}.png"
        if target.is_file():
            return target
        figures = []
        for d in DRAWN_VIEW_ORDER:
            with Image.open(Path(views[d]["conv_dir"]) / "frames" / "01.png") as image:
                figure = image.convert("RGBA")
            box = figure.getchannel("A").getbbox()
            if not box:
                raise ValueError("采用的战斗姿势为空，请重新选择")
            figures.append(figure.crop(box))
        # One integer zoom preserves the pixel density and proportions across all views.
        zoom = max(1, min(716 // max(f.height for f in figures), 410 // max(f.width for f in figures)))
        sheet = Image.new("RGBA", (1536, 1024), (*self.p.with_chroma(VIDEO_CHROMA).chroma_rgb(), 255))
        baseline = (1024 + max(f.height for f in figures) * zoom) // 2
        for i, figure in enumerate(figures):
            figure = figure.resize((figure.width * zoom, figure.height * zoom), Image.Resampling.NEAREST)
            sheet.alpha_composite(figure, (i * 512 + (512 - figure.width) // 2, baseline - figure.height))
        sheet.convert("RGB").save(target)
        return target

    # --- the video route (§116) ---------------------------------------------------------------------------------------
    def draw_video(self, spec_id: int, n: int = 1, ref_video: str | None = None,
                   resolution: videojob.VideoResolution = videojob.DEFAULT_RESOLUTION, confirmed_cooldown_until: float | None = None, *,
                   only_specs: set[int] | None = None) -> list[int]:
        """Queue n Flow videos, each supplying the editable directions of one clip."""
        s = self.spec(spec_id)
        self._assert_source_direction(s)
        if s["clip_def"].get("view") or s["clip_def"].get("pose_still"):
            raise ValueError("single stills are drawn, not made from a video")
        sheet_id = self.character(s["character_id"])["sheet_id"]
        if not sheet_id or not self._sheet_ref(s["character_id"]):
            raise ValueError("先采用一张设计稿，Flow 将用它同时生成三个方向")
        combat_ref = self.video_reference(spec_id) if s["clip_def"].get("start", "view") != "view" else None
        allowed = motion_directions(s["clip_def"])
        slots = {r["direction"]: r["id"] for r in self.db.all(
            "SELECT id, direction FROM specs WHERE character_id = ? AND clip = ?", s["character_id"], s["clip"])}
        specs = {direction: slots[direction] for direction in DRAWN_VIEW_ORDER if direction in slots and direction in allowed}
        if not specs or spec_id not in specs.values():
            raise ValueError("这个动作方向未配置视频生成")
        spec_id = next(iter(specs.values()))
        if only_specs is not None:
            specs = {direction: sid for direction, sid in specs.items() if sid in only_specs}
            if not specs:
                raise ValueError("这个动作没有需要补全的方向")
        if self.db.one("SELECT id FROM generations WHERE spec_id = ? AND engine = 'video' "
                       "AND status IN ('queued','running') AND json_type(meta, '$.video_specs') IS NOT NULL", spec_id):
            raise ValueError("这个动作已有视频正在生成")
        pixel_pusher.executable()
        video_account = flow_video_account.get() if videojob.REAL else None
        ids = [self.db.insert("generations", spec_id=spec_id, status="queued", engine="video",
                              meta={"kind": "video", "stage": "queue", "stage_log": [["queue", time.time()]],
                                    "ref_video": ref_video or videojob.DEFAULT_REF, "chroma_key": VIDEO_CHROMA,
                                    "sheet_id": sheet_id, "video_specs": specs, "view_order": DRAWN_VIEW_ORDER,
                                    "video_account": video_account, "resolution": resolution,
                                    "confirmed_cooldown_until": confirmed_cooldown_until})
               for _ in range(n)]
        if combat_ref:
            for gid in ids:
                folder = self.p.runs_dir / f"gen_{gid:05d}"
                generation.record_inputs([combat_ref], folder)
                snapshot = next((folder / "inputs").glob("*.png"))
                meta = self.db.one("SELECT meta FROM generations WHERE id=?", gid)["meta"]
                self.db.update("generations", gid, meta={**meta, "reference_image": str(snapshot)})
        self._enqueue_jobs("gen", ids, video=True)
        return ids

    def _flow_sheet(self, sheet_id: int, run_dir: Path) -> Path:
        sheet = self.sheet(sheet_id)
        meta = sheet["meta"] or {}
        raw = Path(sheet["raw_path"])
        key = self.p.with_chroma(meta.get("chroma_key")).chroma_rgb()
        magenta = self.p.with_chroma(VIDEO_CHROMA).chroma_rgb()
        if meta.get("view_order") == DRAWN_VIEW_ORDER and key == magenta:
            return raw
        with Image.open(raw) as im:
            boxes = view_boxes(im, key)
            if len(boxes) == len(VIEW_ORDER):
                boxes = [box for direction, box in zip(VIEW_ORDER, boxes) if direction in DRAWN_VIEW_ORDER]
            if len(boxes) != len(DRAWN_VIEW_ORDER):
                raise VideoError("VIEWS", "设计稿需要有三个分开的朝向，顺序为正面、左侧、背面")
            ref = normalise(im, boxes, key, float(np.median([y1 - y0 for _, y0, _, y1 in boxes])))
        if key != magenta:
            rgb = np.asarray(ref).copy()
            rgb[chroma_mask(rgb.astype(int), key)] = magenta
            ref = Image.fromarray(rgb)
        target = run_dir / "design_s_w_n.png"
        ref.save(target)
        return target

    def _vstage(self, gen_id: int, key: str, pct: int | None = None) -> None:
        g = self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)
        m = g["meta"] or {}
        log = m.get("stage_log") or []
        if m.get("stage") != key or not log:
            log = [*log, [key, time.time()]]
        self.db.update("generations", gen_id, meta={**m, "stage": key, "stage_pct": pct, "stage_log": log})

    def _video_cut(self, spec: dict) -> dict:
        """How a motion video is cut into frames (§139): a loop clip by its cycle, a gait (walk, run) from a contact pose; read at
        the size of the adopted view of the same direction (§148)."""
        cd = spec["clip_def"]
        ref = None
        if spec["clip"] != "view":
            row = self.db.one("SELECT c.conv_dir FROM candidates c JOIN specs s ON s.id = c.spec_id WHERE s.character_id = ? "
                              "AND s.clip = ? AND s.direction = ? AND c.status = 'approved'", spec["character_id"], cd.get("start", "view"), spec["direction"])
            src = row and Path(row["conv_dir"], "frames", "01.png")
            if src and src.is_file():
                with Image.open(src) as image:
                    ref = np.asarray(image.convert("RGBA"))[..., 3] > 0
        return {"frames": cd["frames"], "loop": bool(cd.get("loop")), "gait": gate_profile(cd) == LOCOMOTION,
                "side": spec["direction"] in ("e", "w"), "ref": ref}

    def _write_video_cut(self, source: str | list[np.ndarray], spec: dict, raw: Path, chroma: tuple[int, int, int],
                         loop_at: tuple[float, float] | None = None,
                         on_stage: Callable[[str], None] = lambda stage: None) -> None:
        frames, info = video_to_frames(source, **self._video_cut(spec), loop_at=loop_at, on_stage=on_stage, use_pixel_pusher=True)
        videojob.frames_to_sheet(frames, self.p.sheet_layout(spec["clip_def"]["frames"]), chroma).save(raw)
        data = video_cut_path(raw)
        tmp = data.with_suffix(".tmp")
        tmp.write_text(json.dumps({"info": info, "loop_manual": loop_at}), encoding="utf-8")
        tmp.replace(data)

    def run_video(self, gen_id: int) -> None:
        g = self.db.one("SELECT * FROM generations WHERE id = ?", gen_id)
        if g["status"] not in ("queued", "running"):   # cancelled while it waited in the queue: never buy it
            return
        meta = g["meta"] or {}
        project = self.p.with_chroma(meta.get("chroma_key"))
        spec = self.spec(g["spec_id"])
        targets = meta.get("video_specs")
        order = meta.get("view_order")
        run_dir = self.p.runs_dir / f"gen_{gen_id:05d}"
        run_dir.mkdir(parents=True, exist_ok=True)
        video = run_dir / "video.mp4"
        prompt = compile_video_prompt(project, order if targets else spec["direction"], spec["clip"], meta.get("ref_video"), spec["clip_def"])
        prompt_file = run_dir / "prompt.md"
        if not video.is_file() or not prompt_file.is_file():
            prompt_file.write_text(prompt, encoding="utf-8")
        self.db.update("generations", gen_id, status="running", run_dir=str(run_dir), meta={**meta, "started_at": time.time()})
        try:
            pixel_pusher.executable()
            if not video.is_file():   # a restart after the video came in does not buy it again
                if targets:
                    image = (Path(meta["reference_image"]) if meta.get("reference_image") else
                             self.video_reference(spec["id"]) if spec["clip_def"].get("start", "view") != "view" else
                             self._flow_sheet(meta["sheet_id"], run_dir))
                else:
                    image = self._view_ref(spec["character_id"], spec["direction"], spec["clip_def"].get("start", "view"), project)
                if not image:
                    raise VideoError("VIEWS", "找不到这段视频的参考图")
                if not meta.get("reference_image"):
                    generation.record_inputs([image], run_dir)
                self._vstage(gen_id, "queue")
                with videojob.flow_slot() as slot:   # one Flow project per slot (§169); the others wait here as "queue"
                    settings = {"aspect": "16:9", "seconds": 3,
                                "resolution": meta.get("resolution", videojob.DEFAULT_RESOLUTION)} if targets else {}
                    account = meta.get("video_account")
                    if account and account["active"] != "primary":
                        settings["video_account"] = account
                    if videojob.REAL and meta.get("confirmed_cooldown_until") is not None:
                        settings["confirmed_cooldown_until"] = meta["confirmed_cooldown_until"]
                    res = videojob.run_flow(image, prompt, video, meta.get("ref_video"),
                                            on_stage=lambda k, pct: self._vstage(gen_id, k, pct), slot=slot, **settings)
                flowpoints.record_job(gen_id, res.get("cost"), res.get("balance"), flow_video_account.balance_key(meta.get("video_account")))
                self.db.update("generations", gen_id, meta={**self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"],
                                                           "flow_points": {"cost": res.get("cost"), "balance": res.get("balance")}})
            if video.is_file():
                current_meta = self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"] or {}
                self.db.update("generations", gen_id, meta={**current_meta, "video": str(video)})
            cuts: list[tuple[int, Path]] = []
            cut_dir = run_dir / meta["retry_cut"] if meta.get("retry_cut") else run_dir
            cut_dir.mkdir(exist_ok=True)
            if targets:
                self._vstage(gen_id, "extract")
                sources = split_video_views(str(video), len(order))
                for direction, source in zip(order, sources):
                    if direction not in targets:
                        continue
                    sid = targets[direction]
                    if meta.get("retry_specs") and sid not in meta["retry_specs"]:
                        continue
                    raw = cut_dir / f"raw_{direction}.png"
                    try:
                        self._write_video_cut(source, self.spec(sid), raw, project.chroma_rgb(),
                                              on_stage=lambda k: self._vstage(gen_id, k) if k != "extract" else None)
                    except VideoError as e:
                        raise VideoError(e.code, f"{direction.upper()}：{e}") from e
                    cuts.append((sid, raw))
            else:
                raw = cut_dir / "raw_1.png"
                self._write_video_cut(str(video), spec, raw, project.chroma_rgb(), on_stage=lambda k: self._vstage(gen_id, k))
                cuts.append((spec["id"], raw))
            self._vstage(gen_id, "gates")
        except pixel_pusher.PixelPusherError as e:
            self.db.update("generations", gen_id, status="failed", error=f"PIXEL_PUSHER: {e}")
            return
        except (videojob.FlowFailed, VideoError) as e:
            self.db.update("generations", gen_id, status="failed", error=f"{e.code}: {e}" if isinstance(e, VideoError) else str(e))
            return
        except Exception as e:
            self.db.update("generations", gen_id, status="failed", error=f"ERROR: {e}")
            raise
        m = self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"] or {}
        new_images = [str(raw) for _, raw in cuts]
        images = list(dict.fromkeys([*(m.get("images") or []), *new_images])) if meta.get("retry_cut") else new_images
        self.db.update("generations", gen_id, meta={**m, "images": images, "video": str(video), "engine": "video"})
        existing = {c["spec_id"]: c for c in self.db.all("SELECT id, spec_id, report FROM candidates WHERE generation_id = ?", gen_id)}
        for sid, raw in cuts:
            if meta.get("retry_cut"):
                retry = self.db.one("SELECT id, report FROM candidates WHERE generation_id = ? AND spec_id = ? AND raw_path = ?",
                                    gen_id, sid, str(raw))
                if not retry:
                    self._add_candidate(gen_id, sid, raw)
                elif retry["report"] is None:
                    self.process_candidate(retry["id"])
            elif sid not in existing:
                self._add_candidate(gen_id, sid, raw)
            elif existing[sid]["report"] is None:
                self.process_candidate(existing[sid]["id"])
        self.db.update("generations", gen_id, status="done", meta={**self.db.one("SELECT meta FROM generations WHERE id = ?", gen_id)["meta"],
                                                                  "elapsed_s": round(time.time() - m["started_at"], 1)})

    def rebuild_video_candidate(self, cand_id: int, *, loop_at=...) -> None:
        """A candidate that came from a Flow video is cut from that video again (after the frame-cutting algorithm changed); the
        video is kept, so it costs no Flow points. Other candidates are left alone."""
        cand = self.candidate(cand_id)
        g = self.db.one("SELECT run_dir, meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
        if (g.get("meta") or {}).get("kind") != "video":
            return
        video = Path(g["run_dir"] or "", "video.mp4")
        if not video.is_file():
            return
        spec = self.spec(cand["spec_id"])
        meta = g["meta"]
        if loop_at is ...:
            saved_loop = video_cut_data(cand, meta).get("loop_manual")
            loop_at = (saved_loop[0], saved_loop[1]) if saved_loop else None
        source: str | list[np.ndarray] = str(video)
        if meta.get("video_specs"):
            order = meta["view_order"]
            source = split_video_views(str(video), len(order))[order.index(spec["direction"])]
        project = self.p.with_chroma(meta.get("chroma_key"))
        self._write_video_cut(source, spec, Path(cand["raw_path"]), project.chroma_rgb(), loop_at=loop_at)

    def loop_info(self, cand_id: int) -> dict:
        """What the hand loop picker needs: the clip's frame count and rate, and the cycle now in use."""
        cand = self.candidate(cand_id)
        g = self.db.one("SELECT run_dir, meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
        meta = g.get("meta") or {}
        video = Path(g.get("run_dir") or "", "video.mp4")
        if meta.get("kind") != "video" or not video.is_file():
            raise ValueError("this candidate was not cut from a video")
        cap = cv2.VideoCapture(str(video))
        n, fps = int(cap.get(cv2.CAP_PROP_FRAME_COUNT)), float(cap.get(cv2.CAP_PROP_FPS)) or 24.0
        cap.release()
        data = video_cut_data(cand, meta)
        vi = data["info"]
        clip = self.spec(cand["spec_id"])["clip_def"]
        return {"generation_id": cand["generation_id"], "frames": n, "fps": fps, "output_frames": clip["frames"], "frame_ms": clip["ms"],
                "start": vi.get("start", 0), "period": vi.get("period", 0),
                "manual": bool(data.get("loop_manual"))}

    def set_loop(self, cand_id: int, start: float | None, period: float | None) -> None:
        """Cut the candidate's video again on a cycle chosen by hand (start frame, length in frames); None clears it back to the automatic pick."""
        self.rebuild_video_candidate(cand_id, loop_at=(start, period) if start is not None and period is not None else None)
