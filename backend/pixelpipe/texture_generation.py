"""Project-local texture drafts. Only approved sources enter the tools library."""
from __future__ import annotations

import io
import json
import threading
import time
import uuid
from pathlib import Path

from PIL import Image

from . import codex, videojob
from .config import REPO_ROOT
from .flow_image_options import FlowImageOptions
from .prompts import texture_prompt
from .texture_style import approved_reference, check_tile
from .wb_flow_image import run_images

GROUND = REPO_ROOT / "game/Assets/Resources/EchoGround"
FAMILIES = {
    "grass": ("林地草皮", "grass", "soil_earthy_mottled"),
    "soil": ("斑驳泥土", "soil_earthy_mottled", "grass"),
    "moss": ("苔藓", "moss", "grass"),
    "rock": ("岩石", "boulder", "cliff"),
    "stone": ("石砖", "rustic_moss_brick", "steps_flagstone"),
}
LOCK = threading.RLock()
SESSION = uuid.uuid4().hex


def reference_png(key: str) -> bytes:
    # EchoGround alpha can store material data. Feed the visible albedo only.
    path = GROUND / f"{key}_d.png"
    approved_reference(path)
    with Image.open(path) as image:
        buffer = io.BytesIO()
        image.convert("RGB").save(buffer, format="PNG")
        return buffer.getvalue()


def directory(project, job_id: int) -> Path:
    return project.runs_dir / "textures" / str(job_id)


def save(folder: Path, job: dict) -> None:
    with LOCK:
        tmp = folder / "job.tmp"
        tmp.write_text(json.dumps(job, ensure_ascii=False), encoding="utf8")
        tmp.replace(folder / "job.json")


def read(folder: Path) -> dict:
    with LOCK:
        job = json.loads((folder / "job.json").read_text(encoding="utf8"))
        if job["status"] in ("queued", "running") and job["session"] != SESSION:
            job.update(status="failed", error="服务重启，生成已中断。请重新生成。")
            save(folder, job)
        return job


def create(workbench, request) -> dict:
    with LOCK:
        project = workbench.p
        job_id = time.time_ns() // 1000
        folder = directory(project, job_id)
        folder.mkdir(parents=True)
        job = dict(request.model_dump(), id=job_id, session=SESSION, status="queued")
        save(folder, job)
        workbench._enqueue_jobs("texture", [job_id], video=request.engine == "flow")
        return job


def run_texture(project, job_id: int) -> None:
    from .api_tools import TextureSettings, pixel_base_image

    folder = directory(project, job_id)
    job = read(folder)
    if job["status"] != "queued":
        return
    job.update(status="running")
    save(folder, job)
    try:
        family, first, second = FAMILIES[job["family"]]
        refs = []
        for key in (first, second):
            ref = folder / f"{key}_d.png"
            ref.write_bytes(reference_png(key))
            refs.append(ref)
        prompt = texture_prompt(family, job["detail"])
        if job["engine"] == "flow":
            path = folder / "prompt.md"
            path.write_text(prompt, encoding="utf8")
            videojob.run_flow_images(refs, path, folder / "raw_1.png", lambda *_: None,
                                     count=1, square=True, options=FlowImageOptions(),
                                     confirmed_cooldown_until=job.get("confirmed_until"))
        else:
            codex.draw("image.texture", "Use image generation once. Do not run commands.\n" + prompt,
                       refs, folder, project.gen["timeout_s"])
        images = run_images(folder)
        if not images:
            raise ValueError("生图引擎没有返回贴图，请检查引擎状态。")
        with Image.open(images[0]) as image:
            if image.width != image.height:
                raise ValueError(f"原图为 {image.width}×{image.height}，需要正方形贴图，请重新生成。")
            if image.convert("RGBA").getchannel("A").getextrema()[0] < 255:
                raise ValueError("地表贴图不能带透明区域，请重新生成。")
            preview = pixel_base_image(image.convert("RGB"), TextureSettings(name=job["name"]))
            job["style"] = check_tile(preview, job["family"])
            preview.save(folder / "preview.png")
        job.update(status="review", source=images[0].name)
    except Exception as exc:
        job.update(status="failed", error=str(exc)[:500])
    save(folder, job)
