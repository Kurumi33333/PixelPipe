"""HTTP routes of the sprite atlas (§493): search the public CC0 sprite dataset, look at sprites, collect them into a project, download."""
from __future__ import annotations

from fastapi import APIRouter
from fastapi.responses import Response
from pydantic import BaseModel

from . import atlas
from .api_support import _call as run
from .api_support import wb

router = APIRouter()
IMMUTABLE = {"Cache-Control": "public, max-age=31536000, immutable"}   # a sprite of a given row never changes


def _call(fn, *args, **kw):
    return run(lambda: fn(*args, **kw))


def _img(idx: int) -> Response:
    data = _call(atlas.ready, idx)
    if data is None:   # still being fetched: the page asks again in a moment
        return Response(status_code=503, headers={"Retry-After": "1", "Cache-Control": "no-store"})
    return Response(data, media_type="image/png", headers=IMMUTABLE)


def _col(pid: str) -> atlas.Collection:
    return atlas.Collection(wb(pid).p.root)


class Pick(BaseModel):
    idx: int
    caption: str = ""
    subject: str = ""
    tag: str = ""      # the search word it was found with
    group: str = ""    # what it is for: 场景 / 图标 / 点缀


class CollectIn(BaseModel):
    items: list[Pick]


@router.get("/api/atlas/search")
def search(q: str, offset: int = 0, length: int = 48):
    return _call(atlas.search, q, offset, length)


@router.get("/api/atlas/status")
def status():
    return {"queue": atlas.status(), "index": atlas.index_status()}


@router.post("/api/atlas/index")
def index():
    return atlas.start_index()


@router.get("/api/atlas/img/{idx}.png")
def img(idx: int):
    return _img(idx)


@router.get("/api/projects/{pid}/atlas")
def items(pid: str):
    return {"items": _col(pid).list()}


@router.post("/api/projects/{pid}/atlas")
def collect(pid: str, body: CollectIn):
    col = _col(pid)
    return {"items": [_call(col.collect, p.idx, p.caption, p.subject, p.tag, p.group) for p in body.items]}


@router.delete("/api/projects/{pid}/atlas/{slug}")
def remove(pid: str, slug: str):
    _call(_col(pid).remove, slug)
    return {"removed": slug}


@router.get("/api/projects/{pid}/atlas/pack")
def pack(pid: str, scale: int = 1):
    return Response(_col(pid).pack(scale), media_type="application/zip", headers={"Content-Disposition": 'attachment; filename="sprites.zip"'})


@router.get("/api/projects/{pid}/atlas/{slug}.png")
def sprite(pid: str, slug: str, scale: int = 1):
    f = _call(_col(pid).file, slug)
    # a slug carries its dataset row, so its picture never changes: the browser keeps it; the native size is sent as it is on disk
    return Response(f.read_bytes() if scale <= 1 else atlas.scaled(f, scale), media_type="image/png", headers={**IMMUTABLE, "Content-Disposition": f'inline; filename="{slug}.png"'})
