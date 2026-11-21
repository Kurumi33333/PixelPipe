"""Generative effects (handbook §490): say what you want, the text agent writes a pixelfx effect module, the backend checks it.

The agent runs read-only and answers with JSON {name, category, tags, code} (the Windows sandbox shell is unreliable, so it is never asked
to run node itself); this module does the running. Draft -> load check (a module that does not load goes back with the error, twice at most)
-> render -> the agent looks at the contact sheet of its own draft and returns the final code (unchanged if it is right). The result is an
ordinary own effect (effects_custom), already carrying its category. Reasoning effort is `max` here, on purpose.
"""
from __future__ import annotations

import json
import threading
import time
import uuid
from pathlib import Path

from . import effects as fx
from . import effects_custom as ec
from .prompts_agent import FX_FIX, FX_REQUEST, FX_REVIEW
from . import codex
from .codex import AgentError, CODEX_MAX_EFFORT

GEN_EFFORT = CODEX_MAX_EFFORT
_jobs: dict[str, dict] = {}
_lock = threading.Lock()
_roots: dict[str, Path] = {}   # project id -> project folder, for the job file
_loaded: set[str] = set()





def _schema(cats: list[str]) -> dict:
    return {"type": "object", "additionalProperties": False, "required": ["name", "category", "tags", "code"],
            "properties": {"name": {"type": "string"}, "category": {"type": "string", "enum": cats},
                           "tags": {"type": "array", "items": {"type": "string"}}, "code": {"type": "string"}}}


def _prompt(request: str, base: str | None, custom: ec.Custom) -> str:
    cat = fx.catalog()
    cats = [c["id"] for c in cat["categories"]]
    stock = "; ".join(f'{e["id"]}: {e["name"]}' for e in cat["effects"])
    guide = (fx.FX_REPO / "docs" / "AUTHORING.md").read_text(encoding="utf-8")
    base_txt = ""
    if base:
        e = fx._effect(base)
        src = (ec.mirror_dir() / f"{base.split('/')[1]}.js") if base.startswith(fx.CUSTOM + "/") else (fx.FX_REPO / "src" / "fx" / f"{base}.js")
        base_txt = (f"Start from this existing effect ({e['name']}) and change it as asked; its relative imports are as they would be "
                    f"from `src/fx/{e['category']}/`, so rewrite `./x.js` to `../{e['category']}/x.js`:\n\n{src.read_text(encoding='utf-8')}\n\n")
    return FX_REQUEST.format(categories=", ".join(cats), stock=stock, base=base_txt, prompt=request, guide=guide)


def _file(pid: str) -> Path:
    return _roots[pid] / "local" / "effects-jobs.json"


def _persist(pid: str) -> None:
    """The jobs still on the board (running or failed) survive a restart; a finished one is already a node in the tree."""
    keep = [j for j in _jobs.values() if j["pid"] == pid and j["status"] != "done"]
    try:
        f = _file(pid)
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(json.dumps(keep, ensure_ascii=False), encoding="utf-8")
    except OSError:
        pass


def _ensure(root: Path, pid: str) -> None:
    with _lock:
        _roots[pid] = root
        if pid in _loaded:
            return
        _loaded.add(pid)
        try:
            path = _file(pid)
            legacy = root / "assets" / "effects-jobs.json"
            if not path.exists() and legacy.is_file():
                path.parent.mkdir(parents=True, exist_ok=True)
                legacy.replace(path)
            old = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            old = []
        for j in old:
            if j.get("status") == "running":   # its thread died with the server
                j.update(status="failed", error="服务重启，生成被打断了", stage="已中断")
            _jobs.setdefault(j["id"], j)


def _set(job: dict, **kw) -> None:
    with _lock:
        job.update(kw)
        _persist(job["pid"])


def _run(job: dict, root: Path, pid: str, request: str, base: str | None) -> None:
    custom = ec.Custom(root, pid)
    cats = [c["id"] for c in fx.catalog()["categories"]]
    schema = _schema(cats)
    slug = None
    try:
        _set(job, stage="写代码")
        prompt = _prompt(request, base, custom)
        out = codex.ask_json("effects.write", prompt, schema, timeout=1500, effort=GEN_EFFORT)
        for attempt in range(3):   # the draft, then up to two repairs of a module that does not load
            try:
                item = custom.create(out["name"], base=None, code=out["code"], category=out["category"], tags=out["tags"], prompt=request,
                                     origin=base, change=request if base else None)
                slug = item["slug"]
                break
            except ValueError as e:
                if attempt == 2:
                    raise
                _set(job, stage=f"修正代码（第 {attempt + 1} 次）")
                out = codex.ask_json("effects.fix", FX_FIX.format(error=str(e)[:1500], code=out["code"]), schema, timeout=1500, effort=GEN_EFFORT)
        _set(job, stage="渲染并复查", slug=slug)
        png, _js = fx.sheet(custom.id(slug), {})
        contact = png.parent / "contact.png"
        if contact.is_file():
            final = codex.ask_json("effects.review", FX_REVIEW.format(prompt=request, code=out["code"]), schema, timeout=1500, image=contact, effort=GEN_EFFORT)
            if final["code"].strip() != out["code"].strip():
                try:
                    custom.save(slug, code=final["code"], category=final["category"], tags=final["tags"])
                except ValueError:
                    pass   # the review's version does not load: keep the draft
        _set(job, status="done", stage="完成", finished=time.time())
    except (AgentError, ValueError, KeyError, OSError) as e:
        _set(job, status="failed", error=str(e) or e.__class__.__name__, finished=time.time())
    except Exception as e:   # never let the thread die silently
        _set(job, status="failed", error=f"{e.__class__.__name__}: {e}", finished=time.time())


def start(root: Path, pid: str, request: str, base: str | None = None, n: int = 1) -> list[dict]:
    """Start `n` independent draws of the same request (each its own Codex call, so the candidates differ)."""
    request = (request or "").strip()
    if not request:
        raise ValueError("say what effect you want")
    if not fx.available():
        raise KeyError(f"the pixelfx checkout or node is missing ({fx.FX_REPO})")
    if base:
        fx._effect(base)
    _ensure(root, pid)
    out = []
    for _ in range(max(1, min(int(n), 8))):
        with _lock:
            job = {"id": uuid.uuid4().hex[:8], "pid": pid, "request": request, "base": base, "status": "running", "stage": "排队", "slug": None,
                   "error": None, "started": time.time()}
            _jobs[job["id"]] = job
            for old in sorted((j for j in _jobs.values() if j["status"] != "running"), key=lambda j: j["started"])[:-30]:
                _jobs.pop(old["id"], None)
            _persist(pid)
        threading.Thread(target=_run, args=(job, root, pid, request, base), name=f"pixelpipe-fxgen-{job['id']}", daemon=True).start()
        out.append(dict(job))
    return out


def jobs(root: Path, pid: str) -> list[dict]:
    _ensure(root, pid)
    with _lock:
        return [dict(j) for j in sorted(_jobs.values(), key=lambda j: -j["started"]) if j["pid"] == pid]


def dismiss(pid: str, job_id: str) -> None:
    """Forget a finished job (a failed one the person has read); a running one stays."""
    with _lock:
        j = _jobs.get(job_id)
        if not j or j["pid"] != pid:
            raise KeyError(f"no such job: {job_id}")
        if j["status"] == "running":
            raise ValueError("it is still running")
        del _jobs[job_id]
        _persist(pid)
