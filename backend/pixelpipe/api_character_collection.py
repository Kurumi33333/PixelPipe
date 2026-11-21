"""Character collection, templates and character creation."""
from __future__ import annotations

from fastapi import APIRouter
from pydantic import BaseModel

from .api_support import _call, wb

router = APIRouter()


# --- characters & specs -------------------------------------------------------------------
@router.post("/api/projects/{pid}/characters/sync")
def sync_characters(pid: str):
    return _call(wb(pid).sync_characters)


@router.get("/api/projects/{pid}/characters")
def characters(pid: str):
    """Characters with template, bible status and asset-matrix progress."""
    return wb(pid).list_characters()


# --- asset templates, characters, matrix, review (§21) ---------------------------------------
@router.get("/api/projects/{pid}/templates")
def templates(pid: str):
    return wb(pid).templates()


class NewCharacter(BaseModel):
    id: str
    name: str
    template: str
    idea: str = ""


@router.post("/api/projects/{pid}/characters")
def create_character(pid: str, body: NewCharacter):
    return _call(wb(pid).build_reserved, body.id, body.name, body.template, body.idea)
