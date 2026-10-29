"""HTTP API for the workbench front-end. Local only (bind to 127.0.0.1).

Every route is scoped to a project: /api/projects/{pid}/... (handbook §18).
Run: uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
"""
from __future__ import annotations

import os
from pathlib import Path

from fastapi import FastAPI, HTTPException
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import FileResponse, Response
from pydantic import BaseModel

from . import config, fakegen, generation, schemas
from .workbench import REJECT_TAGS, WORKERS, get_workbench, queue_size, running_size

app = FastAPI(title="PixelPipe", version="0.1.0")
app.add_middleware(CORSMiddleware, allow_origins=["http://localhost:5173", "http://127.0.0.1:5173"],
                   allow_methods=["*"], allow_headers=["*"])


def wb(pid: str):
    try:
        return get_workbench(pid)
    except FileNotFoundError as e:
        raise HTTPException(404, str(e)) from e


def _call(fn, *args):
    try:
        return fn(*args)
    except KeyError as e:
        raise HTTPException(404, str(e)) from e
    except generation.QuotaExceeded as e:
        raise HTTPException(409, str(e)) from e
    except (ValueError, OSError) as e:
        raise HTTPException(400, str(e)) from e


# --- global ---------------------------------------------------------------------------
@app.get("/api/status")
def status():
    # generation: which image source the draw button uses ("codex" = real, spends quota)
    gen = "fake" if fakegen.enabled() else "disabled" if os.environ.get("PIXELPIPE_DISABLE_GENERATION") else "codex"
    from . import flowpoints, nanobanana

    return {"queue": queue_size(), "running": running_size(), "workers": WORKERS, "quota": generation.quota_snapshot(), "reject_tags": REJECT_TAGS, "generation": gen,
            "weekly_limit_pct": generation.weekly_limit_pct(), "nanobanana": nanobanana.usage(), "flow": flowpoints.snapshot()}


@app.post("/api/flow/refresh")
def flow_refresh():
    """Reads the Flow points balance now (a short headless session; waits its turn behind a running video job)."""
    from . import flowpoints, videojob

    try:
        with videojob.flow_slot() as slot:
            flowpoints.refresh(slot=slot)
    except (RuntimeError, OSError) as e:
        raise HTTPException(502, str(e)) from e
    return flowpoints.snapshot()



class NewProject(BaseModel):
    id: str
    name: str
    description: str = ""


@app.get("/api/projects")
def projects():
    return config.list_projects()


@app.post("/api/projects")
def create_project(body: NewProject):
    try:
        p = config.create_project(body.id, body.name, body.description)
    except FileExistsError as e:
        raise HTTPException(409, str(e)) from e
    return {"id": p.id}


@app.get("/api/projects/{pid}")
def project(pid: str):
    return wb(pid).p.cfg


@app.get("/api/look-params", response_model=list[schemas.LookParam])
def look_params():
    """The look parameters a design-sheet draw can lock (handbook §59.32): the UI shows each as a row of chips."""
    from .prompts import LOOK_PARAMS

    return [{"key": k, "label": label, "options": [n for n, _ in opts]} for k, label, opts in LOOK_PARAMS]


@app.get("/api/projects/{pid}/workflow", response_model=schemas.Workflow)
def workflow(pid: str):
    """The whole pipeline as a graph: one node per stage with progress, state and a hint for the user's next step."""
    return wb(pid).workflow_status()


# --- characters & specs -------------------------------------------------------------------
@app.post("/api/projects/{pid}/characters/sync")
def sync_characters(pid: str):
    return _call(wb(pid).sync_characters)


@app.get("/api/projects/{pid}/characters")
def characters(pid: str):
    """Characters with template, bible status and asset-matrix progress."""
    return wb(pid).list_characters()


# --- asset templates, characters, matrix, review (§21) ---------------------------------------
@app.get("/api/projects/{pid}/templates")
def templates(pid: str):
    return wb(pid).templates()


class NewCharacter(BaseModel):
    id: str
    name: str
    template: str
    idea: str = ""


@app.post("/api/projects/{pid}/characters")
def create_character(pid: str, body: NewCharacter):
    return _call(wb(pid).build_reserved, body.id, body.name, body.template, body.idea)


class WorldBody(BaseModel):
    text: str


@app.get("/api/projects/{pid}/world", response_model=schemas.World)
def get_world(pid: str):
    return wb(pid).get_world()


@app.put("/api/projects/{pid}/world", response_model=schemas.World)
def put_world(pid: str, body: WorldBody):
    return wb(pid).set_world(body.text)


class WorldDocUpload(BaseModel):
    name: str
    data: str  # base64


