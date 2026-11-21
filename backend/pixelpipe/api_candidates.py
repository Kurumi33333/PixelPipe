"""Candidate conversion, review and four-view adoption."""
from __future__ import annotations

from pathlib import Path

from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse
from pydantic import BaseModel

from .api_support import _call, wb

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
    """The colours a hand-painted pixel of this picture may use."""
    return _call(wb(pid).edit_palette, cid)


@router.post("/api/projects/{pid}/candidates/{cid}/reject")
def reject(pid: str, cid: int, body: Reject):
    return _call(wb(pid).reject, cid, body.reasons)


@router.post("/api/projects/{pid}/candidates/{cid}/reprocess")
def reprocess(pid: str, cid: int):
    """Re-run conversion + gates from the untouched raw image (after algorithm changes)."""
    return _call(wb(pid).start_conversion, cid, "reprocess")


@router.get("/api/projects/{pid}/candidates/{cid}/loop")
def loop_info(pid: str, cid: int):
    return _call(wb(pid).loop_info, cid)


class LoopPick(BaseModel):
    start: float | None = None   # None for both: back to the automatic pick
    period: float | None = None


@router.post("/api/projects/{pid}/candidates/{cid}/loop")
def set_loop(pid: str, cid: int, body: LoopPick):
    """Cut the candidate's video again on a cycle picked by hand (no Flow points)."""
    return _call(wb(pid).start_conversion, cid, "loop", (body.start, body.period))


@router.post("/api/projects/{pid}/candidates/{cid}/approve")
def approve(pid: str, cid: int, force: bool = False):
    return _call(wb(pid).approve, cid, "user", force)


class Unapprove(BaseModel):
    restore: int | None = None


@router.post("/api/projects/{pid}/candidates/{cid}/approve-set")
def approve_view_set(pid: str, cid: int):
    """Adopt the whole four-view row this cut belongs to."""
    return _call(wb(pid).approve_view_set, cid)


@router.get("/api/projects/{pid}/characters/{cid}/view-sets")
def view_sets(pid: str, cid: str):
    return _call(wb(pid).view_sets, cid)


@router.post("/api/projects/{pid}/candidates/{cid}/unapprove")
def unapprove(pid: str, cid: int, body: Unapprove = Unapprove()):
    return _call(wb(pid).unapprove, cid, body.restore)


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
