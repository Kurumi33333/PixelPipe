"""Candidate conversion, review and four-view adoption."""
from __future__ import annotations

import io
from pathlib import Path

import cv2
from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse, Response
from PIL import Image
from pydantic import BaseModel

from .api_support import _call, _job_call, wb
from .imaging.video_views import split_video_views

router = APIRouter()


# --- review --------------------------------------------------------------------------------
class Order(BaseModel):
    order: list[int]
    durations: list[int] | None = None
    edits: dict[str, dict] | None = None


class Reject(BaseModel):
    reasons: list[str] = []


@router.put("/api/projects/{pid}/candidates/{cid}/order")
def set_order(pid: str, cid: int, body: Order):
    return _call(wb(pid).set_animation, cid, body.order, body.durations, body.edits)


@router.get("/api/projects/{pid}/candidates/{cid}")
def get_candidate(pid: str, cid: int):
    """One candidate (the pixel-retouch page opens it by id)."""
    return _call(wb(pid).candidate, cid)


@router.get("/api/projects/{pid}/candidates/{cid}/palette")
def edit_palette(pid: str, cid: int):
    """Suggested main colours for manual pixel editing."""
    return _call(wb(pid).edit_palette, cid)


@router.post("/api/projects/{pid}/candidates/{cid}/reject")
def reject(pid: str, cid: int, body: Reject):
    return _job_call(wb(pid).reject, cid, body.reasons)


@router.post("/api/projects/{pid}/candidates/{cid}/reprocess")
def reprocess(pid: str, cid: int):
    """Re-run conversion + gates from the untouched raw image (after algorithm changes)."""
    return _call(wb(pid).start_conversion, cid, "reprocess")


@router.get("/api/projects/{pid}/candidates/{cid}/loop")
def loop_info(pid: str, cid: int):
    return _call(wb(pid).loop_info, cid)


@router.get("/api/projects/{pid}/candidates/{cid}/loop/frames", include_in_schema=False)
def loop_frames(pid: str, cid: int):
    workbench = wb(pid)
    info = _call(workbench.loop_info, cid)
    candidate = _call(workbench.candidate, cid)
    spec = _call(workbench.spec, candidate["spec_id"])
    generation = workbench.db.one("SELECT run_dir, meta FROM generations WHERE id = ?", info["generation_id"])
    video = str(Path(generation["run_dir"]) / "video.mp4")
    meta = generation["meta"] or {}
    if meta.get("video_specs"):
        order = meta["view_order"]
        try:
            frames = split_video_views(video, len(order))[order.index(spec["direction"])]
        except (ValueError, KeyError) as error:
            raise HTTPException(422, str(error)) from error
    else:
        cap = cv2.VideoCapture(video)
        frames = []
        try:
            while True:
                ok, frame = cap.read()
                if not ok:
                    break
                frames.append(frame)
        finally:
            cap.release()
    thumbs = []
    for frame in frames:
        h, w = frame.shape[:2]
        scale = min(96 / w, 128 / h)
        image = Image.fromarray(cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)).resize((max(1, round(w * scale)), max(1, round(h * scale))), Image.Resampling.NEAREST)
        thumb = Image.new("RGB", (96, 128), (58, 64, 72))
        thumb.paste(image, ((96 - image.width) // 2, (128 - image.height) // 2))
        thumbs.append(thumb)
    if len(thumbs) != info["frames"]:
        raise HTTPException(422, "视频帧读取不完整，请重试")
    atlas = Image.new("RGB", (96 * 8, 128 * ((len(thumbs) + 7) // 8)))
    for i, thumb in enumerate(thumbs):
        atlas.paste(thumb, ((i % 8) * 96, (i // 8) * 128))
    output = io.BytesIO()
    atlas.save(output, format="PNG")
    return Response(output.getvalue(), media_type="image/png", headers={"Cache-Control": "no-store"})


class LoopPick(BaseModel):
    start: float | None = None   # None for both: back to the automatic pick
    period: float | None = None


@router.post("/api/projects/{pid}/candidates/{cid}/loop")
def set_loop(pid: str, cid: int, body: LoopPick):
    """Cut the candidate's video again on a cycle picked by hand (no Flow points)."""
    workbench = wb(pid)
    if body.start is not None or body.period is not None:
        info = _call(workbench.loop_info, cid)
        if body.start is None or body.period is None or body.start < 0 or body.period < 8 or body.start + body.period > info["frames"] - 2:
            raise HTTPException(400, "循环段至少需要 8 帧，请选择更长的循环段")
    return _call(workbench.start_conversion, cid, "loop", (body.start, body.period))


@router.post("/api/projects/{pid}/candidates/{cid}/approve")
def approve(pid: str, cid: int, force: bool = False):
    return _job_call(wb(pid).approve, cid, "user", force)


class Unapprove(BaseModel):
    restore: int | None = None


@router.post("/api/projects/{pid}/candidates/{cid}/approve-set")
def approve_view_set(pid: str, cid: int):
    """Adopt the whole four-view row this cut belongs to."""
    return _job_call(wb(pid).approve_view_set, cid)


@router.get("/api/projects/{pid}/characters/{cid}/view-sets")
def view_sets(pid: str, cid: str):
    return _call(wb(pid).view_sets, cid)


@router.post("/api/projects/{pid}/candidates/{cid}/unapprove")
def unapprove(pid: str, cid: int, body: Unapprove = Unapprove()):
    return _job_call(wb(pid).unapprove, cid, body.restore)


@router.post("/api/projects/{pid}/candidates/{cid}/unreject")
def unreject(pid: str, cid: int):
    return _call(wb(pid).unreject, cid)


@router.get("/api/projects/{pid}/candidates/{cid}/file/{name:path}")
def candidate_file(pid: str, cid: int, name: str):
    """sheet.png, preview.gif, frames/NN.png or raw.png of one candidate."""
    cand = _call(wb(pid).candidate, cid)
    if name == "raw.png":
        return FileResponse(cand["raw_path"])
    base = Path(cand["conv_dir"] or "").resolve()
    target = (base / name).resolve()
    if not cand["conv_dir"] or base not in target.parents or not target.is_file():
        raise HTTPException(404, "no such file")
    return FileResponse(target, headers={"Cache-Control": "no-store"})
