"""Generation adapter: Codex CLI built-in image generation (handbook §5.4).

- read-only sandbox (Codex must not run commands), hard timeout, process tree killed
- thread_id from the JSONL `thread.started` event -> PNGs from
  $CODEX_HOME/generated_images/<thread_id>/ are copied into the run folder
- 5h / weekly quota snapshots before and after (§5.2)
- quota guard: refuse to start once weekly usage reaches PIXELPIPE_WEEKLY_LIMIT_PCT (§9.3)

Other backends plug in through `engine` (`flow`: Google Flow Nano Banana 3 via `videojob.run_flow_images`); the rest of the pipeline only
needs `generate(prompt, images, run_dir, timeout, workdir, engine) -> dict(meta with 'images')`.
"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

from .agentrun import CODEX_MAX_EFFORT, CODEX_MODEL
from .prompts_agent import VERBATIM

CODEX_HOME = Path(os.environ.get("CODEX_HOME", Path.home() / ".codex"))


def quota_snapshot(session_file: Path | None = None) -> dict | None:
    sessions = CODEX_HOME / "sessions"
    if session_file:
        files = [session_file]
    elif sessions.exists():
        files = sorted(sessions.rglob("*.jsonl"), key=lambda p: p.stat().st_mtime, reverse=True)[:5]
    else:
        return None
    for f in files:
        last = None
        for line in f.read_text(encoding="utf-8", errors="ignore").splitlines():
            if '"rate_limits"' in line:
                last = line
        if last:
            e = json.loads(last)
            rl = e.get("payload", {}).get("rate_limits") or {}
            return {"at": e.get("timestamp"),
                    "five_hour_pct": (rl.get("primary") or {}).get("used_percent"),
                    "weekly_pct": (rl.get("secondary") or {}).get("used_percent")}
    return None


class QuotaExceeded(RuntimeError):
    pass


def weekly_limit_pct() -> float:
    return float(os.environ.get("PIXELPIPE_WEEKLY_LIMIT_PCT", "95"))


def quota_guard() -> None:
    """Raise QuotaExceeded when the weekly window is at or over the limit. Unknown usage
    (no session log yet) does not block: the first real call is what creates the log."""
    q = quota_snapshot()
    pct = q and q.get("weekly_pct")
    if pct is not None and pct >= weekly_limit_pct():
        raise QuotaExceeded(f"每周额度已用 {pct:g}%，达到上限 {weekly_limit_pct():g}%，已暂停生图"
                            "（调整 PIXELPIPE_WEEKLY_LIMIT_PCT 可放宽）")


def _kill_tree(pid: int) -> None:
    if sys.platform == "win32":
        subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True)
    else:
        os.kill(pid, 9)


ENGINES = ("codex", "flow")




def _body(prompt: str) -> str:
    """The prompt templates start with a header addressed to the agent; the image tool is to receive only what follows it."""
    return prompt.split("\n\n", 1)[1].strip() if prompt.startswith("Call your built-in") and "\n\n" in prompt else prompt.strip()


def _js_arg(src: str) -> str:
    """The value after `prompt:` in the agent's JavaScript call: a JSON-style "string" or a `template literal`."""
    src = src.lstrip()
    if src.startswith("`"):
        out, i = [], 1
        while i < len(src) and src[i] != "`":
            if src[i] == "\\" and i + 1 < len(src):
                i += 1
            out.append(src[i])
            i += 1
        return "".join(out)
    return json.JSONDecoder().raw_decode(src)[0]


def sent_prompts(session: Path | None) -> list[str]:
    """What the image tool really received: the `prompt` argument of every imagegen call in the Codex session log."""
    out: list[str] = []
    if not session:
        return out
    for line in session.read_text(encoding="utf-8", errors="replace").splitlines():
        if "image_gen__imagegen" not in line:
            continue
        try:
            p = json.loads(line).get("payload", {})
            inp = p.get("input", "") if p.get("type") == "custom_tool_call" else ""
            out.append(_js_arg(inp[inp.index("prompt:") + 7:]))
        except (ValueError, AttributeError):
            continue
    return out


def salvage(run_dir: Path, started_at: float | None) -> dict | None:
    """Pick up a draw whose Codex run outlived the backend (restart mid-draw): its pictures are already in generated_images."""
    events = run_dir / "events.jsonl"
    if not events.is_file():
        return None
    thread_id = None
    for line in events.read_text(encoding="utf-8").splitlines():
        try:
            e = json.loads(line)
        except json.JSONDecodeError:
            continue
        if e.get("type") == "thread.started":
            thread_id = e.get("thread_id")
    src = CODEX_HOME / "generated_images" / thread_id if thread_id else None
    pngs = sorted(src.glob("*.png"), key=lambda p: p.stat().st_mtime) if src and src.is_dir() else []
    if not pngs:
        return None
    out = []
    for i, p in enumerate(pngs, 1):
        dst = run_dir / f"raw_{i}.png"
        shutil.copy(p, dst)
        out.append(str(dst))
    session = next((CODEX_HOME / "sessions").rglob(f"*{thread_id}*.jsonl"), None)
    sent = sent_prompts(session)
    prompt_file = run_dir / "prompt.md"
    meta = {
        "engine": "codex", "status": "done", "returncode": None, "salvaged": True,
        "elapsed_s": round(pngs[-1].stat().st_mtime - started_at, 1) if started_at else None,
        "thread_id": thread_id, "images": out, "commands_attempted": 0, "sent_prompts": sent,
        "prompt_verbatim": bool(sent) and prompt_file.is_file() and all(x.strip() == _body(prompt_file.read_text(encoding="utf-8")) for x in sent),
        "quota_before": None, "quota_after": quota_snapshot(session) if session else None,
    }
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    return meta


