"""The single entry for everything sent to Codex: text agent calls and image generation.

Rules (enforced by tests/test_codex_gateway.py):
  * Nothing outside this module calls `agentrun.run_json`, `generation.generate`, `nanobanana.generate` or `fakegen.*`.
  * Every call names a registered `purpose` (PURPOSES). A new kind of call = one new line here, so the list of what we
    send to Codex is always readable in one place.
  * Text prompts live in prompts_agent.py as named constants; image prompts are compiled in prompts.py.
  * The offline stand-in (fakegen), the engine check and the quota guard are applied here, once.
"""
from __future__ import annotations

import logging
from pathlib import Path

from . import agentrun, fakegen, generation
from .agentrun import AGENT_EFFORT, CODEX_MAX_EFFORT, AgentError
from .config import REPO_ROOT
from .generation import QuotaExceeded
from .prompts import zh_of

__all__ = ["PURPOSES", "AgentError", "QuotaExceeded", "CODEX_MAX_EFFORT", "AGENT_EFFORT", "ask_json", "draw", "preflight", "engine_usage"]

log = logging.getLogger("pixelpipe.codex")

PURPOSES: dict[str, str] = {
    # text agent (JSON out)
    "bible.draft": "character bible drafted from an idea",
    "roster.split": "split a pasted text into characters",
    "roster.plan": "plan roster additions/edits from the world documents",
    "roster.edit": "keep the world documents in step with a character/asset edit or delete",
    "effects.write": "write a pixelfx effect module",
    "effects.fix": "repair an effect module that does not load",
    "effects.review": "review an effect's contact sheet",
    # image generation
    "image.sheet": "character design sheet",
    "image.sheet_edit": "one change to an approved design sheet",
    "image.frame": "animation frame / view picture",
    "image.frame_edit": "one change to an approved candidate",
}


def _check(purpose: str, image: bool) -> None:
    if purpose not in PURPOSES:
        raise ValueError(f"unregistered Codex purpose {purpose!r} (add it to codex.PURPOSES)")
    if purpose.startswith("image.") != image:
        raise ValueError(f"{purpose!r} is {'not ' if image else ''}an image purpose")


def preflight(engine: str) -> str:
    """Validate the engine and, for Codex, stop early when the weekly quota is spent. Returns the engine."""
    if engine not in generation.ENGINES:
        raise ValueError(f"unknown engine {engine}")
    if engine == "codex" and not fakegen.enabled():
        generation.quota_guard()
    return engine


def engine_usage() -> dict:
    """How much the alternative image engine has been used (shown on the status bar)."""
    from . import nanobanana
    return nanobanana.usage()


def ask_json(purpose: str, prompt: str, schema: dict, timeout: int = 600, image: Path | None = None,
             effort: str = AGENT_EFFORT) -> dict:
    """Text agent: send `prompt`, get the answer as JSON validated against `schema`."""
    _check(purpose, image=False)
    log.info("codex text %s (%d chars)", purpose, len(prompt))
    return agentrun.run_json(prompt, schema, timeout, image, effort)


def draw(purpose: str, prompt: str, refs: list[Path], run_dir: Path, timeout: int, engine: str = "codex", *,
         fake: str = "frame", native_height: int | None = None, sheet_figures: int = 4) -> dict:
    """Image generation: returns the run meta. `fake` picks the offline stand-in ("sheet" or "frame")."""
    _check(purpose, image=True)
    log.info("codex image %s engine=%s refs=%d (%d chars)", purpose, engine, len(refs), len(prompt))
    zh = zh_of(prompt)
    if zh:   # the Chinese reading rides next to prompt.md so the origin dialog can switch language
        run_dir.mkdir(parents=True, exist_ok=True)
        (run_dir / "prompt_zh.md").write_text(zh, encoding="utf-8")
    if fakegen.enabled():
        if fake == "sheet":
            return fakegen.generate_sheet(prompt, run_dir, sheet_figures)
        return fakegen.generate(prompt, [], run_dir, timeout, REPO_ROOT, native_height=native_height or 66)
    return generation.generate(prompt, refs, run_dir, timeout, REPO_ROOT, engine=engine)
