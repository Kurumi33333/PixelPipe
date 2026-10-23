import sys, json, urllib.request
B = "http://localhost:8000/api/projects/echo"
def get(u): return json.load(urllib.request.urlopen(B + u))
def post(u, d=None):
    r = urllib.request.Request(B + u, data=json.dumps(d or {}).encode(), headers={"content-type": "application/json"}, method="POST")
    return json.load(urllib.request.urlopen(r))
for sid in sys.argv[1:]:
    for c in get(f"/specs/{sid}/candidates"):
        if c["status"] in ("pending", "error"):
            try: post(f"/candidates/{c['id']}/reprocess")
            except Exception as e: print("reproc fail", c["id"], e)
    for c in get(f"/specs/{sid}/candidates"):
        r = c.get("report") or {}
        bad = {k: v.get("verdict") for k, v in r.get("gates", {}).items() if v.get("verdict") not in ("pass", "skip")}
        print(sid, c["id"], c["status"], r.get("overall"), bad, c.get("conv_dir"))
