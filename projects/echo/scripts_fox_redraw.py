"""Redraw the fox illusionist's walk and idle clips at the other NPCs' size: its first set came out ~110 px tall, ~1.5x finer
than everyone else. Unused drafts are rejected with the 画大了 tag, so the next draws carry the "draw small" correction.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_fox_redraw.py [draws_per_cell=3]
"""
import os
import sys
import time

os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench  # noqa: E402

if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 3
    wb = get_workbench("echo")
    specs = wb.db.all("SELECT id FROM specs WHERE character_id = 'beastfolk_fox' AND clip IN ('walk', 'idle')")
    for s in specs:
        for c in wb.list_candidates(s["id"]):
            if c["status"] == "pending":
                wb.reject(c["id"], ["画大了"])
        wb.draw(s["id"], n)
    while wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]:
        time.sleep(20)
    for s in specs:
        for c in wb.list_candidates(s["id"]):
            r = c["report"] or {}
            print("RES", s["id"], c["id"], c["status"], r.get("overall"), flush=True)
    print("done", flush=True)