@app.post("/api/projects/{pid}/world/docs", response_model=schemas.World)
def add_world_doc(pid: str, body: WorldDocUpload):
    import base64
    import binascii

    try:
        raw = base64.b64decode(body.data, validate=True)
    except (binascii.Error, ValueError) as e:
        raise HTTPException(400, "data is not valid base64") from e
    return _call(wb(pid).world_add_doc, body.name, raw)


@app.get("/api/projects/{pid}/world/docs/{name}/file")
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


@app.delete("/api/projects/{pid}/world/docs/{name}", response_model=schemas.World)
def delete_world_doc(pid: str, name: str):
    return _call(wb(pid).world_delete_doc, name)


@app.get("/api/projects/{pid}/roster", response_model=list[schemas.RosterEntry])
def get_roster(pid: str):
    return wb(pid).roster()


class RosterPlan(BaseModel):
    mode: str            # analyze / add / remove / adopt
    request: str = ""
    ids: list[str] = []


@app.post("/api/projects/{pid}/roster/plan", response_model=schemas.RosterProposal)
def plan_roster(pid: str, body: RosterPlan):
    """Agent proposes a roster change plus the matching update of the world's asset catalogue; nothing is written until it is applied."""
    try:
        return _call(wb(pid).roster_plan, body.mode, body.request, body.ids)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


@app.get("/api/projects/{pid}/roster/orphans", response_model=list[schemas.Orphan])
def roster_orphans(pid: str):
    """Built assets missing from the roster; a plan with mode "adopt" brings them in (reviewed like any proposal)."""
    return wb(pid).roster_orphans()


@app.get("/api/projects/{pid}/roster/proposals", response_model=list[schemas.RosterProposal])
def roster_proposals(pid: str):
    return wb(pid).roster_proposals()


@app.get("/api/projects/{pid}/roster/proposals/{prid}/docs/{name}")
def roster_proposal_doc(pid: str, prid: int, name: str, side: str = "after"):
    """A document the proposal rewrites, before or after the change, for the review preview. An html page gets the web app's
    /doc-marks.js, which marks the changed parts when the review dialog asks (the page is served on the isolated preview origin)."""
    text = _call(wb(pid).roster_proposal_doc, prid, name, side)
    ext = Path(name).suffix.lower()
    if ext in (".html", ".htm"):
        tag = '<script src="/doc-marks.js"></script>'
        i = text.lower().rfind("</body>")
        text = text[:i] + tag + text[i:] if i >= 0 else text + tag
        return Response(text, media_type="text/html; charset=utf-8", headers={"Content-Security-Policy": "sandbox allow-scripts allow-same-origin"})
    return Response(text, media_type=("text/markdown" if ext in (".md", ".markdown") else "text/plain") + "; charset=utf-8")


@app.post("/api/projects/{pid}/roster/proposals/{prid}/apply", response_model=schemas.RosterProposal)
def apply_roster_proposal(pid: str, prid: int):
    return _call(wb(pid).roster_apply, prid)


@app.post("/api/projects/{pid}/roster/proposals/{prid}/reject", response_model=schemas.RosterProposal)
def reject_roster_proposal(pid: str, prid: int):
    return _call(wb(pid).roster_reject, prid)


@app.post("/api/projects/{pid}/roster/proposals/{prid}/rollback", response_model=schemas.RosterProposal)
def rollback_roster_proposal(pid: str, prid: int):
    return _call(wb(pid).roster_rollback, prid)


@app.get("/api/projects/{pid}/roster/catalog", response_model=schemas.Catalog)
def roster_catalog(pid: str):
    return {"text": wb(pid)._catalog()}


class RosterEdit(BaseModel):
    fields: dict


@app.patch("/api/projects/{pid}/roster/{rid}", response_model=list[schemas.RosterEntry])
def patch_roster(pid: str, rid: str, body: RosterEdit):
    return _call(wb(pid).roster_update, rid, body.fields)


class RosterBuild(BaseModel):
    ids: list[str]
    confirm: bool = False


@app.post("/api/projects/{pid}/roster/build", response_model=schemas.BuildResult)
def build_roster(pid: str, body: RosterBuild):
    return _call(wb(pid).roster_build, body.ids, body.confirm)


class Roster(BaseModel):
    text: str


@app.post("/api/projects/{pid}/characters/split")
def split_roster(pid: str, body: Roster):
    """Agent turns one big setting document into per-character proposals (read-only)."""
    try:
        return _call(wb(pid).split_roster, body.text)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


class BatchCharacters(BaseModel):
    characters: list[dict]
    confirm: bool = False


