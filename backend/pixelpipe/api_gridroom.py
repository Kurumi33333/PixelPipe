"""GridRoom level-design API: read, edit, and save Unity GridRoomPlan JSON blueprints."""
from __future__ import annotations

import json
import os
import re
from pathlib import Path
from typing import Any, Literal

from fastapi import APIRouter, HTTPException
from pydantic import BaseModel, ConfigDict, Field

from .api_support import wb
from .config import REPO_ROOT

router = APIRouter()

ROOMS_DIR = REPO_ROOT / "game" / "Assets" / "Valley" / "Pcg" / "Rooms"
_SAFE_ROOM = re.compile(r"^[a-zA-Z0-9_-]{1,64}$")


def _room_path(stem: str) -> Path:
    if not _SAFE_ROOM.match(stem):
        raise HTTPException(400, "invalid room id")
    return ROOMS_DIR / f"{stem}.json"


def _is_plan(data: dict[str, Any]) -> bool:
    return isinstance(data, dict) and isinstance(data.get("levelRows"), list) and isinstance(data.get("surfaceRows"), list)


def _write_json(path: Path, data: dict[str, Any]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + ".tmp")
    tmp.write_text(json.dumps(data, ensure_ascii=False, indent=4), encoding="utf-8")
    os.replace(tmp, path)


class GridRoomPlanPayload(BaseModel):
    # Unity also owns landscape data and may extend the blueprint independently.
    model_config = ConfigDict(extra="allow")

    roomId: str = Field(..., min_length=1, max_length=64)
    lightingPreset: Literal["Village", "Forest", "Snow", "Cave"] = "Village"
    displayName: str = Field("", max_length=128)
    width: int = Field(..., ge=4, le=128)
    depth: int = Field(..., ge=4, le=128)
    seed: int = 20261128
    levelRows: list[str]
    surfaceRows: list[str]
    structures: list[dict[str, Any]] = Field(default_factory=list)
    props: list[dict[str, Any]] = Field(default_factory=list)
    overheadLines: list[dict[str, Any]] = Field(default_factory=list)
    portals: list[dict[str, Any]] = Field(default_factory=list)


class CreateRoomReq(BaseModel):
    fileStem: str = Field(..., min_length=1, max_length=64)
    roomId: str = Field(..., min_length=1, max_length=64)
    displayName: str = Field("", max_length=128)
    width: int = Field(26, ge=6, le=96)
    depth: int = Field(18, ge=6, le=96)


@router.get("/api/projects/{pid}/gridrooms")
def list_gridrooms(pid: str) -> dict[str, Any]:
    wb(pid)
    ROOMS_DIR.mkdir(parents=True, exist_ok=True)
    items: list[dict[str, Any]] = []
    for p in sorted(ROOMS_DIR.glob("*.json")):
        try:
            data = json.loads(p.read_text(encoding="utf-8-sig"))
        except (ValueError, OSError):
            continue
        if not _is_plan(data):
            continue
        items.append({
            "file": p.stem,
            "roomId": data.get("roomId", p.stem),
            "displayName": data.get("displayName", p.stem),
            "width": data.get("width", 0),
            "depth": data.get("depth", 0),
            "structuresCount": len(data.get("structures", [])),
            "propsCount": len(data.get("props", [])),
        })
    return {"rooms": items, "dir": "game/Assets/Valley/Pcg/Rooms"}


@router.get("/api/projects/{pid}/gridrooms/{room_file}")
def get_gridroom(pid: str, room_file: str) -> dict[str, Any]:
    wb(pid)
    p = _room_path(room_file)
    if not p.is_file():
        raise HTTPException(404, "room plan not found")
    try:
        data = json.loads(p.read_text(encoding="utf-8-sig"))
    except ValueError as e:
        raise HTTPException(500, f"invalid room json: {e}") from e
    if not _is_plan(data):
        raise HTTPException(400, "not a GridRoomPlan json")
    return {"file": p.stem, "plan": data}


@router.put("/api/projects/{pid}/gridrooms/{room_file}")
def save_gridroom(pid: str, room_file: str, req: GridRoomPlanPayload) -> dict[str, Any]:
    wb(pid)
    p = _room_path(room_file)
    if len(req.levelRows) != req.depth or len(req.surfaceRows) != req.depth:
        raise HTTPException(400, f"levelRows/surfaceRows length must equal depth ({req.depth})")
    for i, r in enumerate(req.levelRows):
        if len(r) != req.width:
            raise HTTPException(400, f"levelRows[{i}] length {len(r)} != width {req.width}")
    for i, r in enumerate(req.surfaceRows):
        if len(r) != req.width:
            raise HTTPException(400, f"surfaceRows[{i}] length {len(r)} != width {req.width}")
    data = req.model_dump(exclude_unset=True)
    _write_json(p, data)
    return {"ok": True, "file": p.stem, "plan": data}


@router.post("/api/projects/{pid}/gridrooms")
def create_gridroom(pid: str, req: CreateRoomReq) -> dict[str, Any]:
    wb(pid)
    p = _room_path(req.fileStem)
    if p.exists():
        raise HTTPException(409, f"{req.fileStem}.json already exists")
    data = {
        "roomId": req.roomId,
        "displayName": req.displayName or req.roomId,
        "width": req.width,
        "depth": req.depth,
        "seed": 20261201,
        "levelRows": ["1" * req.width for _ in range(req.depth)],
        "surfaceRows": ["G" * req.width for _ in range(req.depth)],
        "structures": [],
        "props": [],
        "overheadLines": [],
        "portals": [],
    }
    _write_json(p, data)
    return {"ok": True, "file": p.stem, "plan": data}
