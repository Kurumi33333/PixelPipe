"""HTTP routes of the effect library (§481): the pixelfx catalog and sheets (global), and each project's adopted effects."""
from __future__ import annotations

import json

from fastapi import APIRouter
from fastapi.responses import FileResponse, Response
from pydantic import BaseModel

from . import effects, effects_custom, effects_generate
from .api_support import _call as run
from .api_support import wb

router = APIRouter()


def _call(fn, *args, **kw):
    return run(lambda: fn(*args, **kw))


def _lib(pid: str) -> effects.Library:
    b = wb(pid)
    return effects.Library(b.p.root, int(b.p.art["ppu"]))


def _custom(pid: str) -> effects_custom.Custom:
    return effects_custom.Custom(wb(pid).p.root, pid)


def _opts(text: str | None) -> dict:
    try:
        return json.loads(text) if text else {}
    except ValueError as e:
        raise ValueError("opts is not JSON") from e


@router.get("/api/effects/catalog")
def catalog():
    return _call(effects.catalog)


@router.get("/api/effects/preview/module/{module:path}", include_in_schema=False)
def preview_module(module: str):
    return FileResponse(_call(effects.preview_module, module), media_type="text/javascript",
                        headers={"Cache-Control": "no-cache", "X-Content-Type-Options": "nosniff"})


@router.get("/api/effects/preview/poster/{fx_id:path}.png", include_in_schema=False)
def preview_poster(fx_id: str):
    return FileResponse(_call(effects.preview_poster, fx_id), media_type="image/png",
                        headers={"Cache-Control": "private, max-age=3600"})


@router.get("/api/effects/sheet/{fx_id:path}.png")
def sheet_png(fx_id: str, opts: str | None = None):
    png, _ = _call(lambda: effects.sheet(fx_id, _opts(opts)))
    return FileResponse(png, media_type="image/png", headers={"Cache-Control": "public, max-age=86400"})


@router.get("/api/effects/thumb/{fx_id:path}.png")
def thumb_png(fx_id: str, s: int = 0):
    png, m = _call(effects.thumb, fx_id, bool(s))
    return FileResponse(png, media_type="image/png", headers={
        "Cache-Control": "no-cache", "X-Fx-Cell": f"{m['cell'][0]},{m['cell'][1]}", "X-Fx-Frames": str(m["frames"]),
        "X-Fx-Fps": str(m["fps"]), "X-Fx-Peak": str(m["peak"]), "X-Fx-Cols": str(m["cols"]),
        "Access-Control-Expose-Headers": "X-Fx-Cell,X-Fx-Frames,X-Fx-Fps,X-Fx-Peak,X-Fx-Cols"})


@router.get("/api/effects/info/{fx_id:path}")
def sheet_info(fx_id: str, opts: str | None = None):
    return _call(lambda: effects.sheet_info(fx_id, _opts(opts)))


@router.get("/api/projects/{pid}/effects")
def library(pid: str):
    lib = _lib(pid)
    return {"items": _call(lib.list), "favorites": _call(lib.favorites), "ready": effects.available()}


class FavIn(BaseModel):
    id: str
    on: bool


@router.put("/api/projects/{pid}/effects/favorite")
def favorite(pid: str, body: FavIn):
    return {"favorites": _call(_lib(pid).set_favorite, body.id, body.on)}


class AdoptIn(BaseModel):
    id: str
    options: dict = {}
    scale: int = 1
    name: str | None = None
    slug: str | None = None   # given: re-make that library entry with these options


@router.post("/api/projects/{pid}/effects/adopt")
def adopt(pid: str, body: AdoptIn):
    return _call(lambda: _lib(pid).adopt(body.id, body.options, body.scale, body.name, body.slug))


class RenameIn(BaseModel):
    name: str


@router.put("/api/projects/{pid}/effects/library/{slug}")
def rename(pid: str, slug: str, body: RenameIn):
    return _call(_lib(pid).rename, slug, body.name)


@router.delete("/api/projects/{pid}/effects/library/{slug}")
def remove(pid: str, slug: str):
    _call(_lib(pid).remove, slug)
    return {"removed": slug}


@router.get("/api/projects/{pid}/effects/library/{slug}.png")
def library_png(pid: str, slug: str):
    return FileResponse(_call(_lib(pid).image, slug), media_type="image/png", headers={"Cache-Control": "no-cache"})


@router.get("/api/projects/{pid}/effects/pack")
def pack(pid: str):
    data = _call(_lib(pid).pack, pid)
    return Response(data, media_type="application/zip", headers={"Content-Disposition": f'attachment; filename="{pid}-effects.zip"'})


# --- the project's own effects (§487) ---
@router.get("/api/projects/{pid}/effects/custom")
def custom_list(pid: str):
    return _call(_custom(pid).list)


class CustomIn(BaseModel):
    name: str = ""
    base: str | None = None   # an effect id to start from; none = the blank template


@router.post("/api/projects/{pid}/effects/custom")
def custom_create(pid: str, body: CustomIn):
    return _call(_custom(pid).create, body.name, body.base)


@router.get("/api/projects/{pid}/effects/custom/{slug}/source")
def custom_source(pid: str, slug: str):
    return {"code": _call(_custom(pid).source, slug)}


class CustomSave(BaseModel):
    code: str | None = None
    name: str | None = None
    status: str | None = None   # candidate / adopted / rejected


@router.put("/api/projects/{pid}/effects/custom/{slug}")
def custom_save(pid: str, slug: str, body: CustomSave):
    return _call(_custom(pid).save, slug, body.code, body.name, None, None, body.status)


@router.delete("/api/projects/{pid}/effects/custom")
def custom_purge(pid: str):
    """Permanently delete every rejected own effect."""
    return {"removed": _call(_custom(pid).purge)}


@router.delete("/api/projects/{pid}/effects/custom/{slug}")
def custom_remove(pid: str, slug: str):
    _call(_custom(pid).remove, slug)
    return {"removed": slug}


# --- generated effects (§490, §492) ---
class GenerateIn(BaseModel):
    prompt: str
    base: str | None = None   # an effect id to start from (a rework / variant); none = from scratch
    n: int = 1                # how many candidates to draw


@router.post("/api/projects/{pid}/effects/generate")
def generate(pid: str, body: GenerateIn):
    return {"jobs": _call(effects_generate.start, wb(pid).p.root, pid, body.prompt, body.base, body.n)}


@router.get("/api/projects/{pid}/effects/generate")
def generate_jobs(pid: str):
    return {"jobs": effects_generate.jobs(wb(pid).p.root, pid)}


@router.delete("/api/projects/{pid}/effects/generate/{job_id}")
def generate_dismiss(pid: str, job_id: str):
    _call(effects_generate.dismiss, pid, job_id)
    return {"removed": job_id}
