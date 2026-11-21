"""Asset packaging and library backups."""
from __future__ import annotations

from fastapi import APIRouter
from fastapi.responses import Response
from pydantic import BaseModel

from . import schemas
from .api_support import _call, _job_call, wb

router = APIRouter()


@router.get("/api/projects/{pid}/format-spec")
def format_spec(pid: str):
    """The sizes the pipeline fixes for every character (the spec page quotes these, never its own copy)."""
    return _call(wb(pid).format_spec)


# --- export ----------------------------------------------------------------------------------
@router.get("/api/projects/{pid}/export/pack")
def export_pack(pid: str, character: str | None = None):
    """Every approved clip (or only one character's) as a zip the Unity importer reads."""
    name, data = _call(wb(pid).export_pack, character)
    return Response(data, media_type="application/zip", headers={"Content-Disposition": f'attachment; filename="{name}"'})


# --- clear the library (§49) ---------------------------------------------------------------
class ClearLibrary(BaseModel):
    roster: bool = False


@router.get("/api/projects/{pid}/library")
def library_counts(pid: str):
    return wb(pid).library_counts()


@router.get("/api/projects/{pid}/library/backups")
def library_backups(pid: str) -> list[schemas.LibraryBackup]:
    return _call(wb(pid).library_backups)


@router.delete("/api/projects/{pid}/library/backups/{backup_id}")
def delete_library_backup(pid: str, backup_id: str) -> schemas.LibraryBackupDelete:
    return _job_call(wb(pid).delete_library_backup, backup_id)


@router.post("/api/projects/{pid}/library/clear")
def clear_library(pid: str, body: ClearLibrary):
    """Back up and clear the library while holding the draw queue guard."""
    return _job_call(wb(pid).clear_library, body.roster)
