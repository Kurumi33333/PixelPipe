"""Head-to-head: draw the same specs with Nano Banana (Antigravity), 3 workers in parallel, then list gate verdicts.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_nano.py --spec=267,269 --n=3
"""
import os, sys, time
os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench  # noqa: E402

if __name__ == "__main__":
    n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 3)
    specs = [int(x) for a in sys.argv if a.startswith("--spec=") for x in a[7:].split(",")]
    wb = get_workbench("echo")
    gids = [g for s in specs for g in wb.draw(s, n, "nanobanana")]
    while any(wb.db.one("SELECT status FROM generations WHERE id=?", g)["status"] in ("queued", "running") for g in gids):
        time.sleep(10)
    for s in specs:
        for c in wb.list_candidates(s):
            if c.get("engine") == "nanobanana":
                g = (c.get("report") or {}).get("gates", {})
                print("RES", s, c["id"], c["status"], (c.get("report") or {}).get("overall"), {k: v.get("verdict") for k, v in g.items()})
    print("done")
