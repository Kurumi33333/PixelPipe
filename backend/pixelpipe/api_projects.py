"""Project selection, workflow and service status."""
from __future__ import annotations

import os
from typing import Literal

from fastapi import APIRouter, HTTPException
from pydantic import BaseModel

from . import config, fakegen, flow_image_options, flow_video_account, generation, schemas
from .api_support import _job_call, wb
from .workbench import REJECT_TAGS, WORKERS, queue_size, running_size

router = APIRouter()


# --- global ---------------------------------------------------------------------------
@router.get("/api/status")
def status():
    # generation: which image source the draw button uses ("codex" = real, spends quota)
    gen = "fake" if fakegen.enabled() else "disabled" if os.environ.get("PIXELPIPE_DISABLE_GENERATION") else "codex"
    from . import codex, flowpoints, videojob

    account = flow_video_account.get() if videojob.REAL else None

    return {"queue": queue_size(), "running": running_size(), "workers": WORKERS, "quota": generation.quota_snapshot(), "reject_tags": REJECT_TAGS, "generation": gen,
            "weekly_limit_pct": generation.weekly_limit_pct(),
            "flow": flowpoints.snapshot(flow_video_account.balance_key(account)), "flow_video_account": account,
            "flow_image_catalog": flow_image_options.load_catalog().model_dump()}


@router.post("/api/flow/refresh")
def flow_refresh():
    """Reads the Flow points balance now (a tab of the Flow server)."""
    from . import flowpoints

    try:
        flowpoints.refresh()
    except (RuntimeError, OSError) as e:
        raise HTTPException(502, str(e)) from e
    return flowpoints.snapshot()


@router.post("/api/flow/image-models/sync", response_model=flow_image_options.FlowImageCatalog)
def sync_flow_image_models():
    """Sync available Flow image models and thinking support from the live Flow page."""
    from . import videojob

    if not videojob.REAL:
        raise HTTPException(409, "模型自动同步适用于 Patchright 模式。")
    try:
        catalog = videojob.sync_flow_image_models()
    except videojob.FlowFailed as e:
        raise HTTPException(409, str(e)) from e
    except OSError as e:
        raise HTTPException(502, str(e)) from e
    return flow_image_options.FlowImageCatalog(**catalog)


class FlowVideoAccount(BaseModel):
    active: Literal["primary", "browser"]
    account: str | None
    project: str | None


class ChooseFlowVideoAccount(BaseModel):
    active: Literal["primary", "browser"]


@router.put("/api/flow/video-account")
def save_flow_video_account(body: ChooseFlowVideoAccount) -> FlowVideoAccount:
    from . import videojob

    if not videojob.REAL:
        raise HTTPException(409, "视频账号切换适用于 Patchright 模式。")
    try:
        selection = videojob.selected_flow_account() if body.active == "browser" else None
        return FlowVideoAccount(**flow_video_account.save(selection))
    except videojob.FlowFailed as e:
        raise HTTPException(409, str(e)) from e
    except ValueError as e:
        raise HTTPException(400, str(e)) from e


class FlowVideoLogin(BaseModel):
    account: Literal["browser"]


@router.post("/api/flow/video-account/login")
def open_flow_video_login(body: FlowVideoLogin) -> dict[str, bool]:
    from . import videojob

    if not videojob.REAL:
        raise HTTPException(409, "视频账号切换适用于 Patchright 模式。")
    try:
        videojob.open_flow_account_window()
    except videojob.FlowFailed as e:
        raise HTTPException(409, str(e)) from e
    except OSError as e:
        raise HTTPException(502, "无法打开 Chrome 登录窗口。") from e
    return {"opened": True}


class NewProject(BaseModel):
    id: str
    name: str
    description: str = ""


@router.get("/api/projects")
def projects():
    return config.list_projects()


@router.post("/api/projects")
def create_project(body: NewProject):
    try:
        p = config.create_project(body.id, body.name, body.description)
    except FileExistsError as e:
        raise HTTPException(409, str(e)) from e
    return {"id": p.id}


@router.get("/api/projects/{pid}")
def project(pid: str):
    return wb(pid).p.cfg


@router.get("/api/look-params", response_model=list[schemas.LookParam])
def look_params():
    """The look parameters a design-sheet draw can lock (handbook §59.32): the UI shows each as a row of chips."""
    from .prompts import LOOK_PARAMS, LOOK_UI_HIDDEN

    return [{"key": k, "label": label, "options": [n for n, _ in opts]} for k, label, opts in LOOK_PARAMS if k not in LOOK_UI_HIDDEN]


@router.get("/api/projects/{pid}/workflow", response_model=schemas.Workflow)
def workflow(pid: str):
    """The whole pipeline as a graph: one node per stage with progress, state and a hint for the user's next step."""
    return wb(pid).workflow_status()


class BatchProductionItem(BaseModel):
    id: str
    name: str
    character_id: str | None
    error: str | None


class BatchProductionStatus(BaseModel):
    total: int
    working: int
    done: int
    review: list[BatchProductionItem]
    errors: list[BatchProductionItem]


@router.get("/api/projects/{pid}/batch-production", response_model=BatchProductionStatus)
def batch_production_status(pid: str):
    return wb(pid).batch_production_status()


@router.post("/api/projects/{pid}/batch-production", response_model=BatchProductionStatus)
def start_batch_production(pid: str):
    return _job_call(wb(pid).start_batch_production)
