"""Workbench utility tools: 128px texture pixelizer, normal generator, and asset export."""
from __future__ import annotations

import base64
import binascii
import io
import json
import re
import shutil
import tempfile
import threading
import time
from datetime import datetime, timezone
from pathlib import Path
from typing import Literal

import numpy as np
from fastapi import APIRouter, HTTPException
from fastapi.responses import FileResponse
from PIL import Image, ImageEnhance
from pydantic import BaseModel, Field

from . import codex, prompts_agent, spritenormals
from .api_support import _call, wb
from .texture_style import check_tile

router = APIRouter()
_TEXTURE_LOCK = threading.RLock()

_DEFAULT_EXPORT_DIRECTORIES = [
    {"id": "textures", "label": "贴图资产", "path": "exports/textures"},
]

_SAFE_NAME = re.compile(r"^[a-zA-Z0-9_-]{1,64}$")


def _slugify(name: str) -> str:
    s = re.sub(r"[^a-zA-Z0-9_-]+", "_", name.strip()).strip("_").lower()
    return s[:48] or f"tex_{int(time.time())}"


def _textures_root(pid: str) -> Path:
    p = wb(pid).p.root / "textures"
    p.mkdir(parents=True, exist_ok=True)
    return p


def _tex_dir(pid: str, tid: str) -> Path:
    if not _SAFE_NAME.match(tid):
        raise HTTPException(400, "invalid texture id")
    d = _textures_root(pid) / tid
    if not d.is_dir():
        raise HTTPException(404, "texture not found")
    return d


def _read_meta(d: Path) -> dict:
    meta_path = d / "meta.json"
    if not meta_path.is_file():
        return {"id": d.name, "name": d.name}
    meta = json.loads(meta_path.read_text(encoding="utf-8"))
    # Older assets already have the ungraded cache but predate its revision field.
    pixel_base = d / "pixel_base.png"
    if not meta.get("pixel_revision") and pixel_base.is_file():
        meta["pixel_revision"] = str(pixel_base.stat().st_mtime_ns)
    return meta


def _write_meta(d: Path, meta: dict) -> None:
    (d / "meta.json").write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")


def _resolve_export_directories(pid: str) -> list[dict]:
    project = wb(pid).p
    export_root = (project.root / "exports").resolve()
    if not export_root.is_relative_to(project.root.resolve()):
        raise HTTPException(400, "导出目录必须位于当前项目内")
    directories = project.cfg.get("texture_exports") or _DEFAULT_EXPORT_DIRECTORIES
    result = []
    for item in directories:
        relative = Path(item["path"])
        destination = (project.root / relative).resolve()
        if relative.is_absolute() or not destination.is_relative_to(export_root):
            raise HTTPException(400, "贴图只能导出到当前项目的 exports 目录")
        result.append({"id": item["id"], "label": item["label"],
                       "path": relative.as_posix(), "full_path": destination})
    return result


class TextureSettings(BaseModel):
    name: str = Field(min_length=1, max_length=64)
    canvas_view: Literal["grade", "albedo", "normal"] = "grade"
    target_size: int = Field(default=128, ge=16, le=512)
    content_scale: float = Field(default=1.0, ge=0.25, le=4.0)
    palette_colors: int = Field(default=64, ge=0, le=256)
    contrast: float = Field(default=1.0, ge=0.5, le=2.5)
    black_level: float = Field(default=0.0, ge=0.0, le=0.45)
    white_level: float = Field(default=1.0, ge=0.55, le=1.0)
    saturation: float = Field(default=1.0, ge=0.0, le=2.0)
    hue: float = Field(default=0.0, ge=-180.0, le=180.0)
    seamless_edge: float = Field(default=0.06, ge=0.0, le=0.25)
    normal_strength: float = Field(default=2.4, ge=0.0, le=10.0)
    normal_method: Literal["auto", "spritefusion", "luminance"] = "luminance"


class PixelizeRequest(TextureSettings):
    data: str
    texture_id: str | None = None
    generate_normal: bool = True


class GenerateNormalRequest(BaseModel):
    strength: float = Field(default=1.8, ge=0.1, le=10.0)
    method: Literal["auto", "spritefusion", "luminance"] = "auto"


class StandaloneNormalRequest(BaseModel):
    name: str = Field(min_length=1, max_length=64)
    data: str
    strength: float = Field(default=1.8, ge=0.1, le=10.0)
    method: Literal["auto", "spritefusion", "luminance"] = "auto"


