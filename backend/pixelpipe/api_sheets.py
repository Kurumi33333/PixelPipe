"""Design-sheet generation, editing and adoption."""
from __future__ import annotations

from pathlib import Path

from fastapi import APIRouter, HTTPException, Query
from fastapi.responses import FileResponse
from pydantic import BaseModel

from .api_support import _call, _job_call, wb

router = APIRouter()


@router.get("/api/projects/{pid}/characters/{cid}/sheet-prompt")
def sheet_prompt(pid: str, cid: str, reference_indices: list[int] = Query(default=[])):
    return _call(wb(pid).preview_sheet_prompt, cid, reference_indices)


@router.get("/api/projects/{pid}/characters/{cid}/sheet-reference/{index}")
def sheet_reference_image(pid: str, cid: str, index: int):
    return FileResponse(_call(wb(pid).sheet_reference_image, cid, index), media_type="image/png", headers={"Cache-Control": "no-cache"})


class Sheets(BaseModel):
    n: int = 2
    engine: str = "codex"
    reference_indices: list[int] = []


@router.post("/api/projects/{pid}/characters/{cid}/sheets")
def draw_sheets(pid: str, cid: str, body: Sheets):
    if not 1 <= body.n <= 8:
        raise HTTPException(400, "n must be between 1 and 8")
    return {"sheets": _job_call(wb(pid).draw_sheets, cid, body.n, body.engine, body.reference_indices)}


class SheetVariants(BaseModel):
    n: int = 2
    reroll: list[str] = []
    engine: str = "codex"
    reference_indices: list[int] = []


@router.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/variants")
def draw_sheet_variants(pid: str, cid: str, sid: int, body: SheetVariants):
    if not 1 <= body.n <= 8:
        raise HTTPException(400, "n must be between 1 and 8")
    return {"sheets": _job_call(wb(pid).draw_sheet_variants, cid, sid, body.n, body.reroll, body.engine, body.reference_indices)}


class SheetEdits(BaseModel):
    change: str
    n: int = 2
    engine: str = "codex"


@router.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/edits")
def draw_sheet_edits(pid: str, cid: str, sid: int, body: SheetEdits):
    if not 1 <= body.n <= 4:
        raise HTTPException(400, "n must be between 1 and 4")
    return {"sheets": _job_call(wb(pid).draw_sheet_edits, cid, sid, body.change, body.n, body.engine)}


class SheetImport(BaseModel):
    path: str
    approve: bool = True


@router.post("/api/projects/{pid}/characters/{cid}/sheets/import")
def import_sheet(pid: str, cid: str, body: SheetImport):
    return _job_call(wb(pid).import_sheet, cid, Path(body.path), body.approve)


@router.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/approve")
def approve_sheet(pid: str, cid: str, sid: int):
    return _job_call(wb(pid).approve_sheet, cid, sid)


@router.delete("/api/projects/{pid}/characters/{cid}/sheets/{sid}")
def delete_sheet(pid: str, cid: str, sid: int):
    return _call(wb(pid).delete_sheet, cid, sid)


class Purge(BaseModel):
    scope: str   # sheets / views / motions


@router.post("/api/projects/{pid}/characters/{cid}/purge-rejected")
def purge_rejected(pid: str, cid: str, body: Purge):
    return _call(wb(pid).purge_rejected, cid, body.scope)


@router.delete("/api/projects/{pid}/candidates/{cid}")
def delete_candidate(pid: str, cid: int):
    return _call(wb(pid).delete_candidate, cid)


@router.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/reject")
def reject_sheet(pid: str, cid: str, sid: int):
    return _job_call(wb(pid).reject_sheet, cid, sid)


@router.get("/api/projects/{pid}/sheets/{sid}/image")
def sheet_image(pid: str, sid: int):
    s = _call(wb(pid).sheet, sid)
    if not s["raw_path"] or not Path(s["raw_path"]).is_file():
        raise HTTPException(404, "no image")
    return FileResponse(s["raw_path"], headers={"Cache-Control": "no-store"})


class Anchor(BaseModel):
    candidate_id: int


@router.post("/api/projects/{pid}/characters/{cid}/anchor")
def set_anchor(pid: str, cid: str, body: Anchor):
    return _call(wb(pid).set_anchor, cid, body.candidate_id)
