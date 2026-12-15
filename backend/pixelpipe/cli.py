"""Compact local PixelPipe HTTP client. No model, queue, database or Unity dependencies."""
from __future__ import annotations

import argparse
import json
import os
import sys
import time
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import quote
from urllib.request import ProxyHandler, Request, build_opener

BASE = "http://127.0.0.1:8000/api"
DRAFTS = "/tools/texture-drafts"
CATALOG = {
    "texture": ("/tools/textures", "id name ground_family target_size exported_to"),
    "character": ("/characters", "id name asset_class template sheet_id archived"),
    "effect": ("/effects", "id slug name title"),
    "atlas": ("/atlas", "slug caption subject"),
    "spec": ("/specs", "id character_id clip direction status"),
    "draft": (DRAFTS, "id name family engine status"),
    "job": ("/generations", "id spec_id engine status"),
}


def fields(obj, names):
    return {k: obj[k] for k in names.split() if obj.get(k) is not None}


def request(url, body=None, method=None):
    data = json.dumps(body).encode() if body is not None else None
    req = Request(url, data=data, method=method, headers={"Content-Type": "application/json"})
    with build_opener(ProxyHandler({})).open(req, timeout=30) as response:
        raw = response.read()
        return json.loads(raw) if raw else {}


def _safe_id(value, label="ID"):
    if not value or value in (".", "..") or any(c in value for c in "/\\"):
        raise ValueError(f"无效{label}")
    return quote(value, safe="")


def _submit(args, method, path, body=None):
    if not args.submit:
        plan = {"submitted": False, "method": method, "path": path}
        if body is not None:
            plan["body"] = body
        return plan
    url = args._base + path
    if body is not None and method == "POST":
        return request(url, body)
    return request(url, body, method=method)


def parser():
    root = argparse.ArgumentParser(prog="pp", description="PixelPipe 工作台。生成默认预演，--submit 才提交一份。")
    root.add_argument("-p", "--project", default=os.getenv("PIXELPIPE_PROJECT", "echo"))
    commands = root.add_subparsers(dest="command", required=True)
    commands.add_parser("status", help="服务、队列、额度")
    commands.add_parser("projects", help="可用项目")
    commands.add_parser("families", help="地表参考类型")
    search = commands.add_parser("search", help="按类型和关键词查库存、动作规格或任务")
    search.add_argument("kind", choices=CATALOG)
    search.add_argument("keywords", nargs="*")
    search.add_argument("--limit", type=int, default=8)
    search.add_argument("--offset", type=int, default=0)
    texture = commands.add_parser("texture", help="生成地表候选")
    texture.add_argument("family")
    texture.add_argument("name")
    texture.add_argument("detail")
    texture.add_argument("--engine", choices=("codex", "flow"), default="codex")
    draw = commands.add_parser("draw", help="按已有动作或视角规格生图")
    draw.add_argument("--engine", choices=("codex", "flow"), default="codex")
    draw.add_argument("--model", default=None)
    draw.add_argument("--resolution", choices=("1K", "2K"), default=None)
    draw.add_argument("--thinking", choices=("低", "中", "高"), default=None)
    draw.add_argument("--confirm-cooldown", type=float, default=None)
    video = commands.add_parser("video", help="按已有动作规格生成 Flow 视频")
    for cmd in (draw, video):
        cmd.add_argument("spec", type=int)
    for cmd in (texture, draw, video):
        cmd.add_argument("--submit", action="store_true", help="提交一次，可能消耗额度")
    job = commands.add_parser("job", help="查询任务及预览链接，等待期间只输出一次")
    job.add_argument("kind", choices=("texture", "generation"))
    job.add_argument("id", type=int)
    job.add_argument("--wait", type=int, default=0, metavar="SECONDS")
    export = commands.add_parser("export", help="导出已有贴图至项目 exports，保留资产名称")
    export.add_argument("id")
    export.add_argument("--directory", default="textures")

    char = commands.add_parser("character", help="查看单个角色详情、设计稿与动作格状态")
    char.add_argument("cid")
    restart = commands.add_parser("restart", help="清空角色下游视图与动作（进入回收站）")
    restart.add_argument("cid")
    restart.add_argument("--submit", action="store_true")
    purge = commands.add_parser("purge", help="清理指定范围的已淘汰资产（进入回收站）")
    purge.add_argument("cid")
    purge.add_argument("scope", choices=("sheets", "views", "motions"))
    purge.add_argument("--submit", action="store_true")

    sheet = commands.add_parser("sheet", help="设计稿抽卡、导入、采纳、淘汰与删除")
    sheet.add_argument("cid")
    sheet_sub = sheet.add_subparsers(dest="sheet_action", required=True)
    s_draw = sheet_sub.add_parser("draw", help="抽设计稿")
    s_draw.add_argument("--n", type=int, default=1)
    s_draw.add_argument("--engine", choices=("codex", "flow"), default="codex")
    s_draw.add_argument("--submit", action="store_true")
    s_imp = sheet_sub.add_parser("import", help="导入设计稿供人工验收，不替换定稿")
    s_imp.add_argument("path")
    s_imp.add_argument("--no-approve", action="store_true", help=argparse.SUPPRESS)  # legacy spelling, now the default
    s_imp.add_argument("--submit", action="store_true")
    for act, h in (("approve", "采纳设计稿"), ("reject", "淘汰设计稿"), ("delete", "删除已淘汰设计稿（进回收站）")):
        p = sheet_sub.add_parser(act, help=h)
        p.add_argument("sid", type=int)
        p.add_argument("--submit", action="store_true")

    cand = commands.add_parser("candidate", help="动作/视角候选列表、导入、采纳、淘汰与删除")
    cand_sub = cand.add_subparsers(dest="cand_action", required=True)
    c_list = cand_sub.add_parser("list", help="列出某格的候选")
    c_list.add_argument("spec", type=int)
    c_imp = cand_sub.add_parser("import", help="导入本地图片为某格候选")
    c_imp.add_argument("spec", type=int)
    c_imp.add_argument("path")
    c_imp.add_argument("--submit", action="store_true")
    c_app = cand_sub.add_parser("approve", help="采纳候选")
    c_app.add_argument("cid", type=int)
    c_app.add_argument("--force", action="store_true")
    c_app.add_argument("--submit", action="store_true")
    c_unapp = cand_sub.add_parser("unapprove", help="撤回采纳")
    c_unapp.add_argument("cid", type=int)
    c_unapp.add_argument("--submit", action="store_true")
    c_rej = cand_sub.add_parser("reject", help="淘汰候选")
    c_rej.add_argument("cid", type=int)
    c_rej.add_argument("--reason", action="append", default=[])
    c_rej.add_argument("--submit", action="store_true")
    c_del = cand_sub.add_parser("delete", help="删除已淘汰候选（进回收站）")
    c_del.add_argument("cid", type=int)
    c_del.add_argument("--submit", action="store_true")
    return root


