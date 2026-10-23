"""Create the first environment props (trees, houses) as env_prop characters and draw them with Codex.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_env_props.py [draws_per_prop=2]

Runs the global generation queue in this process and waits until every draw is converted.
"""
import sys
import time

sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench, queue_size  # noqa: E402

PROPS = [
    dict(id="env_oak", name="橡树", idea="a broad leafy oak tree",
         description="a broad round-crowned deciduous oak tree with a thick brown trunk and visible roots; the crown is built from clumped leaf masses in 3 greens (yellow-green highlights, mid green, dark teal-green shadow); a few lighter leaf clusters on the sunlit upper left",
         key_features=["round clumpy crown", "thick brown trunk"], forbidden=["fruit", "birds", "grass patch", "ground shadow"]),
    dict(id="env_pine", name="云杉", idea="a tall teal spruce tree",
         description="a tall conical evergreen spruce with layered drooping boughs in blue-green and dark teal, a short dark brown trunk visible at the base; lighter blue-green tips on the sunlit side",
         key_features=["layered conical boughs", "blue-green colour"], forbidden=["snow", "birds", "grass patch", "ground shadow"]),
    dict(id="env_cottage", name="村舍", idea="a small village cottage",
         description="a small cosy village cottage with a steep orange-red clay-tile gable roof, a stone chimney, cream plaster walls with dark brown half-timber beams, a wooden arched door, two small shuttered windows, a little flower box; slightly worn, fairytale fantasy RPG style",
         key_features=["orange tile roof", "half-timbered cream walls", "wooden door"], forbidden=["people", "smoke", "garden fence", "ground shadow"]),
    dict(id="env_tavern", name="酒馆", idea="a two-storey village tavern",
         description="a two-storey fantasy village tavern with a dark red-brown tiled roof, a stone ground floor and a half-timbered upper floor with warm lit windows, a wooden hanging sign on an iron bracket, a wide wooden door with a small awning, a stone chimney; fairytale fantasy RPG style",
         key_features=["hanging sign", "two storeys", "warm windows"], forbidden=["people", "smoke", "barrels outside", "ground shadow"]),
]

if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 2
    wb = get_workbench("echo")
    for p in PROPS:
        if not wb.db.one("SELECT id FROM characters WHERE id = ?", p["id"]):
            wb.create_characters([{**p, "template": "env_prop"}], confirm=True)
        spec = wb.db.one("SELECT id FROM specs WHERE character_id = ?", p["id"])
        if not wb.list_candidates(spec["id"]):
            wb.draw(spec["id"], n)
    while True:
        time.sleep(15)
        busy = wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]
        print("busy", busy, "queue", queue_size(), flush=True)
        if not busy:
            break
    for p in PROPS:
        spec = wb.db.one("SELECT id FROM specs WHERE character_id = ?", p["id"])
        for c in wb.list_candidates(spec["id"]):
            rep = c["report"] or {}
            print(p["id"], c["id"], c["status"], rep.get("overall"), rep.get("conversion", {}).get("native_sizes"), c["conv_dir"], flush=True)
