"""Google Flow points: the balance last seen and what this tool spent (handbook §123).

Flow bills points per generation (Omni 1.1 Flash, 4 s: 7). The balance is read from Flow's account popup by the Flow server (scripts/flow/server.mjs):
after every video job (the job's own session) and on demand (`refresh`). One JSON line per event in backend/local/flow_points.jsonl, like
the Nano Banana usage log.
"""
from __future__ import annotations

import json
from datetime import datetime, timedelta, timezone
from pathlib import Path

LOG = Path(__file__).resolve().parents[1] / "local" / "flow_points.jsonl"


def _append(row: dict) -> None:
    LOG.parent.mkdir(parents=True, exist_ok=True)
    with open(LOG, "a", encoding="utf-8") as f:
        f.write(json.dumps({"at": datetime.now(timezone.utc).isoformat(timespec="seconds"), **row}) + "\n")


def record_job(gen_id: int, cost: int | None, balance: int | None, account: str = "primary") -> None:
    """A finished video job: its cost (as the settings popup announced it) and the balance read afterwards."""
    _append({"kind": "job", "gen_id": gen_id, "cost": cost, "balance": balance, "account": account})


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


def snapshot(account: str = "primary") -> dict:
    """{balance, at (when it was read), last_cost, spent: {day, week, total}, jobs} — balance None until it was read once."""
    rows = [row for row in _rows() if row.get("account", "primary") == account]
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


def refresh(timeout_s: int = 90) -> int | None:
    """Reads the balance from Flow now (a tab of the Flow server, ~4 s)."""
    from . import videojob
    if videojob.REAL:   # the balance is read from the old resident browser, which real mode never opens (it would only get flagged)
        raise RuntimeError("真实浏览器模式不读余额（FLOW_MODE=real）；点数以 Flow 页面里显示的为准")
    with videojob.call("/balance", timeout_s=timeout_s) as r:
        res = json.loads(r.read())
    if not res.get("ok"):
        raise RuntimeError(res.get("error", "failed"))
    if res.get("balance") is not None:
        record_balance(res["balance"])
    return res.get("balance")
