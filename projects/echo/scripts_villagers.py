"""More townsfolk for the plaza: three villagers (design sheet first, then 4-direction walk and idle clips at the plaza NPCs'
size). Two stages, because a sheet has to be approved before the clips are drawn from it:

    cd backend && .venv/Scripts/python ../projects/echo/scripts_villagers.py sheets [n=3]
    cd backend && .venv/Scripts/python ../projects/echo/scripts_villagers.py clips <cid>=<sheet_id> ... [--n=2]
"""
import os
import sys
import time

os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench  # noqa: E402

PROPORTIONS = "About four heads tall, with a slightly oversized head, compact torso, short limbs, small hands and feet (same chibi build as the other townsfolk)."
VILLAGERS = [
    dict(id="villager_baker", name="面包师", template="main_character", idea="the village baker",
         description="a cheerful plump village baker woman with rosy cheeks, brown hair tied in a bun under a white kerchief, a cream blouse with rolled sleeves, a long brown skirt and a flour-dusted white apron",
         key_features=["white kerchief", "white apron", "rosy cheeks"], forbidden=["weapons", "armor", "hat"], proportions=PROPORTIONS),
    dict(id="villager_farmer", name="老农", template="main_character", idea="an old farmer",
         description="a kindly old farmer with a grey beard and a wide straw hat, a faded green tunic with a rope belt, patched brown trousers and worn leather boots, slightly stooped",
         key_features=["straw hat", "grey beard", "green tunic"], forbidden=["weapons", "armor", "tools in hand"], proportions=PROPORTIONS),
    dict(id="villager_child", name="村童", template="main_character", idea="a village child",
         description="a lively village boy with messy orange hair, freckles, a blue shirt with a brown vest, short trousers with suspenders and small boots",
         key_features=["orange hair", "freckles", "brown vest"], forbidden=["weapons", "armor", "hat"],
         proportions="About three and a half heads tall, a child: shorter than the adult townsfolk, big head, short limbs."),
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