def _decode_image_bytes(data: str) -> bytes:
    b64 = data.split(",", 1)[1] if "," in data and data.lstrip().startswith("data:") else data
    try:
        return base64.b64decode(b64, validate=True)
    except (binascii.Error, ValueError) as e:
        raise HTTPException(400, "invalid base64 image data") from e


def _apply_color_grading(
    img: Image.Image,
    black_level: float,
    white_level: float,
    contrast: float,
    saturation: float,
    hue: float,
) -> Image.Image:
    """Apply levels -> contrast -> saturation/hue before quantization and normal generation."""
    arr = np.asarray(img.convert("RGB"), dtype=np.float32) / 255.0
    span = max(0.05, white_level - black_level)
    arr = np.clip((arr - black_level) / span, 0.0, 1.0)
    if abs(contrast - 1.0) > 1e-3:
        arr = np.clip((arr - 0.5) * contrast + 0.5, 0.0, 1.0)
    out = Image.fromarray((arr * 255.0 + 0.5).clip(0, 255).astype(np.uint8), mode="RGB")
    if abs(saturation - 1.0) > 1e-3:
        out = ImageEnhance.Color(out).enhance(saturation)
    if abs(hue) > 0.5:
        hsv = np.asarray(out.convert("HSV"), dtype=np.int16)
        hsv[:, :, 0] = (hsv[:, :, 0] + int(round(hue * 255.0 / 360.0))) % 256
        out = Image.fromarray(hsv.astype(np.uint8), mode="HSV").convert("RGB")
    return out


def _compute_normal_bytes(img: Image.Image, strength: float, method: Literal["auto", "spritefusion", "luminance"]) -> tuple[bytes, str]:
    rgba = img.convert("RGBA")
    buf = io.BytesIO()
    rgba.save(buf, format="PNG")
    png_bytes = buf.getvalue()

    if method in ("auto", "spritefusion") and spritenormals.available():
        nrm = spritenormals.normal_map(png_bytes, cell=rgba.size, strength=strength)
        if nrm is not None:
            return nrm, "spritefusion"
    if method == "spritefusion" and not spritenormals.available():
        raise HTTPException(503, "spritefusion-sprite-normals binary is not available")

    arr = np.asarray(rgba.convert("RGB"), dtype=np.float32) / 255.0
    lum = 0.299 * arr[:, :, 0] + 0.587 * arr[:, :, 1] + 0.114 * arr[:, :, 2]
    dx = (np.roll(lum, -1, axis=1) - np.roll(lum, 1, axis=1)) * 0.5
    dy = (np.roll(lum, -1, axis=0) - np.roll(lum, 1, axis=0)) * 0.5
    nx = -dx * strength
    ny = dy * strength
    nz = np.ones_like(lum)
    norm = np.sqrt(nx * nx + ny * ny + nz * nz)
    nx /= norm
    ny /= norm
    nz /= norm
    nmap = np.stack([(nx * 0.5 + 0.5) * 255, (ny * 0.5 + 0.5) * 255, (nz * 0.5 + 0.5) * 255], axis=-1).clip(0, 255).astype(np.uint8)
    out_buf = io.BytesIO()
    Image.fromarray(nmap, mode="RGB").save(out_buf, format="PNG")
    return out_buf.getvalue(), "luminance"


class ExportTextureRequest(BaseModel):
    name: str = Field(min_length=1, max_length=64)
    directory: str = Field(default="textures", min_length=1, max_length=64)


class ClassifyTextureRequest(BaseModel):
    data: str | None = None
    tid: str | None = None


_CLASSIFY_SCHEMA = {
    "type": "object",
    "additionalProperties": False,
    "required": ["category_en", "category_zh", "candidates"],
    "properties": {
        "category_en": {"type": "string"},
        "category_zh": {"type": "string"},
        "candidates": {
            "type": "array",
            "minItems": 2,
            "maxItems": 4,
            "items": {
                "type": "object",
                "additionalProperties": False,
                "required": ["name_en", "label_zh"],
                "properties": {
                    "name_en": {"type": "string"},
                    "label_zh": {"type": "string"},
                },
            },
        },
    },
}


@router.get("/api/projects/{pid}/tools/textures")
def list_project_textures(pid: str):
    root = _textures_root(pid)
    items = []
    for d in sorted(root.iterdir(), key=lambda p: p.stat().st_mtime, reverse=True):
        if d.is_dir() and ((d / "albedo.png").is_file() or (d / "source.png").is_file()):
            items.append(_read_meta(d))
    targets = [
        {"id": t["id"], "label": t["label"], "path": t["path"]}
        for t in _resolve_export_directories(pid)
    ]
    return {
        "items": items,
        "export_directories": targets,
        "spritefusion_available": spritenormals.available(),
    }