@app.post("/api/projects/{pid}/characters/batch")
def create_characters(pid: str, body: BatchCharacters):
    return _call(wb(pid).create_characters, body.characters, body.confirm)


@app.get("/api/projects/{pid}/characters/{cid}")
def character(pid: str, cid: str):
    return _call(wb(pid).character_detail, cid)


class Bible(BaseModel):
    fields: dict = {}
    confirm: bool = False


@app.put("/api/projects/{pid}/characters/{cid}/bible")
def update_bible(pid: str, cid: str, body: Bible):
    return _call(wb(pid).update_bible, cid, body.fields, body.confirm)


@app.get("/api/projects/{pid}/characters/{cid}/sheet-prompt")
def sheet_prompt(pid: str, cid: str):
    return _call(wb(pid).preview_sheet_prompt, cid)


class PromptBookEntry(BaseModel):
    key: str
    group: str
    label: str


class PromptSegment(BaseModel):
    key: str
    title: str
    en: str
    zh: str
    source: str


class PromptRef(BaseModel):
    path: str | None
    role: str
    missing: str | None


class PromptPreview(BaseModel):
    key: str
    segments: list[PromptSegment]
    prompt: str
    refs: list[PromptRef]
    note: str


@app.get("/api/projects/{pid}/characters/{cid}/prompt-book", response_model=list[PromptBookEntry])
def prompt_book(pid: str, cid: str):
    """Every prompt this character's draws can send (§136)."""
    return _call(wb(pid).prompt_book, cid)


@app.get("/api/projects/{pid}/characters/{cid}/prompt-book/{key}", response_model=PromptPreview)
def prompt_book_entry(pid: str, cid: str, key: str, no_guide: bool = False):
    """One prompt of the book: parts in English and Chinese, and the pictures attached, in order."""
    return _call(wb(pid).prompt_preview, cid, key, no_guide)


@app.get("/api/projects/{pid}/prompt-book/file")
def prompt_book_file(pid: str, path: str):
    """A picture the prompt book shows, only from inside the project."""
    return FileResponse(_call(wb(pid).prompt_book_file, path), headers={"Cache-Control": "no-store"})


class Sheets(BaseModel):
    n: int = 2
    engine: str = "codex"


@app.post("/api/projects/{pid}/characters/{cid}/sheets")
def draw_sheets(pid: str, cid: str, body: Sheets):
    if not 1 <= body.n <= 8:
        raise HTTPException(400, "n must be between 1 and 8")
    return {"sheets": _call(wb(pid).draw_sheets, cid, body.n, body.engine)}


class SheetVariants(BaseModel):
    n: int = 2
    reroll: list[str] = []
    engine: str = "codex"


@app.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/variants")
def draw_sheet_variants(pid: str, cid: str, sid: int, body: SheetVariants):
    if not 1 <= body.n <= 8:
        raise HTTPException(400, "n must be between 1 and 8")
    return {"sheets": _call(wb(pid).draw_sheet_variants, cid, sid, body.n, body.reroll, body.engine)}


class SheetEdits(BaseModel):
    change: str
    n: int = 2
    engine: str = "codex"


@app.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/edits")
def draw_sheet_edits(pid: str, cid: str, sid: int, body: SheetEdits):
    if not 1 <= body.n <= 4:
        raise HTTPException(400, "n must be between 1 and 4")
    return {"sheets": _call(wb(pid).draw_sheet_edits, cid, sid, body.change, body.n, body.engine)}


class SheetImport(BaseModel):
    path: str
    approve: bool = True


@app.post("/api/projects/{pid}/characters/{cid}/sheets/import")
def import_sheet(pid: str, cid: str, body: SheetImport):
    return _call(wb(pid).import_sheet, cid, Path(body.path), body.approve)


@app.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/approve")
def approve_sheet(pid: str, cid: str, sid: int):
    return _call(wb(pid).approve_sheet, cid, sid)


@app.delete("/api/projects/{pid}/characters/{cid}/sheets/{sid}")
def delete_sheet(pid: str, cid: str, sid: int):
    return _call(wb(pid).delete_sheet, cid, sid)


class Purge(BaseModel):
    scope: str   # sheets / views / motions


@app.post("/api/projects/{pid}/characters/{cid}/purge-rejected")
def purge_rejected(pid: str, cid: str, body: Purge):
    return _call(wb(pid).purge_rejected, cid, body.scope)


@app.delete("/api/projects/{pid}/candidates/{cid}")
def delete_candidate(pid: str, cid: int):
    return _call(wb(pid).delete_candidate, cid)


