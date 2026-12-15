"""Review gate for generated texture sources."""
from typing import Literal

from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse, Response
from PIL import Image
from pydantic import BaseModel, ConfigDict, Field

from . import codex, texture_generation as drafts
from .api_draws import _check_flow_cooldown
from .api_support import _call, wb
from .texture_style import check_tile
from .api_tools import pixel_base_image, TextureSettings, _read_meta, _tex_dir, store_texture

router = APIRouter(prefix="/api/projects/{pid}/tools/texture-drafts")


class TextureBrief(BaseModel):
    model_config = ConfigDict(str_strip_whitespace=True)
    family: str
    name: str = Field(min_length=1, max_length=64)
    detail: str = Field(min_length=1, max_length=400)
    engine: Literal["codex", "flow"] = "codex"
    confirmed_until: float | None = None


def _public(job):
    return {key: job[key] for key in ("id", "status", "family", "name", "detail", "engine", "error") if key in job}


def _load(pid: str, jid: int):
    folder = drafts.directory(wb(pid).p, jid)
    if not (folder / "job.json").is_file():
        raise HTTPException(404, "找不到贴图候选")
    return folder, drafts.read(folder)


@router.get("")
def texture_drafts(pid: str):
    root = drafts.directory(wb(pid).p, 0).parent
    jobs = [drafts.read(path.parent) for path in sorted(root.glob("*/job.json"), reverse=True)]
    return {"families": {key: val[0] for key, val in drafts.FAMILIES.items()},
            "items": [_public(j) for j in jobs if j["status"] in ("queued", "running", "review", "failed")]}


@router.post("")
def generate_texture(pid: str, body: TextureBrief):
    workbench = wb(pid)
    if body.family not in drafts.FAMILIES:
        raise HTTPException(400, "未知贴图风格")
    if body.engine == "flow":
        _check_flow_cooldown(body.confirmed_until)
    else:
        _call(codex.preflight, "codex")
    return _public(drafts.create(workbench, body))


@router.get("/reference/{family}")
def reference(pid: str, family: str):
    wb(pid)
    if family not in drafts.FAMILIES:
        raise HTTPException(404, "未知贴图风格")
    return Response(_call(drafts.reference_png, drafts.FAMILIES[family][1]), media_type="image/png")


@router.get("/{jid}")
def texture_job(pid: str, jid: int):
    _, job = _load(pid, jid)
    return {**_public(job), "texture_id": job.get("texture_id"), "style": job.get("style")}


@router.get("/{jid}/preview")
def preview(pid: str, jid: int):
    folder, job = _load(pid, jid)
    if job["status"] != "review":
        raise HTTPException(409, "候选不可用")
    return FileResponse(folder / "preview.png")


@router.post("/{jid}/reject")
def reject(pid: str, jid: int):
    with drafts.LOCK:
        folder, job = _load(pid, jid)
        if job["status"] not in ("review", "failed"):
            raise HTTPException(409, "候选状态已变化")
        job.update(status="rejected")
        drafts.save(folder, job)
    return {"ok": True}


@router.post("/{jid}/approve")
def approve(pid: str, jid: int):
    with drafts.LOCK:
        folder, job = _load(pid, jid)
        if job["status"] == "approved":
            return _read_meta(_tex_dir(pid, job["texture_id"]))
        if job["status"] != "review":
            raise HTTPException(409, "只有待验收的贴图可以入库")
        with Image.open(folder / job["source"]) as source:
            settings = TextureSettings(name=job["name"])
            rgb = source.convert("RGB")
            tile = pixel_base_image(rgb, settings)
            _call(check_tile, tile, job["family"])
            with Image.open(folder / "preview.png") as reviewed:
                if reviewed.size != tile.size or reviewed.convert("RGB").tobytes() != tile.tobytes():
                    raise HTTPException(409, "原图与验收预览不一致，请重新生成。")
            result = store_texture(pid, rgb, settings, family=job["family"])
        job.update(status="approved", texture_id=result["id"])
        drafts.save(folder, job)
        return result
