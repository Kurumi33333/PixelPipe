"""Second batch of townsfolk: a blacksmith and a grandmother (design sheet first, then 4-direction walk and idle clips at the plaza NPCs'
size). Two stages, because a sheet has to be approved before the clips are drawn from it:

    cd backend && .venv/Scripts/python ../projects/echo/scripts_villagers2.py sheets [n=3]
    cd backend && .venv/Scripts/python ../projects/echo/scripts_villagers2.py clips <cid>=<sheet_id> ... [--n=2]
"""
import os
import sys
import time

os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench  # noqa: E402

PROPORTIONS = "About four heads tall, with a slightly oversized head, compact torso, short limbs, small hands and feet (same chibi build as the other townsfolk)."
VILLAGERS = [
    dict(id="villager_smith", name="铁匠", template="main_character", idea="the village blacksmith",
         description="a broad-shouldered village blacksmith man with short black hair and a thick stubble beard, a sleeveless brown leather smith apron over a rolled-sleeve grey shirt, dark trousers, heavy boots and a leather wrist guard, soot on his cheek",
         key_features=["leather smith apron", "stubble beard", "soot on cheek"], forbidden=["weapons", "armor", "hammer in hand"], proportions=PROPORTIONS),
    dict(id="villager_gran", name="老奶奶", template="main_character", idea="a kindly grandmother",
         description="a small kindly grandmother with white hair in a low bun, round glasses, a lavender shawl over a plain grey dress, a woven basket hanging on her arm and sturdy brown shoes",
         key_features=["white hair bun", "round glasses", "lavender shawl"], forbidden=["weapons", "armor", "hat"], proportions=PROPORTIONS),
]


def wait(wb, table):
    while wb.db.one(f"SELECT COUNT(*) n FROM {table} WHERE status IN ('queued','running')")["n"]:
        time.sleep(20)


if __name__ == "__main__":
    wb = get_workbench("echo")
    if sys.argv[1] == "sheets":
        n = int(sys.argv[2]) if len(sys.argv) > 2 else 3
        new = [v for v in VILLAGERS if not wb.db.one("SELECT id FROM characters WHERE id = ?", v["id"])]
        if new:
            print(wb.create_characters(new, confirm=True), flush=True)
        for v in VILLAGERS:
            wb.draw_sheets(v["id"], n)
        wait(wb, "sheets")
        for v in VILLAGERS:
            for s in wb.db.all("SELECT * FROM sheets WHERE character_id = ?", v["id"]):
                print("SHEET", v["id"], s["id"], s["status"], s.get("raw_path"), flush=True)
    else:
        n = next((int(a[4:]) for a in sys.argv if a.startswith("--n=")), 2)
        for a in sys.argv[2:]:
            if "=" in a and not a.startswith("--"):
                cid, sid = a.split("=")
                wb.approve_sheet(cid, int(sid))
                for s in wb.db.all("SELECT id FROM specs WHERE character_id = ? AND clip IN ('walk', 'idle')", cid):
                    wb.draw(s["id"], n)
        wait(wb, "generations")
        for v in VILLAGERS:
            for s in wb.db.all("SELECT id, clip, direction FROM specs WHERE character_id = ? AND clip IN ('walk', 'idle')", v["id"]):
                for c in wb.list_candidates(s["id"]):
                    print("RES", v["id"], s["clip"], s["direction"], c["id"], c["status"], (c["report"] or {}).get("overall"), flush=True)
    print("done", flush=True)