def _ask_codex_classify(prompt: str, img_path: Path) -> dict:
    return codex.ask_json("tools.texture_classify", prompt, _CLASSIFY_SCHEMA, timeout=120, image=img_path)


@router.post("/api/projects/{pid}/tools/textures/classify")
def classify_texture(pid: str, body: ClassifyTextureRequest):
    prompt = prompts_agent.TEXTURE_CLASSIFY

    if body.data:
        raw = _decode_image_bytes(body.data)
        with tempfile.TemporaryDirectory() as tmp:
            img_path = Path(tmp) / "classify_input.png"
            with Image.open(io.BytesIO(raw)) as im:
                im.convert("RGB").save(img_path, format="PNG")
            res = _call(_ask_codex_classify, prompt, img_path)
    elif body.tid:
        d = _tex_dir(pid, body.tid)
        img_path = d / "albedo.png" if (d / "albedo.png").is_file() else d / "source.png"
        res = _call(_ask_codex_classify, prompt, img_path)
    else:
        raise HTTPException(400, "provide either image data or tid")

    for c in res.get("candidates", []):
        c["name_en"] = _slugify(c.get("name_en") or "custom_texture")
    return res


def _new_texture_dir(pid: str, name: str) -> Path:
    root = _textures_root(pid)
    slug = _slugify(name)
    index = 1
    while True:
        path = root / (slug if index == 1 else f"{slug}_{index}")
        try:
            path.mkdir()
            return path
        except FileExistsError:
            index += 1


@router.post("/api/projects/{pid}/tools/textures/source")
def import_texture_source(pid: str, body: PixelizeRequest):
    return pixelize_texture(pid, body)


@router.patch("/api/projects/{pid}/tools/textures/{tid}/settings")
def save_texture_settings(pid: str, tid: str, body: TextureSettings):
    folder = _tex_dir(pid, tid)
    return _process_texture(folder, None, body)


@router.post("/api/projects/{pid}/tools/textures/pixelize")
def pixelize_texture(pid: str, body: PixelizeRequest):
    raw = _decode_image_bytes(body.data)

    try:
        src_img = Image.open(io.BytesIO(raw)).convert("RGB")
    except Exception as e:
        raise HTTPException(400, f"cannot decode image: {e}") from e

    return store_texture(pid, src_img, body, body.texture_id)


def store_texture(pid: str, src_img: Image.Image, body: TextureSettings, texture_id: str | None = None, *,
                  family: str | None = None) -> dict:
    out_dir = _tex_dir(pid, texture_id) if texture_id else _new_texture_dir(pid, body.name)
    with _TEXTURE_LOCK:
        result = _process_texture(out_dir, src_img, body, force=True)
        src_img.save(out_dir / "source.png", format="PNG")
        if family:
            result["ground_family"] = family
            _write_meta(out_dir, result)
        return result


def _scale_texture(image: Image.Image, scale: float) -> Image.Image:
    """Zoom around the centre; repeat outside the source, keeping the canvas size."""
    if scale == 1:
        return image.copy()
    width, height = image.size
    xs = np.floor((np.arange(width) + 0.5 - width / 2) / scale + width / 2).astype(int) % width
    ys = np.floor((np.arange(height) + 0.5 - height / 2) / scale + height / 2).astype(int) % height
    return Image.fromarray(np.asarray(image)[ys[:, None], xs[None, :]])


