"""Redraw the plaza NPCs' idle clips (4 directions) at the walk cycles' size, 3 draws in parallel.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_npc_idles.py [draws_per_cell=2]
"""
import os
import sys
import time

os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench  # noqa: E402

NPCS = ["human_mage", "human_knight", "beastfolk_cat", "beastfolk_fox"]

if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 2
    wb = get_workbench("echo")
    for cid in NPCS:
        for s in wb.db.all("SELECT id FROM specs WHERE character_id = ? AND clip = 'idle'", cid):
            wb.draw(s["id"], n)
    while wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]:
        time.sleep(20)
    print("done", flush=True)
