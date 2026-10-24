"""Redraw clips with rework hints: the listed candidates are rejected with their tags (the next prompt carries the matching
corrections), then every listed spec gets new draws, 3 workers in parallel.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_redraw.py <cand>=<tag>[+<tag>] ... [--spec=<id>,<id>] [--n=2]
    (tags: a REJECT_TAGS label or an ALIAS key, e.g. 224=swap 246=big)
"""
import os
import sys
import time

os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, ".")
from pixelpipe.workbench import get_workbench  # noqa: E402

# ASCII names for the reject tags (Windows shells mangle CJK arguments)
ALIAS = {"big": "画大了", "swap": "换人了", "scale": "比例不对", "prop": "道具错", "stomp": "像踏步", "jerky": "不顺"}

if __name__ == "__main__":
    n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 2)
    wb = get_workbench("echo")
    specs = {int(x) for a in sys.argv if a.startswith("--spec=") for x in a[7:].split(",")}
    for a in sys.argv[1:]:
        if "=" in a and not a.startswith("--"):
            cid, tags = a.split("=")
            c = wb.candidate(int(cid))
            if c["status"] == "pending":
                wb.reject(c["id"], [ALIAS.get(t, t) for t in tags.split("+")])
            specs.add(c["spec_id"])
    for s in sorted(specs):
        wb.draw(s, n)
    while wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]:
        time.sleep(20)
    for s in sorted(specs):
        for c in wb.list_candidates(s):
            print("RES", s, c["id"], c["status"], (c["report"] or {}).get("overall"), flush=True)
    print("done", flush=True)
