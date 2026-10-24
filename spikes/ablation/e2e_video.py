import sys
sys.path.insert(0, "../../backend")
from pathlib import Path
from pixelpipe.workbench import get_workbench
wb = get_workbench("echo")
info = wb.import_video(269, Path(r"D:\下载\Character_walking_right_animation_20261025020311.mp4"))
print(info, flush=True)
print("Motion reference" in wb.spec(269)["prompt"], [str(r)[-40:] for r in wb._refs(wb.spec(269))], flush=True)
ids = [wb.db.insert("generations", spec_id=269, status="queued", engine="codex") for _ in range(2)]
import concurrent.futures as cf
with cf.ThreadPoolExecutor(2) as ex:
    list(ex.map(wb.run_generation, ids))
print("gens", ids, [wb.db.one("SELECT status FROM generations WHERE id=?", i)["status"] for i in ids], flush=True)
print([ (c["id"], c["status"], (c["report"] or {}).get("verdict")) for c in wb.list_candidates(269)[-4:]])