def inventory(base, args):
    if not 1 <= args.limit <= 50 or args.offset < 0:
        raise ValueError("limit 需在 1–50 之间，offset 不能为负数")
    path, keys = CATALOG[args.kind]
    data = request(base + path)
    items = data["items"] if isinstance(data, dict) else data
    matches = []
    for item in items:
        brief = fields(item, keys)
        values = " ".join(map(str, brief.values())).casefold()
        if all(word.casefold() in values for word in args.keywords):
            matches.append(brief)
    return {"total": len(matches), "items": matches[args.offset:args.offset + args.limit]}


def generate(base, args):
    if args.command == "texture":
        path = DRAFTS
        catalog = request(base + path)
        if args.family not in catalog["families"]:
            raise ValueError("未知材质，使用 pp families 查看")
        body = {"family": args.family, "engine": args.engine, "name": args.name.strip(), "detail": args.detail.strip()}
        if not 1 <= len(body["name"]) <= 64 or not 1 <= len(body["detail"]) <= 400:
            raise ValueError("名称需 1–64 字，描述需 1–400 字")
        for job in catalog["items"]:
            if job["status"] in ("queued", "running", "review") and all(job.get(k) == v for k, v in body.items()):
                return {"reused": True, **fields(job, "id status engine name")}
    else:
        spec = request(f"{base}/specs/{args.spec}")
        path = f"/specs/{args.spec}/draw"
        body = {"n": 1}
        if args.command == "video":
            path += "-video"
        else:
            body["engine"] = "flow_image" if args.engine == "flow" else args.engine
            if args.engine == "flow" and (args.model is not None or args.resolution is not None or args.thinking is not None):
                opts = {}
                if args.model is not None:
                    opts["model"] = args.model
                if args.resolution is not None:
                    opts["resolution"] = args.resolution
                if args.thinking is not None:
                    opts["thinking"] = args.thinking
                body["flow_image_options"] = opts
            if args.confirm_cooldown is not None:
                body["confirmed_cooldown_until"] = args.confirm_cooldown
    if not args.submit:
        plan = {"submitted": False, "path": path, "body": body}
        if args.command != "texture":
            plan["spec"] = fields(spec, "id character_id clip direction")
        return plan
    response = request(base + path, body)
    if args.command == "texture":
        return fields(response, "id status engine name")
    return response


