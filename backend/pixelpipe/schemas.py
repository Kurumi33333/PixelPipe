"""Response models of the HTTP API. FastAPI turns them into the OpenAPI schema, from which the front-end's types are generated
(`npm run gen:api` in frontend/), so a field changed here is a compile error there instead of a silent mismatch."""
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
    editable: bool
    mtime: float


class World(Out):
    text: str
    docs: list[WorldDoc]
    updated_at: float | None


class CharacterRestart(Out):
    removed: dict[str, int]


class LibraryBackup(Out):
    id: str
    size_bytes: int
    modified_at: str
    includes_roster: bool
    protected: bool


class LibraryBackupDelete(Out):
    deleted: str


class SheetRef(Out):
    id: int
    status: str
    pick: Literal["pending", "approved", "rejected"]
    check: Literal["pass", "warn", "fail"] | None = None
    check_note: str | None = None


class Orphan(Out):
    id: str
    name: str
    category: AssetCategory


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
    character_id: str | None = None  # set when an existing asset is adopted into the roster


class ProposalLink(Out):
    id: str
    name: str


class ProposalRemove(Out):
    id: str
    name: str
    reason: str


class ProposalWas(Out):
    category: str | None = None
    race: str | None = None
    name: str | None = None
    template: str | None = None
    idea: str | None = None


class ProposalUpdate(Out):
    id: str
    name: str
    category: AssetCategory
    race: str
    was: ProposalWas
    fields: dict = {}


class ProposalItem(Out):
    """One thing a proposal can do (§280 D): a roster entry, a document edit, the bible fields, the height, the deletion."""
    key: str
    kind: str
    label: str
    id: str | None = None
    doc: str | None = None
    status: str | None = None
    note: str = ""


class ProposalConflict(Out):
    """An item that can no longer be applied as planned: its anchor is gone, or the entry went another way."""
    key: str
    doc: str = ""
    reason: str


class RosterProposal(Out):
    id: int
    kind: Literal["analyze", "add", "remove", "adopt", "edit", "delete"]
    request: str
    summary: str
    status: Literal["pending", "applied", "rejected", "rolled_back"]
    created_at: str
    decided_at: str | None
    backup: bool
    character_id: str | None = None
    name: str = ""
    error: str | None = None
    add: list[ProposalAdd]
    remove: list[ProposalRemove]
    update: list[ProposalUpdate]
    link: list[ProposalLink]
    diff: list[str]
    docs: list[str]
    warnings: list[str]
    items: list[ProposalItem] = []
    applied: list[str] = []
    dismissed: list[str] = []   # analysis candidates set aside (not adopted); reversible
    conflicts: list[ProposalConflict] = []
    irreversible: bool = False
    backup_zip: str | None = None
    stale: bool
    can_rollback: bool


class DocRef(Out):
    """A paragraph of a world document that names a character (the character card's 「文档段落」, §280)."""
    doc: str
    excerpt: str
    line: int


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


class LookParam(Out):
    key: str
    label: str
    options: list[str]


class Workflow(Out):
    nodes: list[WorkflowNode]
    edges: list[tuple[str, str]]
