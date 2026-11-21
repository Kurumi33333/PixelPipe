"""World documents and their uploads."""
from __future__ import annotations

from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse
from pydantic import BaseModel

from . import schemas
from .api_support import _call, wb

router = APIRouter()


class WorldBody(BaseModel):
    text: str


@router.get("/api/projects/{pid}/world", response_model=schemas.World)
def get_world(pid: str):
    return wb(pid).get_world()


@router.put("/api/projects/{pid}/world", response_model=schemas.World)
def put_world(pid: str, body: WorldBody):
    return wb(pid).set_world(body.text)


class WorldDocUpload(BaseModel):
    name: str
    data: str  # base64


@router.post("/api/projects/{pid}/world/docs", response_model=schemas.World)
def add_world_doc(pid: str, body: WorldDocUpload):
    import base64
    import binascii

    try:
        raw = base64.b64decode(body.data, validate=True)
    except (binascii.Error, ValueError) as e:
        raise HTTPException(400, "data is not valid base64") from e
    return _call(wb(pid).world_add_doc, body.name, raw)


@router.get("/api/projects/{pid}/world/docs/{name}/file")
def world_doc_file(pid: str, name: str):
    """The original upload, for the in-page preview (html is sandboxed: scripts may run, but never as this origin)."""
    import mimetypes

    w = wb(pid)
    path = w.p.world_dir / w._doc_name(name)
    if not path.is_file():
        raise HTTPException(404, "no such document")
    mime = {".md": "text/markdown", ".markdown": "text/markdown", ".txt": "text/plain"}.get(path.suffix.lower()) or mimetypes.guess_type(path.name)[0] or "application/octet-stream"
    headers = {"Content-Security-Policy": "sandbox allow-scripts allow-same-origin"} if path.suffix.lower() in (".html", ".htm") else {}
    return FileResponse(path, media_type=mime + ("; charset=utf-8" if mime.startswith("text/") else ""), headers=headers)


@router.delete("/api/projects/{pid}/world/docs/{name}", response_model=schemas.World)
def delete_world_doc(pid: str, name: str):
    return _call(wb(pid).world_delete_doc, name)
