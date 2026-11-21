"""HTTP routes of the recycle bin (handbook §576): what the page lists, restores and empties. The logic is `trash.Trash`; deleting
user work anywhere else in the backend goes through `wb(pid).trash.discard(...)`, never around it."""
from __future__ import annotations

from fastapi import APIRouter
from pydantic import BaseModel

from .api_support import _call, wb

router = APIRouter()


def _trash(pid: str):
    return wb(pid).trash


class TrashItem(BaseModel):
    id: str
    kind: str
    label: str
    deleted_at: str
    bytes: int = 0
    file_count: int = 0
    row_counts: dict[str, int] = {}
    meta: dict = {}


class LegacyBackup(BaseModel):
    path: str
    group: str
    bytes: int
    modified: str


class TrashListing(BaseModel):
    items: list[TrashItem]
    legacy: list[LegacyBackup]
    keep_days: int


class EmptyIn(BaseModel):
    older_than_days: float | None = None


class LegacyIn(BaseModel):
    path: str


@router.get("/api/projects/{pid}/trash")
def trash_list(pid: str) -> TrashListing:
    from .trash import DEFAULT_KEEP_DAYS

    t = _trash(pid)
    return TrashListing(items=t.list(), legacy=t.legacy(), keep_days=DEFAULT_KEEP_DAYS)


@router.post("/api/projects/{pid}/trash/{item_id}/restore")
def trash_restore(pid: str, item_id: str):
    return _call(_trash(pid).restore, item_id)


@router.delete("/api/projects/{pid}/trash/{item_id}")
def trash_purge(pid: str, item_id: str):
    return _call(_trash(pid).purge, item_id)


@router.post("/api/projects/{pid}/trash/empty")
def trash_empty(pid: str, body: EmptyIn):
    return _call(_trash(pid).empty, body.older_than_days)


@router.post("/api/projects/{pid}/trash/legacy/purge-all")
def trash_purge_all_legacy(pid: str):
    return _call(_trash(pid).purge_all_legacy)


@router.post("/api/projects/{pid}/trash/legacy/purge")
def trash_purge_legacy(pid: str, body: LegacyIn):
    return _call(_trash(pid).purge_legacy, body.path)
