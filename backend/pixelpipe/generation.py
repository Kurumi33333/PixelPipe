"""Generation adapter: Codex CLI built-in image generation (handbook §5.4).

- read-only sandbox (Codex must not run commands), hard timeout, process tree killed
- thread_id from the JSONL `thread.started` event -> PNGs from
  $CODEX_HOME/generated_images/<thread_id>/ are copied into the run folder
- 5h / weekly quota snapshots before and after (§5.2)
- quota guard: refuse to start once weekly usage reaches PIXELPIPE_WEEKLY_LIMIT_PCT (§9.3)

Swap this module to use another image backend; the rest of the pipeline only needs
`generate(prompt, images, run_dir, timeout) -> dict(meta with 'images')`.
"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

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
    return float(os.environ.get("PIXELPIPE_WEEKLY_LIMIT_PCT", "85"))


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


def generate(prompt: str, images: list[Path], run_dir: Path, timeout: int, workdir: Path) -> dict:
    quota_guard()  # re-checked per call: a long fill can cross the limit midway
    if os.environ.get("PIXELPIPE_DISABLE_GENERATION"):
        # Safety net for tests / e2e: never spend real quota unless generation is stubbed.
        raise RuntimeError("real image generation is disabled (PIXELPIPE_DISABLE_GENERATION)")
    run_dir.mkdir(parents=True, exist_ok=True)
    (run_dir / "prompt.md").write_text(prompt, encoding="utf-8")
    codex = shutil.which("codex") or shutil.which("codex.cmd")
    if not codex:
        raise RuntimeError("codex CLI not found on PATH")
    cmd = [codex, "exec", "-C", str(workdir), "-s", "read-only", "--json", "--skip-git-repo-check"]
    for img in images:
        cmd += ["-i", str(Path(img).resolve())]
    cmd += ["-"]

    before = quota_snapshot()
    t0 = time.time()
    events = run_dir / "events.jsonl"
    with open(events, "w", encoding="utf-8") as ev, open(run_dir / "stderr.txt", "w", encoding="utf-8") as er:
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=ev, stderr=er, text=True, encoding="utf-8")
        proc.stdin.write(prompt)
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
    meta = {
        "status": status if out or status != "done" else "no_image",
        "returncode": proc.returncode,
        "elapsed_s": round(time.time() - t0, 1),
        "thread_id": thread_id,
        "images": out,
        "commands_attempted": commands,
        "quota_before": before,
        "quota_after": quota_snapshot(session) if session else None,
    }
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    from . import fakegen

    fakegen.record(run_dir, meta)  # no-op unless PIXELPIPE_RECORD_DIR is set
    return meta
