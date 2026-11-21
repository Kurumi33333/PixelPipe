"""HTTP routes of the character card (§436, module P3): the height table, archive / restore and the permanent delete.
"""
from __future__ import annotations

from fastapi import APIRouter
from pydantic import BaseModel

from .api_support import _call, wb

router = APIRouter()


class HeightIn(BaseModel):
    height_m: float


@router.get("/api/projects/{pid}/characters")
def characters_list(pid: str, archived: bool = False):
    """Characters with template, bible status and asset-matrix progress; archived ones only when asked (§436 B)."""
    return _call(wb(pid).list_characters, archived)


@router.get("/api/projects/{pid}/characters/{cid}/height")
def get_character_height(pid: str, cid: str):
    """The height in metres the game's table holds and the rows a conversion draws it in (§436 E)."""
    return _call(wb(pid).character_height_info, cid)


@router.put("/api/projects/{pid}/characters/{cid}/height")
def put_character_height(pid: str, cid: str, body: HeightIn):
    return _call(wb(pid).set_character_height, cid, body.height_m)


@router.post("/api/projects/{pid}/characters/{cid}/archive")
def archive_character(pid: str, cid: str):
    return _call(wb(pid).archive_character, cid)


@router.post("/api/projects/{pid}/characters/{cid}/restore")
def restore_character(pid: str, cid: str):
    return _call(wb(pid).restore_character, cid)


@router.delete("/api/projects/{pid}/characters/{cid}")
def delete_character(pid: str, cid: str):
    """Back up the character's files and rows, then delete them; its roster entry stays, unbuilt again."""
    return _call(wb(pid).delete_character, cid)