@app.post("/api/projects/{pid}/characters/{cid}/sheets/{sid}/reject")
def reject_sheet(pid: str, cid: str, sid: int):
    return _call(wb(pid).reject_sheet, cid, sid)


@app.get("/api/projects/{pid}/sheets/{sid}/image")
def sheet_image(pid: str, sid: int):
    s = _call(wb(pid).sheet, sid)
    if not s["raw_path"] or not Path(s["raw_path"]).is_file():
        raise HTTPException(404, "no image")
    return FileResponse(s["raw_path"], headers={"Cache-Control": "no-store"})


class Anchor(BaseModel):
    candidate_id: int


@app.post("/api/projects/{pid}/characters/{cid}/anchor")
def set_anchor(pid: str, cid: str, body: Anchor):
    return _call(wb(pid).set_anchor, cid, body.candidate_id)


@app.get("/api/projects/{pid}/review")
def review(pid: str):
    return wb(pid).review_queue()


class NewSpec(BaseModel):
    character_id: str
    clip: str
    direction: str


@app.get("/api/projects/{pid}/specs")
def specs(pid: str):
    return wb(pid).list_specs()


@app.post("/api/projects/{pid}/specs")
def create_spec(pid: str, body: NewSpec):
    return _call(wb(pid).create_spec, body.character_id, body.clip, body.direction)


@app.get("/api/projects/{pid}/specs/{sid}")
def spec(pid: str, sid: int):
    return _call(wb(pid).spec, sid)


class Draw(BaseModel):
    n: int = 4
    engine: str = "codex"   # codex / nanobanana
    no_guide: bool = False   # a simple motion: no pose-guide image and no pose line in the prompt


@app.get("/api/projects/{pid}/specs/{sid}/pose-guide")
def pose_guide(pid: str, sid: int):
    f = _call(wb(pid).pose_guide_file, sid)
    if f is None:
        raise HTTPException(404, "this clip has no pose guide")
    return FileResponse(f, headers={"Cache-Control": "no-cache"})   # a redrawn guide keeps its URL: the browser revalidates every time


@app.post("/api/projects/{pid}/specs/{sid}/draw")
def draw(pid: str, sid: int, body: Draw):
    if not 1 <= body.n <= 16:
        raise HTTPException(400, "n must be between 1 and 16")
    return {"generations": _call(wb(pid).draw, sid, body.n, body.engine, body.no_guide)}


class DrawVideo(BaseModel):
    n: int = 1
    ref_video: str | None = None   # title of the motion reference video in the Flow project (default none: videojob.DEFAULT_REF)


@app.post("/api/projects/{pid}/specs/{sid}/draw-video")
def draw_video(pid: str, sid: int, body: DrawVideo):
    """The video route (§116): each job makes a walk video in Flow and turns it into a candidate; it costs Flow points."""
    if not 1 <= body.n <= 4:
        raise HTTPException(400, "n must be between 1 and 4")
    return {"generations": _call(wb(pid).draw_video, sid, body.n, body.ref_video)}


class CandidateEdits(BaseModel):
    change: str
    n: int = 2
    engine: str = "codex"


@app.post("/api/projects/{pid}/candidates/{cid}/edits")
def draw_candidate_edits(pid: str, cid: int, body: CandidateEdits):
    """One change to one picture (a view cut or a motion sheet); the picture is the reference."""
    if not 1 <= body.n <= 16:
        raise HTTPException(400, "n must be between 1 and 16")
    return {"generations": _call(wb(pid).draw_candidate_edits, cid, body.change, body.n, body.engine)}


class RedrawRow(BaseModel):
    row: int
    n: int = 1
    engine: str = "codex"


@app.post("/api/projects/{pid}/candidates/{cid}/redraw-row")
def redraw_row(pid: str, cid: int, body: RedrawRow):
    """Draw one row of a row-by-row motion again; the rest of the sheet is kept."""
    if not 1 <= body.n <= 16:
        raise HTTPException(400, "n must be between 1 and 16")
    return {"generations": _call(wb(pid).redraw_row, cid, body.row, body.n, body.engine)}


class ImportRaw(BaseModel):
    path: str


@app.post("/api/projects/{pid}/specs/{sid}/import")
def import_raw(pid: str, sid: int, body: ImportRaw):
    p = Path(body.path)
    if not p.is_file():
        raise HTTPException(400, f"not a file: {p}")
    return {"candidate": _call(wb(pid).import_raw, sid, p)}


@app.get("/api/projects/{pid}/specs/{sid}/candidates")
def candidates(pid: str, sid: int):
    return wb(pid).list_candidates(sid)


