"""Generation adapter prototype: call `codex exec` for image generation only.

- read-only sandbox (Codex must not run commands; the Windows sandbox is broken here)
- hard timeout, process tree killed on expiry
- thread_id from the JSONL `thread.started` event -> collect PNGs from
  $CODEX_HOME/generated_images/<thread_id>/ and copy them into the run folder

Usage: python run_codex.py <prompt.md> --image a.png --image b.png [--timeout 300]
"""
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path

CODEX_HOME = Path(os.environ.get("CODEX_HOME", Path.home() / ".codex"))


def quota_snapshot(session_file: Path | None = None) -> dict | None:
    """Latest `rate_limits` from Codex session logs (primary = 5h, secondary = 7d).
    With no file given, use the most recently written session of any thread."""
    files = (
        [session_file]
        if session_file
        else sorted((CODEX_HOME / "sessions").rglob("*.jsonl"), key=lambda p: p.stat().st_mtime, reverse=True)[:5]
    )
    for f in files:
        last = None
        for line in f.read_text(encoding="utf-8", errors="ignore").splitlines():
            if '"rate_limits"' in line:
                last = line
        if last:
            e = json.loads(last)
            rl = e.get("payload", {}).get("rate_limits") or {}
            return {
                "at": e.get("timestamp"),
                "five_hour_pct": (rl.get("primary") or {}).get("used_percent"),
                "weekly_pct": (rl.get("secondary") or {}).get("used_percent"),
                "source": f.name,
            }
    return None


def kill_tree(pid: int) -> None:
    if sys.platform == "win32":
        subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True)
    else:
        os.kill(pid, 9)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("prompt", type=Path)
    ap.add_argument("--image", type=Path, action="append", default=[])
    ap.add_argument("--timeout", type=int, default=300)
    ap.add_argument("--workdir", type=Path, default=Path(__file__).resolve().parents[2])
    ap.add_argument("--runs", type=Path, default=Path(__file__).parent / "runs")
    ap.add_argument("--tag", default="")
    args = ap.parse_args()

    run_dir = args.runs / (datetime.now().strftime("%Y%m%d-%H%M%S") + (f"-{args.tag}" if args.tag else ""))
    run_dir.mkdir(parents=True)
    prompt = args.prompt.read_text(encoding="utf-8")
    shutil.copy(args.prompt, run_dir / "prompt.md")

    codex = shutil.which("codex") or shutil.which("codex.cmd")
    cmd = [codex, "exec", "-C", str(args.workdir), "-s", "read-only", "--json", "--skip-git-repo-check"]
    for img in args.image:
        cmd += ["-i", str(img.resolve())]
    cmd += ["-"]  # prompt from stdin

    quota_before = quota_snapshot()
    t0 = time.time()
    events_path = run_dir / "events.jsonl"
    with open(events_path, "w", encoding="utf-8") as ev, open(run_dir / "stderr.txt", "w", encoding="utf-8") as er:
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=ev, stderr=er, text=True, encoding="utf-8")
        proc.stdin.write(prompt)
        proc.stdin.close()
        try:
            proc.wait(timeout=args.timeout)
            status = "exited"
        except subprocess.TimeoutExpired:
            kill_tree(proc.pid)
            status = "timeout"
    elapsed = time.time() - t0

    thread_id, commands = None, 0
    for line in events_path.read_text(encoding="utf-8").splitlines():
        try:
            e = json.loads(line)
        except json.JSONDecodeError:
            continue
        if e.get("type") == "thread.started":
            thread_id = e.get("thread_id")
        if e.get("item", {}).get("type") == "command_execution" and e.get("type") == "item.started":
            commands += 1

    images = []
    if thread_id:
        src = CODEX_HOME / "generated_images" / thread_id
        for i, p in enumerate(sorted(src.glob("*.png"), key=lambda p: p.stat().st_mtime), 1):
            dst = run_dir / f"raw_{i}.png"
            shutil.copy(p, dst)
            images.append(str(dst))

    session = next((CODEX_HOME / "sessions").rglob(f"*{thread_id}*.jsonl"), None) if thread_id else None
    quota_after = quota_snapshot(session) if session else None

    meta = {
        "status": status,
        "quota_before": quota_before,
        "quota_after": quota_after,
        "returncode": proc.returncode,
        "elapsed_s": round(elapsed, 1),
        "thread_id": thread_id,
        "images": images,
        "commands_attempted": commands,
        "prompt_sha1": hashlib.sha1(prompt.encode()).hexdigest()[:12],
        "inputs": [str(p) for p in args.image],
        "codex_version": subprocess.run([codex, "--version"], capture_output=True, text=True).stdout.strip(),
    }
    (run_dir / "meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    print(json.dumps(meta, indent=2))


if __name__ == "__main__":
    main()
