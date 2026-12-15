"""Drawing specs, generation jobs and their inputs."""
from __future__ import annotations

from pathlib import Path

from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse
from pydantic import BaseModel

from . import videojob
from .api_support import _call, _job_call, wb
from .flow_image_options import FlowImageOptions
from .videojob import DEFAULT_RESOLUTION, VideoResolution
from .wb_flow_image import ENGINE as FLOW_IMAGE_ENGINE

router = APIRouter()


def _check_flow_cooldown(confirmed_until: float | None) -> None:
    try:
        videojob.check_flow_cooldown(confirmed_until)
    except videojob.FlowCooldown as e:
        raise HTTPException(409, {"code": "FLOW_COOLDOWN", "until": e.until, "remaining_seconds": e.remaining_seconds}) from e


class NewSpec(BaseModel):
    character_id: str
    clip: str
    direction: str


@router.get("/api/projects/{pid}/specs")
def specs(pid: str):
    return wb(pid).list_specs()


@router.post("/api/projects/{pid}/specs")
def create_spec(pid: str, body: NewSpec):
    return _call(wb(pid).create_spec, body.character_id, body.clip, body.direction)


@router.get("/api/projects/{pid}/specs/{sid}")
def spec(pid: str, sid: int):
    return _call(wb(pid).spec, sid)


class Draw(BaseModel):
    n: int = 4
    engine: str = "codex"   # codex / flow / flow_image
    no_guide: bool = False   # a simple motion: no pose-guide image and no pose line in the prompt
    flow_image_options: FlowImageOptions | None = None
    confirmed_cooldown_until: float | None = None


@router.get("/api/projects/{pid}/specs/{sid}/pose-guide")
def pose_guide(pid: str, sid: int, engine: str | None = None):
    workbench = wb(pid)
    f = _call(workbench.flow_image_guide if engine == FLOW_IMAGE_ENGINE else workbench.pose_guide_file, sid)
    if f is None:
        raise HTTPException(404, "this clip has no pose guide")
    return FileResponse(f, headers={"Cache-Control": "no-cache"})   # a redrawn guide keeps its URL: the browser revalidates every time


@router.post("/api/projects/{pid}/specs/{sid}/draw")
def draw(pid: str, sid: int, body: Draw):
    if not 1 <= body.n <= 16:
        raise HTTPException(400, "n must be between 1 and 16")
    workbench = wb(pid)
    if body.engine == FLOW_IMAGE_ENGINE:
        _check_flow_cooldown(body.confirmed_cooldown_until)
    return {"generations": _job_call(workbench.draw, sid, body.n, body.engine, body.no_guide, body.flow_image_options,
                                      body.confirmed_cooldown_until)}


@router.get("/api/projects/{pid}/specs/{sid}/video-reference")
def video_reference(pid: str, sid: int):
    return FileResponse(_call(wb(pid).video_reference, sid), media_type="image/png", headers={"Cache-Control": "no-cache"})


class DrawVideo(BaseModel):
    n: int = 1
    ref_video: str | None = None   # title of the motion reference video in the Flow project (default none: videojob.DEFAULT_REF)
    resolution: VideoResolution = DEFAULT_RESOLUTION
    confirmed_cooldown_until: float | None = None


@router.post("/api/projects/{pid}/specs/{sid}/draw-video")
def draw_video(pid: str, sid: int, body: DrawVideo):
    """Create a Flow video for the clip and use it for each editable direction."""
    if not 1 <= body.n <= 4:
        raise HTTPException(400, "n must be between 1 and 4")
    workbench = wb(pid)
    if videojob.REAL:
        _check_flow_cooldown(body.confirmed_cooldown_until)
    return {"generations": _job_call(workbench.draw_video, sid, body.n, body.ref_video, body.resolution, body.confirmed_cooldown_until)}


class CandidateEdits(BaseModel):
    change: str
    n: int = 2
    engine: str = "codex"


@router.post("/api/projects/{pid}/candidates/{cid}/edits")
def draw_candidate_edits(pid: str, cid: int, body: CandidateEdits):
    """One change to one picture (a view cut or a motion sheet); the picture is the reference."""
    if not 1 <= body.n <= 16:
        raise HTTPException(400, "n must be between 1 and 16")
    return {"generations": _job_call(wb(pid).draw_candidate_edits, cid, body.change, body.n, body.engine)}


class RedrawRow(BaseModel):
    row: int
    n: int = 1
    engine: str = "codex"


@router.post("/api/projects/{pid}/candidates/{cid}/redraw-row")
def redraw_row(pid: str, cid: int, body: RedrawRow):
    """Draw one row of a row-by-row motion again; the rest of the sheet is kept."""
    if not 1 <= body.n <= 16:
        raise HTTPException(400, "n must be between 1 and 16")
    return {"generations": _job_call(wb(pid).redraw_row, cid, body.row, body.n, body.engine)}


class ImportRaw(BaseModel):
    path: str


@router.post("/api/projects/{pid}/specs/{sid}/import")
def import_raw(pid: str, sid: int, body: ImportRaw):
    p = Path(body.path)
    if not p.is_file():
        raise HTTPException(400, f"not a file: {p}")
    return {"candidate": _job_call(wb(pid).import_raw, sid, p)}


@router.get("/api/projects/{pid}/specs/{sid}/candidates")
def candidates(pid: str, sid: int):
    return wb(pid).list_candidates(sid)


@router.get("/api/projects/{pid}/generations/{gid}/inputs/{name}")
def generation_input(pid: str, gid: int, name: str):
    return FileResponse(_call(wb(pid).generation_input, gid, name), media_type="image/png")


@router.get("/api/projects/{pid}/sheets/{sid}/inputs/{name}")
def sheet_input(pid: str, sid: int, name: str):
    return FileResponse(_call(wb(pid).sheet_input, sid, name), media_type="image/png")


@router.get("/api/projects/{pid}/generations/{gid}/video")
def generation_video(pid: str, gid: int):
    return FileResponse(_call(wb(pid).generation_video, gid), media_type="video/mp4", headers={"Cache-Control": "no-cache"})


@router.post("/api/projects/{pid}/generations/{gid}/reprocess")
def reprocess_video(pid: str, gid: int):
    return _job_call(wb(pid).retry_video_processing, gid)


@router.post("/api/projects/{pid}/generations/{gid}/recover")
def recover_flow_image(pid: str, gid: int):
    return _job_call(wb(pid).recover_flow_image, gid)


@router.post("/api/projects/{pid}/generations/{gid}/dismiss")
def dismiss_generation(pid: str, gid: int):
    return _call(wb(pid).dismiss_generation, gid)


@router.get("/api/projects/{pid}/generations/{gid}")
def generation(pid: str, gid: int):
    workbench = wb(pid)
    jobs = workbench.generations_list(gid)
    if not jobs:
        raise HTTPException(404, "未找到生成任务")
    rows = workbench.db.all("SELECT id, spec_id, status, report FROM candidates WHERE generation_id = ? ORDER BY id", gid)
    return {**jobs[0], "candidates": [{"id": row["id"], "spec_id": row["spec_id"], "status": row["status"],
                                      "gate": (row["report"] or {}).get("overall")} for row in rows]}


@router.get("/api/projects/{pid}/generations")
def generations(pid: str):
    return wb(pid).generations_list()
