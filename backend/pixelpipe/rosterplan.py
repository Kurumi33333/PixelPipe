"""Roster planning agent: analyse the world / add / remove assets, and keep the asset catalogue in the world document in step.

One Codex call returns a *proposal* (entries to add, remove, re-classify, and the new catalogue text). Nothing is stored here;
the workbench shows it as a diff and only a user approval writes it (with a backup, so it can be rolled back).
"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

from .agent import _fake_split, _world_block
from .config import REPO_ROOT, Project

CATALOG_START, CATALOG_END = "<!-- asset-catalog:start -->", "<!-- asset-catalog:end -->"
CATEGORY_LABEL = {"character": "人物", "creature": "生物", "building": "建筑", "plant": "植物", "prop": "场景道具", "decal": "墙面装饰"}


def _schema(templates: list[str], categories: list[str]) -> dict:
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
    return {"type": "object", "additionalProperties": False, "required": ["summary", "add", "remove", "update", "catalog"],
            "properties": {"summary": {"type": "string", "description": "2-4 sentences for the user: what changes and why, plus knock-on effects"},
                           "add": {"type": "array", "items": entry}, "remove": {"type": "array", "items": rem},
                           "update": {"type": "array", "items": meta, "description": "existing entries whose category / race should be corrected"},
                           "catalog": {"type": "string", "description": "the full new asset catalogue (markdown)"}}}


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

Current asset catalogue kept in the world document:
---
{catalog}
---

Task: {task}

Rules:
- `add`: new entries only; never repeat an id or a name that is already in the roster. `remove`: only ids from the roster.
- Every entry needs the right shelf (category) and race / species / faction (empty only when it has none).
- `update`: fix category / race of existing entries when they are missing or wrong; leave correct ones out.
- `catalog`: the complete new catalogue, markdown, in the world's language. Structure: "## 种族与势力" (each race / faction, one line each,
  inferred from the world text and the roster), then one "## <shelf name>" section per shelf that has entries, each entry as
  "- 名称（id）：one line". Keep the existing wording of unchanged lines; apply only the changes of this task, so the difference
  stays small and readable.
- `summary`: tell the user what changes and which other entries or lines are affected.
"""

TASKS = {
    "analyze": ("Analyse the world text. Find every kind of asset the game needs art for that is NOT yet in the roster: the races and "
                "their typical members (villagers, soldiers, nobles ...), named characters, creatures and monsters, buildings, plants, "
                "scene props. Add them (at most {limit}) and correct category / race of the existing entries. "
                "Do not invent things the world does not support."),
    "add": "Add what the user asks for (at most {limit} entries). The user's request:\n{request}",
    "remove": ("Remove these entries from the roster: {ids}. {request}\n"
               "Explain in `summary` what else in the catalogue mentions them, and adjust the catalogue."),
}


def fake_catalog(entries: list[dict]) -> str:
    races = sorted({e.get("race") for e in entries if e.get("race")})
    out = ["## 种族与势力", *([f"- {r}" for r in races] or ["- （无）"])]
    for cat, label in CATEGORY_LABEL.items():
        items = [e for e in entries if (e.get("category") or "character") == cat]
        if items:
            out += ["", f"## {label}", *[f"- {e['name']}（{e['id']}）：{e.get('idea', '')}" for e in items]]
    return "\n".join(out)


def plan(project: Project, mode: str, request: str, roster: list[dict], catalog: str, templates: dict[str, dict], categories: list[str],
         world: str = "", remove_ids: list[str] | None = None, limit: int = 20, timeout: int = 900) -> dict:
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        add: list[dict] = []
        if mode in ("analyze", "add"):
            text = world if mode == "analyze" else request
            have = {r["name"] for r in roster}
            add = [{**{k: c[k] for k in ("id", "name", "template", "idea", "source")}, "category": "character", "race": "人类" if mode == "analyze" else ""}
                   for c in _fake_split(text, list(templates)) if c["name"] not in have][: 6 if mode == "analyze" else limit]
        remove = [{"id": i, "reason": request or "removed by the user"} for i in (remove_ids or [])] if mode == "remove" else []
        update = [{"id": r["id"], "category": "character", "race": "人类"} for r in roster if mode == "analyze" and not r.get("category")]
        gone = {r["id"] for r in remove}
        after = [{**r, **next((u for u in update if u["id"] == r["id"]), {})} for r in roster if r["id"] not in gone] + add
        return {"summary": f"{mode}: +{len(add)} -{len(remove)} ~{len(update)}", "add": add, "remove": remove, "update": update,
                "catalog": fake_catalog(after)}
    codex = shutil.which("codex") or shutil.which("codex.cmd")
    if not codex:
        raise RuntimeError("codex CLI not found on PATH")
    rows = "\n".join(f"{r['id']} | {r['name']} | {r['template']} | {r.get('category') or '?'} | {r.get('race') or '?'} | {r['idea']}"
                     for r in roster) or "(empty)"
    task = TASKS[mode].format(limit=limit, request=request or "(none)", ids=", ".join(remove_ids or []))
    with tempfile.TemporaryDirectory(prefix="pixelpipe-agent-") as tmp:
        schema, out = Path(tmp) / "schema.json", Path(tmp) / "out.json"
        schema.write_text(json.dumps(_schema(list(templates), categories)), encoding="utf-8")
        prompt = PROMPT.format(
            project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""), style=project.art["style_tags"],
            world=_world_block(world), templates="\n".join(f"- {k}: {t.get('label', '')} ({t.get('description', '')})" for k, t in templates.items()),
            categories=", ".join(f"{k} = {CATEGORY_LABEL.get(k, k)}" for k in categories), roster=rows, catalog=catalog.strip() or "(none yet)", task=task)
        cmd = [codex, "exec", "-C", str(REPO_ROOT), "-s", "read-only", "--skip-git-repo-check", "--ephemeral",
               "-m", "gpt-6-luna", "-c", 'model_reasoning_effort="xhigh"', "--output-schema", str(schema), "-o", str(out), "-"]
        try:
            subprocess.run(cmd, input=prompt, text=True, encoding="utf-8", capture_output=True, timeout=timeout, check=False)
        except subprocess.TimeoutExpired as e:
            raise RuntimeError("agent timed out") from e
        if not out.exists():
            raise RuntimeError("agent produced no answer")
        return json.loads(out.read_text(encoding="utf-8"))


def splice_catalog(world_text: str, catalog: str) -> str:
    """Put the catalogue between its markers in WORLD.md; the rest of the document (the user's own notes) is untouched."""
    block = f"{CATALOG_START}\n# 资产档案（Agent 维护，改动需审核）\n\n{catalog.strip()}\n{CATALOG_END}"
    if CATALOG_START in world_text and CATALOG_END in world_text:
        a, b = world_text.index(CATALOG_START), world_text.index(CATALOG_END) + len(CATALOG_END)
        return world_text[:a] + block + world_text[b:]
    return (world_text.rstrip() + "\n\n" if world_text.strip() else "") + block + "\n"


def extract_catalog(world_text: str) -> str:
    if CATALOG_START in world_text and CATALOG_END in world_text:
        body = world_text[world_text.index(CATALOG_START) + len(CATALOG_START): world_text.index(CATALOG_END)]
        return body.split("\n", 2)[-1].strip() if body.lstrip().startswith("# 资产档案") else body.strip()
    return ""