def record_inputs(images: list[Path], run_dir: Path) -> None:
    """Keep a copy of every picture sent along with the prompt (run_dir/inputs/NN_<name>) so the UI can show exactly what the model was given (§344)."""
    d = run_dir / "inputs"
    d.mkdir(parents=True, exist_ok=True)
    for old in d.iterdir():
        old.unlink()
    for i, img in enumerate(images, 1):
        src = Path(img)
        if src.is_file():
            shutil.copy(src, d / f"{i:02d}_{src.name}")


def generate(prompt: str, images: list[Path], run_dir: Path, timeout: int, workdir: Path, engine: str = "codex") -> dict:
    if engine == "flow":
        if os.environ.get("PIXELPIPE_DISABLE_GENERATION"):
            raise RuntimeError("real image generation is disabled (PIXELPIPE_DISABLE_GENERATION)")
        from . import videojob
        from .flow_image_options import FlowImageOptions

        run_dir.mkdir(parents=True, exist_ok=True)
        body = _body(prompt)
        prompt_file = run_dir / "prompt.md"
        prompt_file.write_text(body, encoding="utf-8")
        record_inputs(images, run_dir)
        t0 = time.time()
        err: str | None = None
        result: dict = {}
        try:
            result = videojob.run_flow_images(
                images,
                prompt_file,
                run_dir / "raw_1.png",
                lambda *_: None,
                count=1,
                options=FlowImageOptions(),
            )
        except videojob.FlowFailed as e:
            err = str(e)
        out = [str(p) for p in sorted(run_dir.glob("raw_*")) if p.suffix.lower() in (".png", ".jpg", ".webp")]
        meta = {
            "engine": "flow",
            "status": "done" if out else "failed",
            "error": err,
            "elapsed_s": round(time.time() - t0, 1),
            "images": out,
            "sent_prompts": [result.get("sent_prompt") or body],
            "prompt_verbatim": True,
            "settings": result.get("settings"),
            "flow_points": {"cost": result.get("cost")},
        }
        (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
        return meta
    if engine != "codex":
        raise ValueError(f"unknown engine {engine}")
    quota_guard()  # re-checked per call: a long fill can cross the limit midway
    if os.environ.get("PIXELPIPE_DISABLE_GENERATION"):
        # Safety net for tests / e2e: never spend real quota unless generation is stubbed.
        raise RuntimeError("real image generation is disabled (PIXELPIPE_DISABLE_GENERATION)")
    run_dir.mkdir(parents=True, exist_ok=True)
    (run_dir / "prompt.md").write_text(prompt, encoding="utf-8")
    record_inputs(images, run_dir)
    codex = shutil.which("codex") or shutil.which("codex.cmd")
    if not codex:
        raise RuntimeError("codex CLI not found on PATH")
    cmd = [codex, "exec", "-C", str(workdir), "-s", "read-only", "--json", "--skip-git-repo-check",
           "-m", CODEX_MODEL, "-c", f'model_reasoning_effort="{CODEX_MAX_EFFORT}"']
    for img in images:
        cmd += ["-i", str(Path(img).resolve())]
    cmd += ["-"]

    before = quota_snapshot()
    t0 = time.time()
    events = run_dir / "events.jsonl"
    with open(events, "w", encoding="utf-8") as ev, open(run_dir / "stderr.txt", "w", encoding="utf-8") as er:
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=ev, stderr=er, text=True, encoding="utf-8")
        proc.stdin.write(VERBATIM.format(body=_body(prompt)))
        proc.stdin.close()
        try:
            proc.wait(timeout=timeout)
            status = "done" if proc.returncode == 0 else "failed"
        except subprocess.TimeoutExpired:
            _kill_tree(proc.pid)
            status = "timeout"

    thread_id, commands = None, 0
    for line in events.read_text(encoding="utf-8").splitlines():
        try:
            e = json.loads(line)
        except json.JSONDecodeError:
            continue
        if e.get("type") == "thread.started":
            thread_id = e.get("thread_id")
        if e.get("type") == "item.started" and e.get("item", {}).get("type") == "command_execution":
            commands += 1

    out = []
    if thread_id:
        src = CODEX_HOME / "generated_images" / thread_id
        for i, p in enumerate(sorted(src.glob("*.png"), key=lambda p: p.stat().st_mtime), 1):
            dst = run_dir / f"raw_{i}.png"
            shutil.copy(p, dst)
            out.append(str(dst))
    session = next((CODEX_HOME / "sessions").rglob(f"*{thread_id}*.jsonl"), None) if thread_id else None
    sent = sent_prompts(session)
    meta = {
        "engine": "codex",
        "status": status if out or status != "done" else "no_image",
        "returncode": proc.returncode,
        "elapsed_s": round(time.time() - t0, 1),
        "thread_id": thread_id,
        "images": out,
        "commands_attempted": commands,
        "sent_prompts": sent,
        "prompt_verbatim": bool(sent) and all(x.strip() == _body(prompt) for x in sent),
        "quota_before": before,
        "quota_after": quota_snapshot(session) if session else None,
    }
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    from . import fakegen

    fakegen.record(run_dir, meta)  # no-op unless PIXELPIPE_RECORD_DIR is set
    return meta
