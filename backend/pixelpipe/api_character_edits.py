"""Character variants and playtest adjustments."""
from __future__ import annotations

from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse, Response
from pydantic import BaseModel

from . import schemas, spritenormals
from .api_support import _call, _job_call, wb

router = APIRouter()


class Roster(BaseModel):
    text: str


@router.post("/api/projects/{pid}/characters/split")
def split_roster(pid: str, body: Roster):
    """Agent turns one big setting document into per-character proposals (read-only)."""
    try:
        return _call(wb(pid).split_roster, body.text)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


class BatchCharacters(BaseModel):
    characters: list[dict]
    confirm: bool = False


@router.post("/api/projects/{pid}/characters/batch")
def create_characters(pid: str, body: BatchCharacters):
    return _call(wb(pid).create_characters, body.characters, body.confirm)


@router.get("/api/projects/{pid}/characters/{cid}")
def character(pid: str, cid: str):
    return _call(wb(pid).character_detail, cid)


class VariantName(BaseModel):
    name: str


@router.post("/api/projects/{pid}/characters/{cid}/variants")
def create_character_variant(pid: str, cid: str, body: VariantName):
    return _call(wb(pid).create_character_variant, cid, body.name)


@router.put("/api/projects/{pid}/characters/{cid}/variant")
def rename_character_variant(pid: str, cid: str, body: VariantName):
    return _call(wb(pid).rename_character_variant, cid, body.name)


@router.post("/api/projects/{pid}/characters/{cid}/restart", response_model=schemas.CharacterRestart)
def restart_character(pid: str, cid: str):
    return _job_call(wb(pid).restart_character_design, cid)


# --- playtest review (§176) --------------------------------------------------------------
class CellFix(BaseModel):
    scale: float = 1.0
    dx: int = 0
    dy: int = 0


class TuningBody(BaseModel):
    cells: dict[str, CellFix | None]


@router.get("/api/projects/{pid}/characters/{cid}/playtest")
def playtest(pid: str, cid: str):
    return _call(wb(pid).playtest, cid)


class PlaytestPassed(BaseModel):
    passed: bool


@router.put("/api/projects/{pid}/characters/{cid}/playtest-passed")
def set_playtest_passed(pid: str, cid: str, body: PlaytestPassed):
    w = wb(pid)
    passed = _call(w.set_playtest_passed, cid, body.passed)
    return {"passed": passed, "publish": w.last_publish if passed else None}


class CellBody(BaseModel):
    sw: int = 100
    sh: int = 100
    dx: int = 0


@router.put("/api/projects/{pid}/characters/{cid}/cells/{cell}/body")
def set_cell_body(pid: str, cid: str, cell: str, body: CellBody):
    return _call(wb(pid).set_cell_body, cid, cell, body.sw, body.sh, body.dx)


class StandardHeight(BaseModel):
    height: int | None = None   # None = back to the median of the character's own idles


@router.get("/api/projects/{pid}/characters/{cid}/standard-height")
def standard_height(pid: str, cid: str):
    return {"height": _call(wb(pid).standard_height, cid)}


@router.put("/api/projects/{pid}/characters/{cid}/standard-height")
def set_standard_height(pid: str, cid: str, body: StandardHeight):
    return {"height": _call(wb(pid).set_standard_height, cid, body.height)}


@router.get("/api/projects/{pid}/characters/{cid}/normalize")
def normalize_plan(pid: str, cid: str):
    return _call(wb(pid).normalize_plan, cid)


@router.post("/api/projects/{pid}/characters/{cid}/normalize")
def normalize_apply(pid: str, cid: str):
    return _call(wb(pid).normalize_apply, cid)


@router.delete("/api/projects/{pid}/characters/{cid}/normalize")
def normalize_undo(pid: str, cid: str):
    return _call(wb(pid).normalize_undo, cid)


@router.put("/api/projects/{pid}/characters/{cid}/tuning")
def set_tuning(pid: str, cid: str, body: TuningBody):
    return _call(wb(pid).set_tuning, cid, {k: v and v.model_dump() for k, v in body.cells.items()})


@router.get("/api/projects/{pid}/characters/{cid}/approved/{cell}/frames/{n}")
def approved_frame(pid: str, cid: str, cell: str, n: str):
    workbench = wb(pid)
    path, mirrored = _call(workbench.approved_frame, cid, cell, n)
    headers = {"Cache-Control": "no-cache"}
    if mirrored:
        return Response(workbench.frame_png(path, mirrored), media_type="image/png", headers=headers)
    return FileResponse(path, headers=headers)


@router.get("/api/projects/{pid}/characters/{cid}/approved/{cell}/normals/{n}")
def approved_normal(pid: str, cid: str, cell: str, n: str, strength: float | None = None):
    return Response(_call(wb(pid).approved_normal, cid, cell, n, strength), media_type="image/png", headers={"Cache-Control": "no-cache"})


class NormalStrength(BaseModel):
    strength: float | None = None   # None = back to the default


@router.get("/api/projects/{pid}/characters/{cid}/normal-strength")
def normal_strength(pid: str, cid: str):
    return {"strength": _call(wb(pid).normal_strength, cid), "available": spritenormals.available()}


@router.put("/api/projects/{pid}/characters/{cid}/normal-strength")
def set_normal_strength(pid: str, cid: str, body: NormalStrength):
    return {"strength": _call(wb(pid).set_normal_strength, cid, body.strength), "available": spritenormals.available()}


class Bible(BaseModel):
    fields: dict = {}
    confirm: bool = False


@router.put("/api/projects/{pid}/characters/{cid}/bible")
def update_bible(pid: str, cid: str, body: Bible):
    return _call(wb(pid).update_bible, cid, body.fields, body.confirm)
