"""Art style agent (handbook §58): reads the world text and writes down the project's overall look.

The style is a result of analysing the world, not a preset: one Codex call returns the summary and style words only: no colours,
camera or restrictions. The workbench stores it in `local/art_style.json`; the user reads it and either keeps or re-analyses.
Technical production specs (cell, heights, sheet layout) are not part of it; they live in project.json.
"""
from __future__ import annotations

import os

from .agent import _world_block
from .agentrun import run_json
from .config import Project

SCHEMA = {
    "type": "object", "additionalProperties": False,
    "required": ["summary", "style_words"],
    "properties": {
        "summary": {"type": "string", "description": "2-4 sentences: the painting style of this world and why it suits it, in the world's own language"},
        "style_words": {"type": "array", "items": {"type": "string"}, "description": "5-10 short descriptors of the painting style: shape language, linework, shading, texture, overall feeling"},
    },
}

PROMPT = """You are the art director for a pixel-art game. Do NOT run shell commands or read files. Answer only with the JSON object.

Project: {name}
{world}
Task: from the world text above, describe the overall PAINTING STYLE of the game in a few plain sentences and a handful of style words.
Describe only how things are drawn (shape language, linework, shading, texture, overall feeling). Do NOT prescribe colours or a palette,
reserved colours, camera angle, sizes or sheet layouts, and do not list things to avoid: the image model should stay free to explore.
Base it on what the world text says (its mood, races, places); write in the language of the world text, in plain words a non-artist can follow."""


def analyze(project: Project, world: str, timeout: int = 900) -> dict:
    if os.environ.get("PIXELPIPE_FAKE_AGENT"):
        return {"summary": "offline style", "style_words": ["fake style"]}
    return run_json(PROMPT.format(name=project.cfg.get("name", project.id), world=_world_block(world)), SCHEMA, timeout, effort="max")
