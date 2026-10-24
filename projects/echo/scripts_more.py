"""Draw N more candidates for every walk / idle spec of the given characters:  scripts_more.py <n> <cid> ..."""
import os, sys, time
os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench
wb = get_workbench("echo"); n = int(sys.argv[1])
for cid in sys.argv[2:]:
    for s in wb.db.all("SELECT id FROM specs WHERE character_id = ? AND clip IN ('walk', 'idle')", cid):
        wb.draw(s["id"], n)
while wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]:
    time.sleep(20)
print("done", flush=True)
