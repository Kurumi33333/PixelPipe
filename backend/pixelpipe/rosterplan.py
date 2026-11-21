"""Roster planning agent: analyse the world / add / remove assets, and rewrite the world documents to match (handbook §39, §43).

One Codex call returns a *proposal*: entries to add, remove, re-classify, and find / replace edits to the uploaded world documents
(seen through `worlddocs.slim`). Nothing is stored here; the workbench checks the edits, shows them as a diff and only a user
approval writes roster and documents (with a backup, so it can be rolled back).
"""
from __future__ import annotations

import os
import re

from .agent import _fake_split, _world_block
from .prompts_agent import ANALYSIS_RULES, ASSET_DELETE_TASK, ASSET_EDIT_TASK, DELETE_TASK, EDIT_PROMPT, EDIT_RULES, EDIT_TASK, NO_EDITS, ROSTER_PROMPT, TASKS
from . import codex
from .config import Project
from .worlddocs import CATALOG_END, CATALOG_START, CATEGORY_LABEL, apply_one, is_html, own_units

__all__ = ["CATEGORY_LABEL", "plan", "plan_delete", "plan_edit", "plan_entry_edit", "plan_remove_asset"]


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
            "properties": {"summary": {"type": "string", "description": "2-4 sentences for the user: distinguish analysis findings from proposed changes and accurately state what will be written"},
                           "add": {"type": "array", "items": entry}, "remove": {"type": "array", "items": rem},
                           "update": {"type": "array", "items": meta, "description": "existing entries whose category / race should be corrected"},
                           "edits": {"type": "array", "items": edit, "description": "changes to the world documents"}}}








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
    removed ones by deleting the blocks that begin with them (their line, list item, table row or paragraph)."""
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
            for unit in own_units(text, [r["name"], r.get("id") or ""], is_html(name)):
                edits.append({"doc": name, "find": unit, "replace": "", "reason": f"删掉{r['name']}"})
    return edits


def _fake_edit_edits(docs: dict[str, str], name: str, fields: dict, height_m: float | None) -> list[dict]:
    """Offline stand-in for a character card edit: the paragraph that names the character gets the new setting appended."""
    extra = "；".join(f"{k}：{v}" for k, v in fields.items() if isinstance(v, str) and v)
    if height_m is not None:
        extra = "；".join(p for p in (extra, f"身高 {height_m} 米") if p)
    if not extra:
        return []
    for doc in sorted(docs, key=lambda n: -len(docs[n])):
        for ln in _unique_lines(docs[doc]):
            if name in ln:
                return [{"doc": doc, "find": ln, "replace": f"{ln}\n{name}：{extra}", "reason": f"按角色卡更新「{name}」"}]
    return []





def _edit_schema(docs: list[str]) -> dict:
    edit = {"type": "object", "additionalProperties": False, "required": ["doc", "find", "replace", "reason"],
            "properties": {"doc": {"type": "string", "enum": docs or [""]},
                           "find": {"type": "string", "description": "exact snippet copied verbatim from that document; must occur exactly once"},
                           "replace": {"type": "string", "description": "what the snippet becomes"},
                           "reason": {"type": "string", "description": "a few words for the reviewer, in the world's language"}}}
    return {"type": "object", "additionalProperties": False, "required": ["summary", "edits"],
            "properties": {"summary": {"type": "string", "description": "2-4 sentences for the user, in the world's language"},
                           "edits": {"type": "array", "items": edit}}}


def _doc_block(docs: dict[str, str]) -> str:
    return "".join(f"\nWorld document `{n}` (you may edit it):\n=== BEGIN {n} ===\n{t}\n=== END {n} ===\n" for n, t in docs.items())


def _plan_edits(project: Project, task: str, docs: dict[str, str], world: str, timeout: int = 900) -> dict:
    """One Codex call for one entry's document edits: only that entry's passages, no roster change."""
    prompt = EDIT_PROMPT.format(project_name=project.cfg.get("name", project.id), style=project.style_text,
                                world=_world_block(world) if world else "", docs=_doc_block(docs), task=task,
                                start=CATALOG_START, end=CATALOG_END)
    return codex.ask_json("roster.edit", prompt, _edit_schema(list(docs)), timeout)


def plan_edit(project: Project, name: str, fields: dict, height_m: float | None, docs: dict[str, str] | None = None,
              world: str = "", timeout: int = 900) -> dict:
    """The document half of a character card edit (§280 A): rewrite the paragraphs about this character to match `fields`."""
    docs = docs or {}
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        edits = _fake_edit_edits(docs, name, fields, height_m)
        return {"summary": f"按角色卡更新「{name}」：{len(edits)} 处文档改动", "edits": edits}
    if not docs:
        return {"summary": "世界观里没有可编辑的文档，这次只改设定集", "edits": []}
    vibe = "\n".join(f"- {k}: {v}" for k, v in fields.items() if str(v).strip()) or "(none)"
    height = f"\nIts height is now {height_m} metres (3.5 heads tall)." if height_m is not None else ""
    return _plan_edits(project, EDIT_TASK.format(name=name, vibe=vibe, height=height), docs, world, timeout)


def plan_entry_edit(project: Project, name: str, fields: dict, docs: dict[str, str] | None = None,
                    world: str = "", timeout: int = 900) -> dict:
    """The document half of editing an unbuilt asset roster entry."""
    docs = docs or {}
    prose_fields = {k: v for k, v in fields.items() if k in ("name", "idea", "category", "race") and str(v).strip()}
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        edits = _fake_edit_edits(docs, name, prose_fields, None)
        return {"summary": f"按资产设定更新「{name}」：{len(edits)} 处文档改动", "edits": edits}
    if not docs:
        return {"summary": "世界观里没有可编辑的文档，这次只更新资产设定集", "edits": []}
    vibe = "\n".join(f"- {k}: {v}" for k, v in prose_fields.items()) or "(no prose fields changed)"
    return _plan_edits(project, ASSET_EDIT_TASK.format(name=name, vibe=vibe), docs, world, timeout)


def _placeable(docs: dict[str, str], edits: list[dict]) -> list[bool]:
    """Which of these edits still place when they are applied in this order, by the same rule the apply step uses (§280 D)."""
    work, out = dict(docs), []
    for e in edits:
        work, why = apply_one(work, e)
        out.append(why is None)
    return out


def _unit_edits(docs: dict[str, str], keys: list[str], label: str) -> list[dict]:
    """The deterministic half of a delete plan: every block that begins with the character's name or id goes, whether or not
    the Agent's edits noticed it (§280 B)."""
    out = []
    for name, text in docs.items():
        for unit in own_units(text, keys, is_html(name)):
            out.append({"doc": name, "find": unit, "replace": "", "reason": f"删掉「{label}」的整段"})
    return out


