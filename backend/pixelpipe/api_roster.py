"""Asset roster proposals, review and entry management."""
from __future__ import annotations

from pathlib import Path

from fastapi import APIRouter, HTTPException
from fastapi.responses import Response
from pydantic import BaseModel

from . import schemas
from .api_support import _call, wb

router = APIRouter()


@router.get("/api/projects/{pid}/roster", response_model=list[schemas.RosterEntry])
def get_roster(pid: str):
    return wb(pid).roster()


class RosterPlan(BaseModel):
    mode: str            # analyze / add / remove / adopt
    request: str = ""
    ids: list[str] = []
    category: str | None = None


@router.post("/api/projects/{pid}/roster/plan", response_model=schemas.RosterProposal)
def plan_roster(pid: str, body: RosterPlan):
    """Agent proposes a roster change plus the matching update of the world's asset catalogue; nothing is written until it is applied."""
    try:
        return _call(wb(pid).roster_plan, body.mode, body.request, body.ids, body.category)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


@router.get("/api/projects/{pid}/roster/orphans", response_model=list[schemas.Orphan])
def roster_orphans(pid: str):
    """Built assets missing from the roster; a plan with mode "adopt" brings them in (reviewed like any proposal)."""
    return wb(pid).roster_orphans()


@router.get("/api/projects/{pid}/roster/proposals", response_model=list[schemas.RosterProposal])
def roster_proposals(pid: str):
    return wb(pid).roster_proposals()


@router.get("/api/projects/{pid}/roster/proposals/{prid}/docs/{name}")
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


class RosterApply(BaseModel):
    only: list[str] = []   # the item keys to apply; empty = every pending item


class RosterSelect(BaseModel):
    ids: list[str]


class RosterCandidateEdit(BaseModel):
    fields: dict


@router.post("/api/projects/{pid}/roster/proposals/{prid}/select", response_model=schemas.RosterProposal)
def select_roster_candidates(pid: str, prid: int, body: RosterSelect):
    """Turn selected analysis candidates into a normal reviewed proposal; the analysis itself stays read-only."""
    return _call(wb(pid).roster_select_candidates, prid, body.ids)


@router.post("/api/projects/{pid}/roster/proposals/{prid}/candidates/{rid}/edit", response_model=schemas.RosterProposal)
def edit_roster_candidate(pid: str, prid: int, rid: str, body: RosterCandidateEdit):
    try:
        return _call(wb(pid).roster_candidate_edit_plan, prid, rid, body.fields)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


@router.post("/api/projects/{pid}/roster/proposals/{prid}/candidates/{rid}/remove", response_model=schemas.RosterProposal)
def remove_roster_candidate(pid: str, prid: int, rid: str):
    try:
        return _call(wb(pid).roster_candidate_remove_plan, prid, rid)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


class RosterQuick(BaseModel):
    ids: list[str]
    fields: dict = {}


class RosterDismiss(BaseModel):
    ids: list[str]
    dismissed: bool = True


@router.post("/api/projects/{pid}/roster/proposals/{prid}/candidates/quick", response_model=schemas.RosterProposal)
def quick_roster_candidates(pid: str, prid: int, body: RosterQuick):
    """Direct write on analysis candidates (template / category / race / idea): no Codex, no review (section 351)."""
    return _call(wb(pid).roster_candidate_quick, prid, body.ids, body.fields)


@router.post("/api/projects/{pid}/roster/proposals/{prid}/candidates/dismiss", response_model=schemas.RosterProposal)
def dismiss_roster_candidates(pid: str, prid: int, body: RosterDismiss):
    """Set candidates aside or bring them back; reversible, writes nothing to the world (section 351)."""
    return _call(wb(pid).roster_candidate_dismiss, prid, body.ids, body.dismissed)


@router.post("/api/projects/{pid}/roster/quick", response_model=list[schemas.RosterProposal])
def quick_roster_entries(pid: str, body: RosterQuick):
    """Direct write on unbuilt roster entries; each is a normal applied proposal, so it can be rolled back (section 351)."""
    return _call(wb(pid).roster_entry_quick, body.ids, body.fields)


@router.post("/api/projects/{pid}/roster/proposals/{prid}/apply", response_model=schemas.RosterProposal)
def apply_roster_proposal(pid: str, prid: int, body: RosterApply | None = None):
    """Apply the approved items; an item whose anchor is gone comes back under `conflicts` instead of failing the rest (§280 D)."""
    return _call(wb(pid).roster_apply, prid, body.only if body and body.only else None)


@router.post("/api/projects/{pid}/roster/proposals/{prid}/reject", response_model=schemas.RosterProposal)
def reject_roster_proposal(pid: str, prid: int, body: RosterApply | None = None):
    return _call(wb(pid).roster_reject, prid, body.only if body and body.only else None)


class RosterEditPlan(BaseModel):
    character_id: str
    fields: dict = {}
    height_m: float | None = None


@router.post("/api/projects/{pid}/roster/edit-plan", response_model=schemas.RosterProposal)
def plan_roster_edit(pid: str, body: RosterEditPlan):
    """A character card edit (§280 A): a proposal for the paragraphs about it plus the bible fields and the height; nothing is
    written until the diff is confirmed."""
    try:
        return _call(wb(pid).roster_edit_plan, body.character_id, body.fields, body.height_m)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


class RosterDeletePlan(BaseModel):
    id: str


@router.post("/api/projects/{pid}/roster/delete-plan", response_model=schemas.RosterProposal)
def plan_roster_delete(pid: str, body: RosterDeletePlan):
    """Deleting a built character (§280 B): the passages about it and the character itself, backed up first. Not reversible."""
    try:
        return _call(wb(pid).roster_delete_plan, body.id)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


@router.get("/api/projects/{pid}/characters/{cid}/doc-refs", response_model=list[schemas.DocRef])
def character_doc_refs(pid: str, cid: str):
    """The world document paragraphs that name this character, for the character card (§280)."""
    return _call(wb(pid).character_doc_refs, cid)


@router.post("/api/projects/{pid}/roster/proposals/{prid}/rollback", response_model=schemas.RosterProposal)
def rollback_roster_proposal(pid: str, prid: int):
    return _call(wb(pid).roster_rollback, prid)


@router.get("/api/projects/{pid}/roster/catalog", response_model=schemas.Catalog)
def roster_catalog(pid: str):
    return {"text": wb(pid)._catalog()}


class RosterEdit(BaseModel):
    fields: dict


@router.patch("/api/projects/{pid}/roster/{rid}", response_model=schemas.RosterProposal)
def patch_roster(pid: str, rid: str, body: RosterEdit):
    try:
        return _call(wb(pid).roster_entry_edit_plan, rid, body.fields)
    except RuntimeError as e:
        raise HTTPException(502, f"agent failed: {e}") from e


class RosterBuild(BaseModel):
    ids: list[str]
    confirm: bool = False


@router.post("/api/projects/{pid}/roster/build", response_model=schemas.BuildResult)
def build_roster(pid: str, body: RosterBuild):
    return _call(wb(pid).roster_build, body.ids, body.confirm)
