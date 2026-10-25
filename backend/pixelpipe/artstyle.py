"""Art style agent (handbook §58): reads the world text and writes down the project's overall look.

The style is a result of analysing the world, not a preset: one Codex call returns the style words, camera, palette mood, reserved
colours and what to avoid. The workbench stores it in `local/art_style.json`; the user reads it and either keeps or re-analyses.
Technical production specs (cell, heights, sheet layout) are not part of it; they live in project.json.
"""
from __future__ import annotations

import os

from .agent import _world_block
from .agentrun import run_json
from .config import Project

SCHEMA = {
    "type": "object", "additionalProperties": False,
    "required": ["summary", "style_words", "view", "palette", "reserved_colors", "avoid"],
    "properties": {
        "summary": {"type": "string", "description": "2-4 sentences: the overall look of this world and why, in the world's own language"},
        "style_words": {"type": "array", "items": {"type": "string"}, "description": "5-10 short descriptors of the painting style (shape language, linework, shading, mood)"},
        "view": {"type": "string", "description": "camera angle the game should use and how characters stand in it, plain words"},
        "palette": {"type": "string", "description": "overall colour mood: dominant hues, light, contrast, in plain words"},
        "reserved_colors": {"type": "array", "description": "colours that carry meaning in this world and must be kept for it (empty when none)",
                            "items": {"type": "object", "additionalProperties": False, "required": ["name", "look", "only_for"],
                                      "properties": {"name": {"type": "string"}, "look": {"type": "string"}, "only_for": {"type": "string"}}}},
        "avoid": {"type": "array", "items": {"type": "string"}, "description": "looks that would break this world"},
    },
}

PROMPT = """You are the art director for a pixel-art game. Do NOT run shell commands or read files. Answer only with the JSON object.

Project: {name}
{world}
Task: from the world text above, decide the overall art style of the game: the look of the whole world, not production numbers.
Do not mention pixel sizes, frame cells, sheet layouts or palette counts. Base every choice on what the world text says (its races,
places, magic, mood); do not fall back on generic fantasy. Write in the language of the world text, in plain words a non-artist can follow."""


def analyze(project: Project, world: str, timeout: int = 900) -> dict:
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        return {"summary": "offline style", "style_words": ["fake style"], "view": "three-quarter top-down", "palette": "muted",
                "reserved_colors": [], "avoid": []}
    return run_json(PROMPT.format(name=project.cfg.get("name", project.id), world=_world_block(world)), SCHEMA, timeout, effort="max")
