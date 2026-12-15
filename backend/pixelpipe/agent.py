"""Text agent: drafts a character bible from a one-line idea (handbook §21.4).

Uses Codex CLI with a JSON schema for the final answer (`codex exec --output-schema`),
read-only sandbox, hard timeout. Principle 8: the bible holds fuzzy style words and a
few key features, never pixel numbers. Set PIXELPIPE_FAKE_AGENT=1 for tests / offline.
"""
from __future__ import annotations

import os
from pathlib import Path

from .prompts_agent import BIBLE_PROMPT, SPLIT_PROMPT
from . import codex
from .config import Project

BIBLE_SCHEMA = {
    "type": "object",
    "additionalProperties": False,
    "required": ["description", "key_features", "forbidden", "proportions", "outfit", "accessories", "palette"],
    "properties": {
        "description": {"type": "string", "description": "One English sentence: who it is and how it looks, fuzzy style words only, no pixel sizes."},
        "key_features": {"type": "array", "items": {"type": "string"}, "description": "3-6 short English visual traits that must stay identical in every frame (hair, outfit, colours, signature item and which side it is on)."},
        "forbidden": {"type": "array", "items": {"type": "string"}, "description": "2-6 things the image model must never add (props, accessories, extra characters)."},
        "proportions": {"type": "string", "description": "Body proportions in words, always the project standard, e.g. '2.5-2.7 heads tall (Octopath Traveler 2 compact sprite proportions: head ~40% of height, sturdy compact torso, short arms and short legs)'."},
        "outfit": {"type": "array", "items": {"type": "string"}, "description": "2-6 garments, each with cut, material and colour (hex)."},
        "accessories": {"type": "array", "items": {"type": "string"}, "description": "0-4 accessories / held props, each with colour and which side it is on."},
        "palette": {"type": "array", "description": "6-10 named colours that make up the whole character.", "items": {
            "type": "object", "additionalProperties": False, "required": ["name", "hex"],
            "properties": {"name": {"type": "string"}, "hex": {"type": "string", "description": "#RRGGBB"}}}},
    },
}



def _fake(char: dict, idea: str) -> dict:
    return {
        "description": f"{char['name']}: {idea or 'a pixel-art game character'}",
        "key_features": ["consistent hair and outfit colours", "same silhouette in every frame", "signature item on the same side"],
        "forbidden": ["extra weapons", "hat or helmet", "extra characters"],
        "proportions": "2.5-2.7 heads tall (Octopath Traveler 2 compact sprite proportions: head ~40% of height, sturdy compact torso, short arms and short legs)",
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
    prompt = BIBLE_PROMPT.format(
        project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""),
        style=project.style_text, template_label=template.get("label", ""), template_desc=template.get("description", ""),
        name=char["name"], idea=idea or "(none)", world=_world_block(world),
    )
    if image:
        prompt += ("\nAn approved design picture of this character is attached. The bible MUST describe exactly what it shows: "
                   "outfit, accessories, hair, proportions, and every colour (estimate each hex from the picture). "
                   "Do not invent items that are not in the picture.\n")
    data = codex.ask_json("bible.draft", prompt, BIBLE_SCHEMA, timeout, image)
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
    prompt = SPLIT_PROMPT.format(
        project_name=project.cfg.get("name", project.id), project_desc=project.cfg.get("description", ""),
        style=project.style_text, limit=limit, text=text, world=_world_block(world),
        templates="\n".join(f"- {k}: {t.get('label', '')} ({t.get('description', '')})" for k, t in templates.items()),
    )
    return codex.ask_json("roster.split", prompt, _split_schema(list(templates)), timeout)["characters"][:limit]