def _with_units(docs: dict[str, str], edits: list[dict], units: list[dict]) -> list[dict]:
    """The Agent's edits plus the unit deletions, without doubling up: an edit that targets text a unit deletion takes whole is
    dropped (the block goes anyway), an anchor that was already lost stays a conflict as before."""
    if not units:
        return edits
    spans: dict[str, list[tuple[int, int]]] = {}
    for e in units:
        text = docs.get(e["doc"]) or ""
        i = text.find(e["find"])
        if i >= 0:
            spans.setdefault(e["doc"], []).append((i, i + len(e["find"])))
    kept = []
    for e in edits:
        text = docs.get(e.get("doc") or "") or ""
        find = e.get("find") or ""
        i = text.find(find) if find else -1
        if i >= 0 and any(not (i + len(find) <= a or b <= i) for a, b in spans.get(e["doc"], [])):
            continue
        kept.append(e)
    combined = kept + units
    ok = _placeable(docs, combined)          # a unit whose anchor an edit above it changed is not offered at all
    return kept + [u for u, placed in zip(units, ok[len(kept):]) if placed]


def plan_delete(project: Project, name: str, refs: list[dict] | None = None, docs: dict[str, str] | None = None,
                world: str = "", timeout: int = 900, keys: list[str] | None = None) -> dict:
    """The document half of deleting a built character (§280 B): remove what the documents say about it. `keys` are the other
    spellings it goes by (its id, a roster name); blocks beginning with any of them are deleted whole."""
    docs = docs or {}
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        res = {"summary": "", "edits": _fake_edits("remove", docs, [], [{"name": name}])}
    elif not docs:
        res = {"summary": "世界观里没有可编辑的文档，这次只删角色", "edits": []}
    else:
        lines = "\n".join(f"- {r['doc']} 第 {r['line']} 行：{r['excerpt']}" for r in (refs or [])) or "(none found)"
        res = _plan_edits(project, DELETE_TASK.format(name=name, refs=lines), docs, world, timeout)
    edits = list(res.get("edits") or [])
    res["edits"] = _with_units(docs, edits, _unit_edits(docs, [name, *(keys or [])], name))
    if not res.get("summary"):
        res["summary"] = f"从文档里删掉「{name}」的段落：{len(res['edits'])} 处"
    return res


def plan_remove_asset(project: Project, name: str, docs: dict[str, str] | None = None,
                      world: str = "", timeout: int = 900, keys: list[str] | None = None) -> dict:
    """Draft removal of an unbuilt asset candidate from world prose; the generated catalogue is changed during atomic apply."""
    docs = docs or {}
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        res = {"summary": "", "edits": _fake_edits("remove", docs, [], [{"name": name}])}
    elif not docs:
        res = {"summary": "世界观里没有可编辑的文档，这次只删资产档案条目", "edits": []}
    else:
        res = _plan_edits(project, ASSET_DELETE_TASK.format(name=name), docs, world, timeout)
    edits = list(res.get("edits") or [])
    res["edits"] = _with_units(docs, edits, _unit_edits(docs, [name, *(keys or [])], name))
    if not res.get("summary"):
        res["summary"] = f"从世界观里移除「{name}」：{len(res['edits'])} 处文档改动"
    return res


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
    prompt = ROSTER_PROMPT.format(
        project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""), style=project.style_text,
        world="" if edits else _world_block(world),
        templates="\n".join(f"- {k}: {t.get('label', '')} ({t.get('description', '')})" for k, t in templates.items()),
        categories=", ".join(f"{k} = {CATEGORY_LABEL.get(k, k)}" for k in categories), roster=rows, docs=doc_block, task=task,
        edit_rules=EDIT_RULES.format(start=CATALOG_START, end=CATALOG_END) if edits else ANALYSIS_RULES if mode == "analyze" else NO_EDITS)
    return codex.ask_json("roster.plan", prompt, _schema(list(templates), categories, list(docs) if edits else []), timeout)
