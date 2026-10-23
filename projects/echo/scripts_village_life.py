"""Village-life assets: walk cycles for the plaza NPCs, a chicken creature, laundry decals. Runs the generation queue with
parallel workers (PIXELPIPE_WORKERS, default 3 here) and waits.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_village_life.py [draws_per_cell=2]
"""
import os
import sys
import time

os.environ.setdefault("PIXELPIPE_WORKERS", "3")
sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench  # noqa: E402

NPCS = ["human_mage", "human_knight", "beastfolk_cat", "beastfolk_fox"]
NEW = [
    dict(id="village_chicken", name="鸡", template="small_creature", idea="a farm chicken",
         description="a plump white farm hen with a small red comb and wattle, a yellow beak and yellow legs, short tail feathers; cute semi-chibi proportions",
         key_features=["white plumage", "red comb", "yellow legs"], forbidden=["eggs", "chicks", "ground"]),
    dict(id="decal_laundry_shirt", name="晾晒衬衫", template="env_decal", idea="a shirt hanging on a line",
         description="a plain linen shirt hanging by two wooden clothes pegs from a thin rope, cream white with soft fold shadows",
         key_features=["linen shirt", "two pegs"], forbidden=["wall", "people", "pole"]),
    dict(id="decal_laundry_sheet", name="晾晒床单", template="env_decal", idea="a sheet hanging on a line",
         description="a pale blue bed sheet with a simple stripe hanging by three wooden pegs from a thin rope, gentle folds",
         key_features=["blue sheet", "three pegs"], forbidden=["wall", "people", "pole"]),
    dict(id="decal_laundry_pants", name="晾晒裤子", template="env_decal", idea="trousers hanging on a line",
         description="a pair of brown work trousers hanging upside down by two wooden pegs from a thin rope",
         key_features=["brown trousers", "two pegs"], forbidden=["wall", "people", "pole"]),
]

if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 2
    wb = get_workbench("echo")
    for c in NEW:
        if not wb.db.one("SELECT id FROM characters WHERE id = ?", c["id"]):
            wb.create_characters([c], confirm=True)
    for cid in NPCS:
        for d in "snew":
            if not wb.db.one("SELECT id FROM specs WHERE character_id = ? AND clip = 'walk' AND direction = ?", cid, d):
                ch = wb.character(cid)
                if ch["bible"].get("animation_set") != "humanoid_main":
                    print("skip", cid, ch["bible"].get("animation_set")); break
    queued = 0
    for cid in NPCS:
        for s in wb.db.all("SELECT id, direction FROM specs WHERE character_id = ? AND clip = 'walk'", cid):
            if not wb.list_candidates(s["id"]):
                wb.draw(s["id"], n); queued += n
    for c in NEW:
        for s in wb.db.all("SELECT id FROM specs WHERE character_id = ?", c["id"]):
            if not wb.list_candidates(s["id"]):
                wb.draw(s["id"], n); queued += n
    print("queued", queued, flush=True)
    while wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]:
        time.sleep(20)
        print("busy", wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"], flush=True)
    for cid in NPCS + [c["id"] for c in NEW]:
        for s in wb.db.all("SELECT id, clip, direction FROM specs WHERE character_id = ?", cid):
            for c in wb.list_candidates(s["id"]):
                r = c["report"] or {}
                print("RES", cid, s["clip"], s["direction"], c["id"], c["status"], r.get("overall"), flush=True)
