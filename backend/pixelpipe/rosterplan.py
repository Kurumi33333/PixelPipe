"""Roster planning agent: analyse the world / add / remove assets, and rewrite the world documents to match (handbook §39, §43).

One Codex call returns a *proposal*: entries to add, remove, re-classify, and find / replace edits to the uploaded world documents
(seen through `worlddocs.slim`). Nothing is stored here; the workbench checks the edits, shows them as a diff and only a user
approval writes roster and documents (with a backup, so it can be rolled back).
"""
from __future__ import annotations

import os
import re

from .agent import _fake_split, _world_block
from .agentrun import run_json
from .config import Project
from .worlddocs import CATALOG_END, CATALOG_START, CATEGORY_LABEL

__all__ = ["CATEGORY_LABEL", "plan"]


def _schema(templates: list[str], categories: list[str], docs: list[str]) -> dict:
    entry = {
        "type": "object", "additionalProperties": False,
        "required": ["id", "name", "template", "category", "race", "idea", "source"],
        "properties": {
            "id": {"type": "string", "description": "lowercase ascii letters, digits, underscores; short, unique"},
            "name": {"type": "string", "description": "display name, in the world's own language"},
            "template": {"type": "string", "enum": templates, "description": "asset template that fits"},
            "category": {"type": "string", "enum": categories, "description": "library shelf"},
            "race": {"type": "string", "description": "race / species / faction it belongs to; empty string when it has none (buildings, props)"},
            "idea": {"type": "string", "description": "one sentence: what it is and what it looks like, in the world's own language"},
            "source": {"type": "string", "description": "the passage of the world text it comes from, copied verbatim; empty if invented"},
        },
    }
    meta = {"type": "object", "additionalProperties": False, "required": ["id", "category", "race"],
            "properties": {"id": {"type": "string"}, "category": {"type": "string", "enum": categories}, "race": {"type": "string"}}}
    rem = {"type": "object", "additionalProperties": False, "required": ["id", "reason"],
           "properties": {"id": {"type": "string"}, "reason": {"type": "string"}}}
    edit = {"type": "object", "additionalProperties": False, "required": ["doc", "find", "replace", "reason"],
            "properties": {"doc": {"type": "string", "enum": docs or [""]},
                           "find": {"type": "string", "description": "exact snippet copied verbatim from that document; must occur exactly once"},
                           "replace": {"type": "string", "description": "what the snippet becomes"},
                           "reason": {"type": "string", "description": "a few words for the reviewer, in the world's language"}}}
    return {"type": "object", "additionalProperties": False, "required": ["summary", "add", "remove", "update", "edits"],
            "properties": {"summary": {"type": "string", "description": "2-4 sentences for the user: what changes and why, plus knock-on effects"},
                           "add": {"type": "array", "items": entry}, "remove": {"type": "array", "items": rem},
                           "update": {"type": "array", "items": meta, "description": "existing entries whose category / race should be corrected"},
                           "edits": {"type": "array", "items": edit, "description": "changes to the world documents"}}}


PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project summary: {project_desc}
Project art style: {style}
{world}
Asset templates (pick one per entry):
{templates}
Library shelves (category): {categories}

Current asset roster (id | name | template | category | race | idea):
{roster}
{docs}
Task: {task}

Rules:
- `add`: new entries only; never repeat an id or a name that is already in the roster. `remove`: only ids from the roster.
- Every entry needs the right shelf (category) and race / species / faction (empty only when it has none).
- `update`: fix category / race of existing entries when they are missing or wrong; leave correct ones out.
- `summary`: tell the user what changes and which other entries or passages are affected.
{edit_rules}"""

EDIT_RULES = """- `edits`: the world documents are the source of truth and must describe the roster after this change. For every added asset,
  write its setting into the place where it belongs (its race, region or creature chapter ...), in the document's own language,
  tone, structure and markup: an HTML page gets HTML in the same classes as its neighbours; a page that keeps its content in a
  JSON object inside <script> (`const DATA = {{...}}`) gets a new item in that JSON, valid JSON, same keys as its siblings. For
  every removed asset, delete or rewrite the passages about it so nothing points at it any more.
