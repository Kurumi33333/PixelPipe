"""Text agent: drafts a character bible from a one-line idea (handbook §21.4).

Uses Codex CLI with a JSON schema for the final answer (`codex exec --output-schema`),
read-only sandbox, hard timeout. Principle 8: the bible holds fuzzy style words and a
few key features, never pixel numbers. Set PIXELPIPE_FAKE_AGENT=1 for tests / offline.
"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

from .config import REPO_ROOT, Project

BIBLE_SCHEMA = {
    "type": "object",
    "additionalProperties": False,
    "required": ["description", "key_features", "forbidden", "proportions", "outfit", "accessories", "palette"],
    "properties": {
        "description": {"type": "string", "description": "One English sentence: who it is and how it looks, fuzzy style words only, no pixel sizes."},
        "key_features": {"type": "array", "items": {"type": "string"}, "description": "3-6 short English visual traits that must stay identical in every frame (hair, outfit, colours, signature item and which side it is on)."},
        "forbidden": {"type": "array", "items": {"type": "string"}, "description": "2-6 things the image model must never add (props, accessories, extra characters)."},
        "proportions": {"type": "string", "description": "Body proportions in words, e.g. '3 heads tall, big round head, short limbs, small hands and feet'."},
        "outfit": {"type": "array", "items": {"type": "string"}, "description": "2-6 garments, each with cut, material and colour (hex)."},
        "accessories": {"type": "array", "items": {"type": "string"}, "description": "0-4 accessories / held props, each with colour and which side it is on."},
        "palette": {"type": "array", "description": "6-10 named colours that make up the whole character.", "items": {
            "type": "object", "additionalProperties": False, "required": ["name", "hex"],
            "properties": {"name": {"type": "string"}, "hex": {"type": "string", "description": "#RRGGBB"}}}},
    },
}

PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project summary: {project_desc}
Project art style: {style}
{world}Asset template: {template_label} ({template_desc})
Character name: {name}
Creator's idea: {idea}

Write the character bible used in every image prompt for this character:
- description: one English sentence, fuzzy style guidance (e.g. "a cheerful young ranger"), no pixel numbers.
- key_features: 3-6 short visual traits that must be identical in every animation frame; name the side for one-sided items (e.g. "short sword on the left hip").
- forbidden: things the model tends to add but must not (extra weapons, hats, shields, extra characters...).
- proportions: body proportions in words (head-to-body ratio, limb length, hands/feet); fits the project's semi-chibi style.
- outfit: each garment with cut, material and a hex colour. accessories: held items / ornaments with colour and side.
- palette: 6-10 named colours with hex covering skin, hair, every garment and accessory; avoid reserved colours unless the idea needs them.
This is the character design sheet spec: it is pasted into every image prompt so all drawings converge on one design.
Keep it consistent with the project's world and style. English only.
"""


def _fake(char: dict, idea: str) -> dict:
    return {
        "description": f"{char['name']}: {idea or 'a pixel-art game character'}",
        "key_features": ["consistent hair and outfit colours", "same silhouette in every frame", "signature item on the same side"],
        "forbidden": ["extra weapons", "hat or helmet", "extra characters"],
        "proportions": "3 heads tall, big round head, short limbs, small hands and feet",
        "outfit": ["hooded cloak, indigo #2B3A67", "cream tunic #EFE3C2", "dark brown boots #3A2A22"],
        "accessories": ["small brass bell in the right hand #D4A838"],
        "palette": [{"name": "teal", "hex": "#2F7F86"}, {"name": "tan", "hex": "#D9A066"}, {"name": "indigo", "hex": "#2B3A67"},
                    {"name": "cream", "hex": "#EFE3C2"}, {"name": "brass", "hex": "#D4A838"}, {"name": "dark brown", "hex": "#3A2A22"}],
    }


def _world_block(world: str) -> str:
    world = world.strip()[:40000]
    return f"World setting (every design must fit it):\n---\n{world}\n---\n" if world else ""