@app.get("/api/projects/{pid}/generations/{gid}/video")
def generation_video(pid: str, gid: int):
    return FileResponse(_call(wb(pid).generation_video, gid), media_type="video/mp4", headers={"Cache-Control": "no-cache"})


@app.get("/api/projects/{pid}/generations")
def generations(pid: str):
    return wb(pid).generations_list()


# --- review --------------------------------------------------------------------------------
class Order(BaseModel):
    order: list[int]
    durations: list[int] | None = None
    edits: dict[str, dict] | None = None


class Reject(BaseModel):
    reasons: list[str] = []


@app.put("/api/projects/{pid}/candidates/{cid}/order")
def set_order(pid: str, cid: int, body: Order):
    return _call(wb(pid).set_animation, cid, body.order, body.durations, body.edits)


@app.get("/api/projects/{pid}/candidates/{cid}")
def get_candidate(pid: str, cid: int):
    """One candidate (the pixel-retouch page opens it by id)."""
    return _call(wb(pid).candidate, cid)


@app.get("/api/projects/{pid}/candidates/{cid}/palette")
def edit_palette(pid: str, cid: int):
    """The colours a hand-painted pixel of this picture may use."""
    return _call(wb(pid).edit_palette, cid)


@app.post("/api/projects/{pid}/candidates/{cid}/reject")
def reject(pid: str, cid: int, body: Reject):
    return _call(wb(pid).reject, cid, body.reasons)


@app.post("/api/projects/{pid}/candidates/{cid}/reprocess")
def reprocess(pid: str, cid: int):
    """Re-run conversion + gates from the untouched raw image (after algorithm changes)."""
    w = wb(pid)
    try:
        w.rebuild_video_candidate(cid)
        return w.process_candidate(cid)
    except (KeyError, ValueError) as e:
        w.db.update("candidates", cid, status="error", report={"error": str(e)})
        raise HTTPException(400, str(e)) from e


@app.post("/api/projects/{pid}/candidates/{cid}/approve")
def approve(pid: str, cid: int, force: bool = False):
    return _call(wb(pid).approve, cid, "user", force)


class Unapprove(BaseModel):
    restore: int | None = None


@app.post("/api/projects/{pid}/candidates/{cid}/approve-set")
def approve_view_set(pid: str, cid: int):
    """Adopt the whole four-view row this cut belongs to."""
    return _call(wb(pid).approve_view_set, cid)


@app.get("/api/projects/{pid}/characters/{cid}/view-sets")
def view_sets(pid: str, cid: str):
    return _call(wb(pid).view_sets, cid)


@app.post("/api/projects/{pid}/candidates/{cid}/unapprove")
def unapprove(pid: str, cid: int, body: Unapprove = Unapprove()):
    return _call(wb(pid).unapprove, cid, body.restore)


@app.post("/api/projects/{pid}/candidates/{cid}/unreject")
def unreject(pid: str, cid: int):
    return _call(wb(pid).unreject, cid)


@app.get("/api/projects/{pid}/candidates/{cid}/file/{name:path}")
def candidate_file(pid: str, cid: int, name: str):
    """sheet.png, preview.gif, frames/NN.png or raw.png of one candidate."""
    cand = _call(wb(pid).candidate, cid)
    if name == "raw.png":
        return FileResponse(cand["raw_path"])
    base = Path(cand["conv_dir"] or "").resolve()
    target = (base / name).resolve()
    if not cand["conv_dir"] or base not in target.parents or not target.is_file():
        raise HTTPException(404, "no such file")
    return FileResponse(target, headers={"Cache-Control": "no-store"})


# --- art style (analysed from the world, handbook §58) ---------------------------------------
@app.get("/api/projects/{pid}/art-style")
def get_art_style(pid: str):
    return wb(pid).art_style()


@app.post("/api/projects/{pid}/art-style/analyze")
def analyze_art_style(pid: str):
    try:
        return _call(wb(pid).art_style_analyze)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


# --- export ----------------------------------------------------------------------------------
class Export(BaseModel):
    assets_dir: str


@app.post("/api/projects/{pid}/export/unity")
def export_unity(pid: str, body: Export):
    return _call(wb(pid).export_unity, Path(body.assets_dir))


# --- clear the library (§49) ---------------------------------------------------------------
class ClearLibrary(BaseModel):
    roster: bool = False


@app.get("/api/projects/{pid}/library")
def library_counts(pid: str):
    return wb(pid).library_counts()


@app.post("/api/projects/{pid}/library/clear")
def clear_library(pid: str, body: ClearLibrary):
    """Zip everything, then delete characters, drawings and approved assets (and the roster when asked)."""
    return _call(wb(pid).clear_library, body.roster)