def pixel_base_image(src_img: Image.Image, body: TextureSettings) -> Image.Image:
    arr_hi = np.asarray(src_img, dtype=np.float32)

    if body.seamless_edge > 0.001:
        h_hi, w_hi, _ = arr_hi.shape
        pad = max(1, int(min(w_hi, h_hi) * body.seamless_edge))
        wx = np.ones(w_hi, dtype=np.float32)
        wy = np.ones(h_hi, dtype=np.float32)
        ramp = np.linspace(0.5, 1.0, pad, dtype=np.float32)
        wx[:pad] = ramp
        wx[-pad:] = ramp[::-1]
        wy[:pad] = ramp
        wy[-pad:] = ramp[::-1]
        mask = np.outer(wy, wx)[..., None]
        shifted = np.roll(np.roll(arr_hi, w_hi // 2, axis=1), h_hi // 2, axis=0)
        arr_hi = np.clip(arr_hi * mask + shifted * (1.0 - mask), 0, 255).astype(np.uint8)
        work_img = Image.fromarray(arr_hi, mode="RGB")
    else:
        work_img = src_img

    sz = body.target_size
    small = work_img.resize((sz, sz), Image.Resampling.BOX)

    if body.palette_colors >= 2:
        pixel_base = small.quantize(colors=body.palette_colors, method=Image.Quantize.MEDIANCUT).convert("RGB")
    else:
        pixel_base = small
    return pixel_base


def _process_texture(out_dir: Path, src_img: Image.Image | None, body: TextureSettings, *, force: bool = False) -> dict:
    with _TEXTURE_LOCK:
        previous = _read_meta(out_dir)
        render_settings = body.model_dump(exclude={"name", "canvas_view", "data", "texture_id", "generate_normal"})
        old_settings = previous.get("render_settings") or {}
        scale_changed = old_settings.get("content_scale", 1.0) != body.content_scale
        def changed(keys: tuple[str, ...]) -> bool:
            return any(old_settings.get(key) != render_settings[key] for key in keys)
        pixel_dirty = force or not (out_dir / "pixel_base.png").is_file() or changed(("target_size", "palette_colors", "seamless_edge"))
        grade_dirty = pixel_dirty or scale_changed or not (out_dir / "albedo.png").is_file() or changed(("contrast", "black_level", "white_level", "saturation", "hue"))
        normal_base = out_dir / "normal_base.png"
        if (not force and not normal_base.is_file() and (out_dir / "normal.png").is_file()
                and previous.get("normal_source") == "original" and old_settings.get("content_scale", 1.0) == 1.0):
            shutil.copy2(out_dir / "normal.png", normal_base)
        normal_dirty = (force or not normal_base.is_file() or previous.get("normal_source") != "original"
                        or changed(("target_size", "normal_strength", "normal_method")))
        normal_output_dirty = normal_dirty or scale_changed or not (out_dir / "normal.png").is_file()
        if src_img is None and (pixel_dirty or normal_dirty):
            with Image.open(out_dir / "source.png") as image:
                src_img = image.convert("RGB")
        src_w, src_h = src_img.size if src_img else previous["source_size"]
        if pixel_dirty:
            assert src_img is not None
            pixel_base = pixel_base_image(src_img, body)
            pixel_base.save(out_dir / "pixel_base.png", format="PNG")
        if grade_dirty:
            with Image.open(out_dir / "pixel_base.png") as image:
                albedo_img = _apply_color_grading(image.convert("RGB"), body.black_level, body.white_level, body.contrast, body.saturation, body.hue)
            _scale_texture(albedo_img, body.content_scale).save(out_dir / "albedo.png", format="PNG")
        used_method = previous.get("normal_engine")
        if normal_dirty:
            assert src_img is not None
            # Surface relief follows the original image, independently of the colour grade/palette.
            normal_source = src_img.resize((body.target_size, body.target_size), Image.Resampling.BOX)
            nrm_bytes, used_method = _compute_normal_bytes(normal_source, body.normal_strength, body.normal_method)
            normal_base.write_bytes(nrm_bytes)
        if normal_output_dirty:
            with Image.open(normal_base) as image:
                _scale_texture(image, body.content_scale).save(out_dir / "normal.png", format="PNG")
        revision = str(time.time_ns())

        meta = {
            **previous,
            "id": out_dir.name,
            "name": body.name.strip(),
            "target_size": body.target_size,
            "content_scale": body.content_scale,
            "palette_colors": body.palette_colors,
            "contrast": body.contrast,
            "black_level": body.black_level,
            "white_level": body.white_level,
            "saturation": body.saturation,
            "hue": body.hue,
            "seamless_edge": body.seamless_edge,
            "normal_strength": body.normal_strength,
            "normal_method": body.normal_method,
            "normal_engine": used_method,
            "has_albedo": True,
            "canvas_view": body.canvas_view,
            "has_normal": True,
            "render_settings": render_settings,
            "revision": revision if grade_dirty or normal_output_dirty else previous.get("revision"),
            "pixel_revision": revision if pixel_dirty else previous.get("pixel_revision"),
            "albedo_revision": revision if grade_dirty else previous.get("albedo_revision"),
            "normal_base_revision": revision if normal_dirty else previous.get("normal_base_revision") or str(normal_base.stat().st_mtime_ns),
            "normal_revision": revision if normal_output_dirty else previous.get("normal_revision"),
            "normal_source": "original",
            "source_size": [src_w, src_h],
            "created_at": previous.get("created_at") or datetime.now(timezone.utc).isoformat(),
            "exported_to": previous.get("exported_to"),
            "exported_at": previous.get("exported_at"),
        }
        _write_meta(out_dir, meta)
        return meta


@router.post("/api/projects/{pid}/tools/textures/{tid}/normal")
def regenerate_texture_normal(pid: str, tid: str, body: GenerateNormalRequest):
    meta = _read_meta(_tex_dir(pid, tid))
    settings = TextureSettings(**{**meta, "normal_strength": body.strength, "normal_method": body.method})
    return save_texture_settings(pid, tid, settings)


@router.post("/api/projects/{pid}/tools/textures/generate-normal")
def generate_standalone_normal(pid: str, body: StandaloneNormalRequest):
    raw = _decode_image_bytes(body.data)
    try:
        src_img = Image.open(io.BytesIO(raw)).convert("RGBA")
    except Exception as e:
        raise HTTPException(400, f"cannot decode image: {e}") from e

    w, h = src_img.size
    nrm_bytes, used_method = _compute_normal_bytes(src_img, body.strength, body.method)

    out_dir = _new_texture_dir(pid, body.name)
    tid = out_dir.name
    src_img.save(out_dir / "source.png", format="PNG")
    src_img.save(out_dir / "albedo.png", format="PNG")
    (out_dir / "normal.png").write_bytes(nrm_bytes)

    meta = {
        "id": tid,
        "name": body.name.strip(),
        "target_size": w,
        "palette_colors": 0,
        "contrast": 1.0,
        "seamless_edge": 0.0,
        "normal_strength": body.strength,
        "normal_method": used_method,
        "has_normal": True,
        "source_size": [w, h],
        "created_at": datetime.now(timezone.utc).isoformat(),
        "exported_to": None,
        "exported_at": None,
    }
    _write_meta(out_dir, meta)
    return meta


@router.get("/api/projects/{pid}/tools/textures/{tid}/file/{kind}")
def get_texture_file(pid: str, tid: str, kind: Literal["albedo", "normal", "source", "pixel_base", "normal_base"]):
    d = _tex_dir(pid, tid)
    path = d / f"{kind}.png"
    if kind in ("pixel_base", "normal_base") and not path.is_file():
        meta = _read_meta(d)
        settings = TextureSettings(**{**meta, "normal_method": meta.get("normal_method") or "luminance"})
        _process_texture(d, None, settings)
    if not path.is_file():
        raise HTTPException(404, f"{kind}.png not found")
    return FileResponse(path, media_type="image/png", headers={"Cache-Control": "no-store"})


@router.post("/api/projects/{pid}/tools/textures/{tid}/export")
def export_texture(pid: str, tid: str, body: ExportTextureRequest):
    with _TEXTURE_LOCK:
        source = _tex_dir(pid, tid)
        meta = _read_meta(source)
        _process_texture(source, None, TextureSettings(**{**meta, "name": body.name}))
        directories = {d["id"]: d for d in _resolve_export_directories(pid)}
        if body.directory not in directories:
            raise HTTPException(400, "请选择有效的导出目录")
        if not all((source / f"{kind}.png").is_file() for kind in ("albedo", "normal")):
            raise HTTPException(400, "请先生成颜色贴图和法线贴图")
        if meta.get("ground_family"):
            with Image.open(source / "albedo.png") as tile:
                _call(check_tile, tile, meta["ground_family"])
        name = body.name.strip()
        if not name:
            raise HTTPException(400, "请填写资产名称")
        filename = _slugify(name)
        destination = directories[body.directory]["full_path"]
        destination.mkdir(parents=True, exist_ok=True)
        # Every export is a separate asset folder; existing assets are never replaced.
        index = 1
        while True:
            folder = destination / (filename if index == 1 else f"{filename}_{index}")
            try:
                folder.mkdir()
                break
            except FileExistsError:
                index += 1
        written = []
        for kind, suffix in (("albedo", "d"), ("normal", "n")):
            path = source / f"{kind}.png"
            if path.is_file():
                target = folder / f"{filename}_{suffix}.png"
                shutil.copy2(path, target)
                written.append(target.relative_to(wb(pid).p.root).as_posix())
        meta = _read_meta(source)
        meta["name"] = name
        meta["exported_to"] = folder.relative_to(wb(pid).p.root).as_posix()
        meta["exported_at"] = datetime.now(timezone.utc).isoformat()
        _write_meta(source, meta)
        return {"ok": True, "written": written, "directory": meta["exported_to"], "item": meta}


@router.delete("/api/projects/{pid}/tools/textures/{tid}")
def delete_project_texture(pid: str, tid: str):
    d = _tex_dir(pid, tid)
    meta = _read_meta(d)
    wb(pid).trash.discard("texture", f"贴图 {meta.get('name', tid)}", paths=[d])
    return {"ok": True}
