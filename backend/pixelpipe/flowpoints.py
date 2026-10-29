"""Google Flow points: the balance last seen and what this tool spent (handbook §123).

Flow bills points per generation (Omni 1.1 Flash, 4 s: 7). The balance is read from Flow's account popup by scripts/flow/cli.mjs:
after every video job (the job's own session) and on demand (`refresh`). One JSON line per event in backend/local/flow_points.jsonl, like
the Nano Banana usage log.
"""
from __future__ import annotations

import json
import os
import subprocess
from datetime import datetime, timedelta, timezone
from pathlib import Path

from .config import REPO_ROOT

LOG = Path(__file__).resolve().parents[1] / "local" / "flow_points.jsonl"


def _append(row: dict) -> None:
    LOG.parent.mkdir(parents=True, exist_ok=True)
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(json.dumps({"at": datetime.now(timezone.utc).isoformat(timespec="seconds"), **row}) + "\n")


def record_job(gen_id: int, cost: int | None, balance: int | None) -> None:
    """A finished video job: its cost (as the settings popup announced it) and the balance read afterwards."""
    _append({"kind": "job", "gen_id": gen_id, "cost": cost, "balance": balance})


def record_balance(balance: int) -> None:
    _append({"kind": "balance", "balance": balance})


def _rows() -> list[dict]:
    if not LOG.exists():
        return []
    out = []
    for line in LOG.read_text(encoding="utf-8").splitlines():
        try:
            out.append(json.loads(line))
        except ValueError:
            continue
    return out


def snapshot() -> dict:
    """{balance, at (when it was read), last_cost, spent: {day, week, total}, jobs} — balance None until it was read once."""
    rows = _rows()
    now = datetime.now(timezone.utc)
    spent = {"day": 0, "week": 0, "total": 0}
    jobs = 0
    last_cost = None
    for r in rows:
        if r.get("kind") != "job" or not r.get("cost"):
            continue
        jobs += 1
        last_cost = r["cost"]
        spent["total"] += r["cost"]
        try:
            at = datetime.fromisoformat(r["at"])
        except (ValueError, KeyError):
            continue
        if at >= now - timedelta(days=1):
            spent["day"] += r["cost"]
        if at >= now - timedelta(days=7):
            spent["week"] += r["cost"]
    seen = [r for r in rows if r.get("balance") is not None]
    last = seen[-1] if seen else None
    return {"balance": last["balance"] if last else None, "at": last["at"] if last else None, "last_cost": last_cost, "spent": spent, "jobs": jobs}


def refresh(timeout_s: int = 90, slot: int = 0) -> int | None:
    """Reads the balance from Flow now (opens a headless session, ~4 s). The caller holds the Flow slot (videojob.flow_slot)."""
    p = subprocess.run(["node", str(REPO_ROOT / "scripts" / "flow" / "cli.mjs"), "balance"], capture_output=True, text=True, encoding="utf-8",
                       cwd=str(REPO_ROOT), timeout=timeout_s, env={**os.environ, "FLOW_SLOT": str(slot)})
    try:
        res = json.loads(p.stdout.strip().splitlines()[-1])
    except (IndexError, ValueError):
        raise RuntimeError(f"no verdict from the flow script (exit {p.returncode})")
    if not res.get("ok"):
        raise RuntimeError(res.get("error", "failed"))
    if res.get("balance") is not None:
        record_balance(res["balance"])
    return res.get("balance")
