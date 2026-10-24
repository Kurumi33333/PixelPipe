"""Response models of the HTTP API. FastAPI turns them into the OpenAPI schema, from which the front-end's types are generated
(`npm run gen:api` in web/), so a field changed here is a compile error there instead of a silent mismatch."""
from __future__ import annotations

from typing import Literal

from pydantic import BaseModel, ConfigDict

AssetCategory = Literal["character", "creature", "building", "plant", "prop", "decal"]


class Out(BaseModel):
    model_config = ConfigDict(extra="ignore")


class WorldDoc(Out):
    name: str
    size: int
    chars: int


class World(Out):
    text: str
    docs: list[WorldDoc]
    updated_at: float | None


class SheetRef(Out):
    id: int
    status: str
    pick: Literal["pending", "approved", "rejected"]


class RosterEntry(Out):
    id: str
    name: str
    template: str
    idea: str
    source: str
    category: AssetCategory | None
    race: str | None
    spec: dict
    character_id: str | None
    stage: Literal["new", "draft", "confirmed", "designed"]
    sheet_id: int | None
    sheets: list[SheetRef]


class ProposalAdd(Out):
    id: str
    name: str
    template: str
    category: AssetCategory
    race: str
    idea: str
    source: str


class ProposalRemove(Out):
    id: str
    name: str
    reason: str


class ProposalWas(Out):
    category: str | None
    race: str | None


class ProposalUpdate(Out):
    id: str
    name: str
    category: AssetCategory
    race: str
    was: ProposalWas


class RosterProposal(Out):
    id: int
    kind: Literal["analyze", "add", "remove"]
    request: str
    summary: str
    status: Literal["pending", "applied", "rejected", "rolled_back"]
    created_at: str
    decided_at: str | None
    backup: bool
    add: list[ProposalAdd]
    remove: list[ProposalRemove]
    update: list[ProposalUpdate]
    diff: list[str]
    stale: bool
    can_rollback: bool


class Catalog(Out):
    text: str


class BuildResult(Out):
    created: list[str]
    errors: list[dict]


class WorkflowNode(Out):
    id: str
    label: str
    page: str
    state: Literal["todo", "active", "done", "blocked"]
    count: int | None
    total: int | None
    hint: str


class Workflow(Out):
    nodes: list[WorkflowNode]
    edges: list[tuple[str, str]]