- Each edit replaces `find` with `replace`. `find` is copied character for character from the document and occurs in it exactly
  once: long enough to be unique, otherwise as short as possible. Prefer inserting next to an existing sibling (find the end of the
  sibling, replace with the sibling's end plus the new item). Change nothing unrelated.
- Tokens like ⟦内嵌资源 3⟧ stand for embedded images and styles: keep every one exactly as it is, never inside `find` unless also in
  `replace`. Never touch the asset catalogue between {start} and {end}: it is generated from the roster.
"""

NO_EDITS = "- `edits`: leave empty; this task does not change the world documents (the asset catalogue in them is regenerated).\n"

TASKS = {
    "analyze": ("Analyse the world text. Find every kind of asset the game needs art for that is NOT yet in the roster: the races and "
                "their typical members (villagers, soldiers, nobles ...), named characters, creatures and monsters, buildings, plants, "
                "scene props. Add them (at most {limit}) and correct category / race of the existing entries. "
                "Do not invent things the world does not support."),
    "add": "Add what the user asks for (at most {limit} entries), and write each one into the world documents. The user's request:\n{request}",
    "remove": ("Remove these entries from the roster: {ids}. {request}\n"
               "Delete or rewrite what the world documents say about them, and explain in `summary` what else mentioned them."),
}


def _fake_tags(name: str) -> dict:
    """Offline runs pin an entry's id and shelf in its name, "芽芽（sprout/creature）", so tests can address what they add."""
    m = re.fullmatch(r"(.+?)[（(]([a-z0-9_]+)(?:/([a-z]+))?[)）]", name)
    if not m:
        return {}
    return {"name": m.group(1).strip(), "id": m.group(2), **({"category": m.group(3)} if m.group(3) in CATEGORY_LABEL else {})}


def _unique_lines(text: str) -> list[str]:
    body = text.split(CATALOG_START)[0] + text.split(CATALOG_END)[-1] if CATALOG_START in text else text
    return [ln for ln in body.split("\n") if ln.strip() and text.count(ln) == 1]


def _fake_edits(mode: str, docs: dict[str, str], add: list[dict], removed: list[dict]) -> list[dict]:
    """Offline stand-in for the Agent's document edits: new entries as a paragraph after the main document's last line,
    removed ones by deleting the lines that name them."""
    if not docs:
        return []
    main = max(docs, key=lambda n: len(docs[n]))
    edits = []
    lines = _unique_lines(docs[main])
    if mode == "add" and add and lines:
        new = "\n".join(f"{a['name']}：{a['idea']}" for a in add)
        edits.append({"doc": main, "find": lines[-1], "replace": f"{lines[-1]}\n\n{new}", "reason": "写入新增资产"})
    for r in removed:
        for name, text in docs.items():
            for ln in _unique_lines(text):
                if r["name"] in ln:
                    edits.append({"doc": name, "find": ln + "\n" if ln + "\n" in text else ln, "replace": "", "reason": f"删掉{r['name']}"})
    return edits


def plan(project: Project, mode: str, request: str, roster: list[dict], templates: dict[str, dict], categories: list[str],
         world: str = "", docs: dict[str, str] | None = None, remove_ids: list[str] | None = None, limit: int = 20, timeout: int = 900) -> dict:
    """`docs` are the editable world documents as the Agent may edit them (slim, catalogue emptied); `world` is the extracted
    text of all of them, used for analysing."""
    docs = docs or {}
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        add: list[dict] = []
        if mode in ("analyze", "add"):
            text = world if mode == "analyze" else request
            have = {r["name"] for r in roster}
            add = [{**{k: c[k] for k in ("id", "name", "template", "idea", "source")}, "category": "character", "race": "人类" if mode == "analyze" else "",
                    **_fake_tags(c["name"])}
                   for c in _fake_split(text, list(templates)) if c["name"] not in have][: 6 if mode == "analyze" else limit]
        remove = [{"id": i, "reason": request or "removed by the user"} for i in (remove_ids or [])] if mode == "remove" else []
        update = [{"id": r["id"], "category": "character", "race": "人类"} for r in roster if mode == "analyze" and not r.get("category")]
        removed = [r for r in roster if r["id"] in {x["id"] for x in remove}]
        return {"summary": f"{mode}: +{len(add)} -{len(remove)} ~{len(update)}", "add": add, "remove": remove, "update": update,
                "edits": _fake_edits(mode, docs, add, removed) if mode != "analyze" else []}
    rows = "\n".join(f"{r['id']} | {r['name']} | {r['template']} | {r.get('category') or '?'} | {r.get('race') or '?'} | {r['idea']}"
                     for r in roster) or "(empty)"
    task = TASKS[mode].format(limit=limit, request=request or "(none)", ids=", ".join(remove_ids or []))
    edits = mode != "analyze" and bool(docs)
    doc_block = "".join(f"\nWorld document `{n}` (you may edit it):\n=== BEGIN {n} ===\n{t}\n=== END {n} ===\n" for n, t in docs.items()) if edits else ""
    prompt = PROMPT.format(
        project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""), style=project.art["style_tags"],
        world="" if edits else _world_block(world),
        templates="\n".join(f"- {k}: {t.get('label', '')} ({t.get('description', '')})" for k, t in templates.items()),
        categories=", ".join(f"{k} = {CATEGORY_LABEL.get(k, k)}" for k in categories), roster=rows, docs=doc_block, task=task,
        edit_rules=EDIT_RULES.format(start=CATALOG_START, end=CATALOG_END) if edits else NO_EDITS)
    return run_json(prompt, _schema(list(templates), categories, list(docs) if edits else []), timeout)
