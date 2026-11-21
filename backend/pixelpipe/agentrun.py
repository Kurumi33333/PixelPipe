"""The one place that calls the text agent (Codex CLI): prompt in, JSON out, validated against a schema.

Every text/agent call in the backend goes through `run_json`, so the model, reasoning effort, sandbox, timeout and error
messages stay identical everywhere. Image generation lives in generation.py and is not touched here.
"""
from __future__ import annotations

import json
import shutil
import subprocess
import tempfile
from pathlib import Path

from .config import REPO_ROOT

CODEX_MODEL = "gpt-6-luna"
CODEX_MAX_EFFORT = "max"
AGENT_EFFORT = "high"


class AgentError(RuntimeError):
    """The agent could not be reached or did not answer."""


def run_json(prompt: str, schema: dict, timeout: int = 600, image: Path | None = None, effort: str = AGENT_EFFORT) -> dict:
    """Run `codex exec` read-only with `schema` as the output schema and return the parsed final answer."""
    codex = shutil.which("codex") or shutil.which("codex.cmd")
    if not codex:
        raise AgentError("codex CLI not found on PATH")
    with tempfile.TemporaryDirectory(prefix="pixelpipe-agent-") as tmp:
        schema_file, out = Path(tmp) / "schema.json", Path(tmp) / "out.json"
        schema_file.write_text(json.dumps(schema), encoding="utf-8")
        cmd = [codex, "exec", "-C", str(REPO_ROOT), "-s", "read-only", "--skip-git-repo-check", "--ephemeral",
               "-m", CODEX_MODEL, "-c", f'model_reasoning_effort="{effort}"',
               "--output-schema", str(schema_file), "-o", str(out)]
        if image:
            cmd += ["-i", str(Path(image).resolve())]
        try:
            subprocess.run(cmd + ["-"], input=prompt, text=True, encoding="utf-8", capture_output=True, timeout=timeout, check=False)
        except subprocess.TimeoutExpired as e:
            raise AgentError("agent timed out") from e
        if not out.exists():
            raise AgentError("agent produced no answer")
        try:
            return json.loads(out.read_text(encoding="utf-8"))
        except json.JSONDecodeError as e:
            raise AgentError("agent answer is not valid JSON") from e
