"""Everything sent to Codex goes through pixelpipe/codex.py; text prompts live in prompts_agent.py."""
import ast
from pathlib import Path

import pytest

PKG = Path(__file__).resolve().parent.parent / "pixelpipe"
TRANSPORT = {"codex.py", "agentrun.py", "generation.py", "nanobanana.py", "fakegen.py"}
FORBIDDEN_MODULES = {"agentrun", "nanobanana"}
FORBIDDEN_CALLS = {("generation", "generate"), ("nanobanana", "generate"), ("agentrun", "run_json")}
PROMPT_HOMES = {"prompts.py", "prompts_agent.py", "prompt_common.py", "prompt_looks.py", "prompt_sheet.py", "prompt_motion.py"}
# long module-level string constants that predate the rule; may only shrink
# (not prompts: a JS starter file and the SQL schema)
LONG_TEXT_BASELINE: set[tuple[str, str]] = {("effects_custom.py", "BLANK"), ("store.py", "SCHEMA")}


def _modules():
    return [(p, ast.parse(p.read_text(encoding="utf-8"))) for p in sorted(PKG.rglob("*.py")) if "__pycache__" not in p.parts]


def test_no_direct_sends_outside_the_gateway():
    bad = []
    for p, tree in _modules():
        if p.name in TRANSPORT:
            continue
        for n in ast.walk(tree):
            if isinstance(n, ast.ImportFrom) and (n.module or "").split(".")[-1] in FORBIDDEN_MODULES:
                bad.append(f"{p.name}:{n.lineno} imports {n.module}")
            if isinstance(n, ast.Import) and any(a.name.split(".")[-1] in FORBIDDEN_MODULES for a in n.names):
                bad.append(f"{p.name}:{n.lineno} imports agentrun/nanobanana")
            if isinstance(n, ast.ImportFrom) and any(a.name in FORBIDDEN_MODULES for a in n.names):
                bad.append(f"{p.name}:{n.lineno} imports agentrun/nanobanana")
            if isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and isinstance(n.func.value, ast.Name):
                if (n.func.value.id, n.func.attr) in FORBIDDEN_CALLS:
                    bad.append(f"{p.name}:{n.lineno} calls {n.func.value.id}.{n.func.attr}")
    assert not bad, "send through codex.ask_json / codex.draw instead:\n" + "\n".join(bad)


def test_prompt_text_lives_in_the_prompt_modules():
    found = set()
    for p, tree in _modules():
        if p.name in PROMPT_HOMES:
            continue
        for n in tree.body:
            if isinstance(n, ast.Assign) and isinstance(n.value, ast.Constant) and isinstance(n.value.value, str) \
                    and len(n.value.value) > 400 and isinstance(n.targets[0], ast.Name):
                found.add((p.name, n.targets[0].id))
    assert found <= LONG_TEXT_BASELINE, f"move long prompt text to prompts_agent.py: {sorted(found - LONG_TEXT_BASELINE)}"


def test_every_registered_purpose_is_used_and_every_call_is_registered():
    from pixelpipe import codex
    used = set()
    for p, tree in _modules():
        if p.name == "codex.py":
            continue
        for n in ast.walk(tree):
            if isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and isinstance(n.func.value, ast.Name) \
                    and n.func.value.id == "codex" and n.func.attr in {"ask_json", "draw"} and n.args:
                a = n.args[0]
                if isinstance(a, ast.Constant):
                    used.add(a.value)
                elif isinstance(a, ast.IfExp):   # "a" if cond else "b"
                    used |= {c.value for c in (a.body, a.orelse) if isinstance(c, ast.Constant)}
    assert used <= set(codex.PURPOSES), sorted(used - set(codex.PURPOSES))
    assert set(codex.PURPOSES) <= used, f"registered but never used: {sorted(set(codex.PURPOSES) - used)}"


def test_unregistered_or_mismatched_purpose_is_refused():
    from pixelpipe import codex
    with pytest.raises(ValueError):
        codex.ask_json("nope", "x", {})
    with pytest.raises(ValueError):
        codex.ask_json("image.sheet", "x", {})
    with pytest.raises(ValueError):
        codex.draw("bible.draft", "x", [], Path("."), 1)


def test_draw_saves_the_chinese_reading_next_to_the_prompt(tmp_path, monkeypatch):
    """The origin dialog's 中文/English switch reads prompt_zh.md, written by codex.draw for any prompt compiled with prompts.text."""
    from pixelpipe import codex
    from pixelpipe.prompts import Seg, text, zh_of
    monkeypatch.setenv("PIXELPIPE_FAKE_GENERATION", "1")
    prompt = text([Seg("header", "头", "Call the tool.", "调用工具。", "x"), Seg("style", "风格", "- Style: pixel art.", "- 风格：像素画。", "x")])
    assert zh_of(prompt) and "像素画" in zh_of(prompt)
    codex.draw("image.sheet", prompt, [], tmp_path / "run", 5, "codex", fake="sheet")
    assert "像素画" in (tmp_path / "run" / "prompt_zh.md").read_text(encoding="utf-8")
    assert zh_of("never compiled here") is None