def job_status(base, args):
    if not 0 <= args.wait <= 3600:
        raise ValueError("等待秒数需在 0–3600 之间")
    texture = args.kind == "texture"
    prefix = DRAFTS if texture else "/generations"
    url = f"{base}{prefix}/{args.id}"
    end = time.monotonic() + args.wait
    while True:
        job = request(url)
        remaining = end - time.monotonic()
        if job["status"] not in ("queued", "running") or remaining <= 0:
            break
        time.sleep(min(remaining, 3))
    result = fields(job, "id status engine error name style texture_id spec_id recoverable")
    if texture:
        if job["status"] == "review":
            result["preview"] = url + "/preview"
        if job.get("texture_id"):
            result["albedo"] = base + "/tools/textures/" + quote(job["texture_id"], safe="") + "/file/albedo"
    else:
        if job.get("has_video"):
            result["video"] = url + "/video"
        result["candidates"] = [{**item, "raw": f"{base}/candidates/{item['id']}/file/raw.png"}
                                for item in job["candidates"]]
    return result


def _sheet_cmd(args):
    cid = _safe_id(args.cid, "角色 ID")
    act = args.sheet_action
    if act == "draw":
        if not 1 <= args.n <= 8:
            raise ValueError("n 需在 1–8 之间")
        return _submit(args, "POST", f"/characters/{cid}/sheets", {"n": args.n, "engine": args.engine})
    if act == "import":
        return _submit(args, "POST", f"/characters/{cid}/sheets/import",
                       {"path": str(Path(args.path).resolve()), "approve": False})
    if act == "delete":
        return _submit(args, "DELETE", f"/characters/{cid}/sheets/{args.sid}")
    return _submit(args, "POST", f"/characters/{cid}/sheets/{args.sid}/{act}")


def _candidate_cmd(base, args):
    act = args.cand_action
    if act == "list":
        items = request(f"{base}/specs/{args.spec}/candidates")
        return [
            {
                "id": c["id"],
                "status": c["status"],
                **({"engine": c["engine"]} if c.get("engine") else {}),
                **({"gate": c["report"]["overall"]} if (c.get("report") or {}).get("overall") else {}),
                **({"error": c["report"]["error"]} if (c.get("report") or {}).get("error") else {}),
            }
            for c in items
        ]
    if act == "import":
        return _submit(args, "POST", f"/specs/{args.spec}/import", {"path": str(Path(args.path).resolve())})
    if act == "approve":
        suffix = "?force=true" if args.force else ""
        return _submit(args, "POST", f"/candidates/{args.cid}/approve{suffix}")
    if act == "unapprove":
        return _submit(args, "POST", f"/candidates/{args.cid}/unapprove")
    if act == "reject":
        return _submit(args, "POST", f"/candidates/{args.cid}/reject", {"reasons": args.reason})
    return _submit(args, "DELETE", f"/candidates/{args.cid}")


def execute(args):
    base = BASE + "/projects/" + _safe_id(args.project, "项目 ID")
    args._base = base
    if args.command == "projects":
        return [fields(p, "id name") for p in request(BASE + "/projects")]
    if args.command == "status":
        data = request(BASE + "/status")
        result = fields(data, "queue running generation weekly_limit_pct")
        result["quota"] = fields(data.get("quota") or {}, "five_hour_pct weekly_pct")
        return result
    if args.command == "families":
        return request(base + DRAFTS)["families"]
    if args.command == "search":
        return inventory(base, args)
    if args.command == "job":
        return job_status(base, args)
    if args.command == "character":
        data = request(f"{base}/characters/{_safe_id(args.cid, '角色 ID')}")
        out = fields(data, "id name variant_name template sheet_id progress step_states")
        out["sheets"] = [fields(s, "id status pick error") for s in data.get("sheets", [])]
        out["cells"] = [fields(c, "spec_id clip direction status pending_draws") for c in data.get("cells", [])]
        return out
    if args.command == "restart":
        return _submit(args, "POST", f"/characters/{_safe_id(args.cid, '角色 ID')}/restart")
    if args.command == "purge":
        return _submit(args, "POST", f"/characters/{_safe_id(args.cid, '角色 ID')}/purge-rejected", {"scope": args.scope})
    if args.command == "sheet":
        return _sheet_cmd(args)
    if args.command == "candidate":
        return _candidate_cmd(base, args)
    if args.command == "export":
        items = request(base + "/tools/textures")["items"]
        item = next((it for it in items if it["id"] == args.id), None)
        if not item:
            raise ValueError("找不到已入库的贴图")
        url = base + "/tools/textures/" + quote(args.id, safe="") + "/export"
        return fields(request(url, {"name": item["name"], "directory": args.directory}), "directory written")
    return generate(base, args)


def main(argv=None):
    args = parser().parse_args(argv)
    try:
        data = execute(args)
    except HTTPError as exc:
        try:
            detail = json.load(exc).get("detail", exc.reason)
        except (ValueError, AttributeError):
            detail = exc.reason
        data = {"error": detail, "http": exc.code}
    except (URLError, OSError, ValueError, KeyError) as exc:
        data = {"error": str(exc)}
    else:
        print(json.dumps(data, ensure_ascii=False, separators=(",", ":")))
        return 1 if isinstance(data, dict) and data.get("status") in ("failed", "timeout", "no_image") else 0
    print(json.dumps(data, ensure_ascii=False), file=sys.stderr)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