def draft_bible(project: Project, char: dict, template: dict, idea: str, timeout: int = 240, world: str = "",
                image: Path | None = None) -> dict:
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        return _fake(char, idea)
    codex = shutil.which("codex") or shutil.which("codex.cmd")
    if not codex:
        raise RuntimeError("codex CLI not found on PATH")
    with tempfile.TemporaryDirectory(prefix="pixelpipe-agent-") as tmp:
        schema = Path(tmp) / "schema.json"
        out = Path(tmp) / "out.json"
        schema.write_text(json.dumps(BIBLE_SCHEMA), encoding="utf-8")
        prompt = PROMPT.format(
            project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""),
            style=project.art["style_tags"], template_label=template.get("label", ""), template_desc=template.get("description", ""),
            name=char["name"], idea=idea or "(none)", world=_world_block(world),
        )
        if image:
            prompt += ("\nAn approved design picture of this character is attached. The bible MUST describe exactly what it shows: "
                       "outfit, accessories, hair, proportions, and every colour (estimate each hex from the picture). "
                       "Do not invent items that are not in the picture.\n")
        cmd = [codex, "exec", "-C", str(REPO_ROOT), "-s", "read-only", "--skip-git-repo-check", "--ephemeral",
               "--output-schema", str(schema), "-o", str(out)] + (["-i", str(Path(image).resolve())] if image else []) + ["-"]
        try:
            subprocess.run(cmd, input=prompt, text=True, encoding="utf-8", capture_output=True, timeout=timeout, check=False)
        except subprocess.TimeoutExpired as e:
            raise RuntimeError("agent timed out") from e
        if not out.exists():
            raise RuntimeError("agent produced no answer")
        data = json.loads(out.read_text(encoding="utf-8"))
    return {k: data[k] for k in BIBLE_SCHEMA["required"]}


# --- roster splitting: one big setting document -> one design spec per character -------------------------
def _split_schema(templates: list[str]) -> dict:
    item = {
        "type": "object", "additionalProperties": False,
        "required": ["id", "name", "template", "idea", "source", *BIBLE_SCHEMA["required"]],
        "properties": {
            "id": {"type": "string", "description": "lowercase ascii letters, digits, underscores; short, unique"},
            "name": {"type": "string", "description": "display name as written in the document"},
            "template": {"type": "string", "enum": templates, "description": "asset template that fits this character"},
            "idea": {"type": "string", "description": "one sentence: what it is, in the document's own words (any language)"},
            "source": {"type": "string", "description": "the passage of the document about this character, copied verbatim"},
            **BIBLE_SCHEMA["properties"],
        },
    }
    return {"type": "object", "additionalProperties": False, "required": ["characters"],
            "properties": {"characters": {"type": "array", "items": item}}}


SPLIT_PROMPT = """You are the art director's assistant for a pixel-art game asset pipeline.
Do NOT run any shell commands and do NOT read or write files. Answer only with the JSON object.

Project: {project_name}
Project summary: {project_desc}
Project art style: {style}
{world}Asset templates (pick one per character):
{templates}

Below is a setting document that describes several characters / creatures. Split it into one entry per distinct
character that needs game art. Skip places, items, factions and lore that are not a character. For each character write
the full design spec used in every image prompt (english): description, key_features, forbidden, proportions, outfit,
accessories, palette (6-10 named colours with hex). Keep everything the document states; invent only what is missing,
consistent with the document and the project's style. `idea` is a one-sentence summary; `name` is the document's name.
At most {limit} characters.

--- DOCUMENT ---
{text}
--- END ---
"""


def _fake_split(text: str, templates: list[str]) -> list[dict]:
    out = []
    for block in [b.strip() for b in text.replace("\r", "").split("\n\n") if b.strip()]:
        head, _, rest = block.partition("\n")
        name = head.lstrip("#-* ").split("：")[0].split(":")[0].strip() or "unnamed"
        idea = (head.lstrip("#-* ").partition("：")[2] or head.partition(":")[2] or rest or head).strip()
        out.append({"id": "", "name": name, "template": templates[0], "idea": idea, "source": block, **_fake({"name": name}, idea)})
    return out


def split_roster(project: Project, text: str, templates: dict[str, dict], limit: int = 12, timeout: int = 600, world: str = "") -> list[dict]:
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        return _fake_split(text, list(templates))[:limit]
    codex = shutil.which("codex") or shutil.which("codex.cmd")
    if not codex:
        raise RuntimeError("codex CLI not found on PATH")
    with tempfile.TemporaryDirectory(prefix="pixelpipe-agent-") as tmp:
        schema, out = Path(tmp) / "schema.json", Path(tmp) / "out.json"
        schema.write_text(json.dumps(_split_schema(list(templates))), encoding="utf-8")
        prompt = SPLIT_PROMPT.format(
            project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""),
            style=project.art["style_tags"], limit=limit, text=text, world=_world_block(world),
            templates="\n".join(f"- {k}: {t.get('label', '')} ({t.get('description', '')})" for k, t in templates.items()),
        )
        cmd = [codex, "exec", "-C", str(REPO_ROOT), "-s", "read-only", "--skip-git-repo-check", "--ephemeral",
               "--output-schema", str(schema), "-o", str(out), "-"]
        try:
            subprocess.run(cmd, input=prompt, text=True, encoding="utf-8", capture_output=True, timeout=timeout, check=False)
        except subprocess.TimeoutExpired as e:
            raise RuntimeError("agent timed out") from e
        if not out.exists():
            raise RuntimeError("agent produced no answer")
        return json.loads(out.read_text(encoding="utf-8"))["characters"][:limit]
