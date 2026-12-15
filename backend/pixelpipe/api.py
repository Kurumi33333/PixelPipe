"""HTTP API for the workbench front-end. Local only (bind to 127.0.0.1).

Every route is scoped to a project: /api/projects/{pid}/... (handbook §18).
Run: uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
"""
from __future__ import annotations

import asyncio
from contextlib import asynccontextmanager, suppress

from fastapi import FastAPI
from fastapi.middleware.cors import CORSMiddleware

from . import (
    api_atlas,
    api_candidates,
    api_character,
    api_character_collection,
    api_character_edits,
    api_draws,
    api_effects,
    api_library,
    api_projects,
    api_roster,
    api_sheets,
    api_gridroom,
    api_tools,
    api_texture_generation,
    api_trash,
    api_world,
    effects,
)
from .wb_batch import resume_batch_projects
from .workbench import get_workbench


async def _refresh_effect_catalog() -> None:
    while True:
        await asyncio.to_thread(effects.check_upstream)
        await asyncio.sleep(60 * 60)


@asynccontextmanager
async def lifespan(_app: FastAPI):
    resume_batch_projects(get_workbench)
    refresh = asyncio.create_task(_refresh_effect_catalog())
    try:
        yield
    finally:
        refresh.cancel()
        with suppress(asyncio.CancelledError):
            await refresh


app = FastAPI(title="PixelPipe", version="0.1.0", lifespan=lifespan)
app.add_middleware(CORSMiddleware, allow_origins=["http://localhost:5173", "http://127.0.0.1:5173"],
                   allow_methods=["*"], allow_headers=["*"])
app.include_router(api_effects.router)
app.include_router(api_atlas.router)
app.include_router(api_trash.router)   # the recycle bin (§576): the single place deleted work can be seen, restored or emptied
app.include_router(api_character.router)   # the character card's routes (§436) come first: the overview list reads its `archived` flag
app.include_router(api_projects.router)
app.include_router(api_character_collection.router)
app.include_router(api_world.router)
app.include_router(api_roster.router)
app.include_router(api_character_edits.router)
app.include_router(api_sheets.router)
app.include_router(api_draws.router)
app.include_router(api_candidates.router)
app.include_router(api_library.router)
app.include_router(api_tools.router)
app.include_router(api_texture_generation.router)
app.include_router(api_gridroom.router)
