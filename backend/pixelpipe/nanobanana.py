"""Generation adapter: Nano Banana through the Antigravity CLI (`agy`, the user's Google subscription).

`agy -p` runs one headless agent turn; the agent's built-in `generate_image` tool (Nano Banana) takes a prompt, an aspect
ratio and reference image paths, and saves a JPG under ~/.gemini/antigravity-cli/brain/<conversation_id>/. The picture is
copied into the run folder as PNG so the rest of the pipeline is unchanged.

Antigravity keeps its quota server-side (no file, no headless command), so `usage()` reports what this tool spent
(calls and tokens in the last 5 hours / 7 days) from a local log.
"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import time
from datetime import datetime, timedelta, timezone
from pathlib import Path

from PIL import Image

AGY_HOME = Path(os.environ.get("AGY_HOME", Path.home() / ".gemini" / "antigravity-cli"))
USAGE_LOG = Path(__file__).resolve().parents[2] / "local" / "nanobanana_usage.jsonl"
MODEL = os.environ.get("PIXELPIPE_AGY_MODEL", "gemini-3.8-flash-low")   # only routes one tool call: the cheapest model is enough

HEADER = ("Call your generate_image tool exactly ONCE, then reply \"done\" and stop. Arguments: ImagePaths = {paths} "
          "(reference images, in this order), AspectRatio = \"{aspect}\", ImageName = \"pixelpipe_sheet\", and as Prompt the text "
          "below, unchanged. Do not run any other tool, do not read or write files.")


def available() -> bool:
    return bool(shutil.which("agy"))


def _strip_codex_header(prompt: str) -> str:
    # the Codex header talks about "your built-in image generation tool"; this adapter states its own call instead
    lines = prompt.splitlines()
    while lines and (lines[0].startswith(("Call your built-in", "The generated image may not", "Do NOT run any shell")) or not lines[0].strip()):
        lines.pop(0)
    return "\n".join(lines)


def generate(prompt: str, images: list[Path], run_dir: Path, timeout: int, workdir: Path, aspect: str = "3:2") -> dict:
    if os.environ.get("PIXELPIPE_DISABLE_GENERATION"):
        raise RuntimeError("real image generation is disabled (PIXELPIPE_DISABLE_GENERATION)")
    agy = shutil.which("agy")
    if not agy:
        raise RuntimeError("agy (Antigravity CLI) not found on PATH")
    run_dir.mkdir(parents=True, exist_ok=True)
    body = _strip_codex_header(prompt)
    (run_dir / "prompt.md").write_text(body, encoding="utf-8")
    from .generation import record_inputs
    record_inputs(images, run_dir)
    paths = [str(Path(p).resolve()) for p in images]
    full = HEADER.format(paths=json.dumps(paths), aspect=aspect) + "\n\n" + body
    cmd = [agy, "-p", full, "--output-format", "stream-json", "--dangerously-skip-permissions", "--model", MODEL,
           "--print-timeout", f"{timeout}s"]
    t0 = time.time()
    with open(run_dir / "events.jsonl", "w", encoding="utf-8") as ev, open(run_dir / "stderr.txt", "w", encoding="utf-8") as er:
        proc = subprocess.Popen(cmd, stdout=ev, stderr=er, cwd=str(workdir), text=True, encoding="utf-8")
        try:
            proc.wait(timeout=timeout + 30)
            status = "done" if proc.returncode == 0 else "failed"
        except subprocess.TimeoutExpired:
            from .generation import _kill_tree
            _kill_tree(proc.pid)
            status = "timeout"

    conv, usage, tools = None, {}, 0
    for line in (run_dir / "events.jsonl").read_text(encoding="utf-8").splitlines():
        try:
            e = json.loads(line)
        except json.JSONDecodeError:
            continue
        body_e = e.get(e.get("event"), e) if isinstance(e.get(e.get("event")), dict) else e
        conv = body_e.get("conversation_id") or conv
        if e.get("event") == "step_update" and body_e.get("tool_name") == "generate_image" and body_e.get("tool_info"):
            tools += 1
        if e.get("event") == "result":
            usage = body_e.get("usage") or {}
            if body_e.get("status") != "SUCCESS":
                status = "failed"

    out = []
    if conv:
        src = AGY_HOME / "brain" / conv
        pics = sorted([p for p in src.glob("*") if p.suffix.lower() in (".jpg", ".jpeg", ".png", ".webp")], key=lambda p: p.stat().st_mtime)
        for i, p in enumerate(pics, 1):
            dst = run_dir / f"raw_{i}.png"
            Image.open(p).convert("RGB").save(dst)
            shutil.copy(p, run_dir / f"orig_{i}{p.suffix.lower()}")
            out.append(str(dst))
    meta = {
        "engine": "nanobanana",
        "status": status if out or status != "done" else "no_image",
        "returncode": proc.returncode,
        "elapsed_s": round(time.time() - t0, 1),
        "conversation_id": conv,
        "images": out,
        "tool_calls": tools,
        "usage": usage,
    }
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    _log({"at": datetime.now(timezone.utc).isoformat(timespec="seconds"), "status": meta["status"], "images": len(out),
          "elapsed_s": meta["elapsed_s"], "tokens": usage.get("total_tokens", 0)})
    return meta


def _log(row: dict) -> None:
    USAGE_LOG.parent.mkdir(parents=True, exist_ok=True)
    with open(USAGE_LOG, "a", encoding="utf-8") as f:
        f.write(json.dumps(row) + "\n")


def usage() -> dict:
    """Calls / images / tokens this tool spent in the last 5 hours and 7 days (Antigravity's own quota is server-side)."""
    now = datetime.now(timezone.utc)
    win = {"five_hour": now - timedelta(hours=5), "weekly": now - timedelta(days=7)}
    res = {k: {"calls": 0, "images": 0, "tokens": 0} for k in win}
    avg = []
    if USAGE_LOG.exists():
        for line in USAGE_LOG.read_text(encoding="utf-8").splitlines():
            try:
                r = json.loads(line)
                at = datetime.fromisoformat(r["at"])
            except (ValueError, KeyError):
                continue
            for k, since in win.items():
                if at >= since:
                    res[k]["calls"] += 1
                    res[k]["images"] += r.get("images", 0)
                    res[k]["tokens"] += r.get("tokens", 0)
            if r.get("images"):
                avg.append(r.get("elapsed_s", 0))
    return {**res, "avg_s": round(sum(avg[-20:]) / len(avg[-20:]), 1) if avg else None, "available": available()}
