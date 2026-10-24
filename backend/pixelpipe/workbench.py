"""Workbench service: specs -> gacha draws -> candidates -> approve/reject -> promote -> export.

One Workbench per project (isolated store and folders). Image generation goes through
one global serial queue because all projects share one Codex account and quota.
"""
from __future__ import annotations

import json
import queue
import shutil
import threading
import traceback
from pathlib import Path

import numpy as np
from PIL import Image

from . import fakegen, generation
from .config import REPO_ROOT, Project, load_project
from .imaging.convert import convert_sheet, preview_gif, sheet_image
from .imaging.edit import apply_edit, clean_edits
from .imaging.convert import mirror_half
from .imaging.gates import LOCOMOTION, gate_profile, identity_from_frames, run_all, run_static
from . import agent, rosterplan
from .prompts import FLOW_NEGATIVE, compile_prompt, compile_sheet_prompt, flow_prompt, rework_hints
from .store import Store, now

BIBLE_FIELDS = ("name", "description", "key_features", "forbidden", "idea", "proportions", "outfit", "accessories", "palette", "category")
REJECT_TAGS = ["不顺", "像踏步", "半步/单侧", "换人了", "比例不对", "画大了", "道具错", "有残留", "其他"]
CATEGORIES = ("character", "creature", "building", "plant", "prop", "decal")


def asset_category(asset_class: str, bible: dict) -> str:
    """Library shelf for the sidebar / overview: the bible's `category` wins, else it follows the asset class
    (env_prop has no finer class, so buildings and plants are tagged in their characters/*.json)."""
    if bible.get("category") in CATEGORIES:
        return bible["category"]
    if asset_class.startswith("humanoid"):
        return "character"
    if asset_class == "flying" or asset_class.startswith("creature"):
        return "creature"
    return "decal" if asset_class == "env_decal" else "prop"


# --- global generation queue ----------------------------------------------------------
_jobs: "queue.Queue[tuple[str, str, int]]" = queue.Queue()  # (project, "gen" | "sheet", row id)
_workers: list[threading.Thread] = []
_benches: dict[str, "Workbench"] = {}
_lock = threading.Lock()
_identity_cache: dict[str, tuple] = {}  # character -> ((anchor id, conv dir), identity from its frames)


def get_workbench(project_id: str) -> "Workbench":
    with _lock:
        if project_id not in _benches:
            _benches[project_id] = Workbench(load_project(project_id))
        return _benches[project_id]


def _worker_loop() -> None:
    while True:
        project_id, kind, row_id = _jobs.get()
        try:
            wb = get_workbench(project_id)
            wb.run_sheet(row_id) if kind == "sheet" else wb.run_generation(row_id)
        except Exception:  # keep the worker alive; the error is stored on the generation
            traceback.print_exc()
        finally:
            _jobs.task_done()


def worker_count() -> int:
    """Parallel generation workers (env PIXELPIPE_WORKERS, default 1: one Codex account, so keep it small; 3 works well)."""
    import os

    try:
        return max(1, min(8, int(os.environ.get("PIXELPIPE_WORKERS", "1"))))
    except ValueError:
        return 1


def _ensure_worker() -> None:
    _workers[:] = [w for w in _workers if w.is_alive()]
    while len(_workers) < worker_count():
        w = threading.Thread(target=_worker_loop, name=f"pixelpipe-gen-{len(_workers)}", daemon=True)
        w.start(); _workers.append(w)


def queue_size() -> int:
    return _jobs.qsize()


class Workbench:
    def __init__(self, project: Project):
        self.p = project
        self.db = Store(project)

    # --- characters ------------------------------------------------------------------
    def sync_characters(self) -> list[dict]:
        """Load characters/<id>.json files of the project into the store."""
        for f in sorted(self.p.characters_dir.glob("*.json")):
            c = json.loads(f.read_text(encoding="utf-8"))
            self.upsert_character(c)
        return self.db.all("SELECT * FROM characters ORDER BY id")

    def upsert_character(self, c: dict) -> None:
        self.p.cls(c["asset_class"])  # validate
        if self.db.one("SELECT id FROM characters WHERE id = ?", c["id"]):
            self.db.update("characters", c["id"], name=c["name"], asset_class=c["asset_class"], bible=c, template=c.get("template"))
        else:
            self.db.insert("characters", id=c["id"], name=c["name"], asset_class=c["asset_class"], bible=c, template=c.get("template"))
        if c.get("template"):
            self._instantiate(c["id"])

    # --- asset templates & matrix (§21) ---------------------------------------------------
    def templates(self) -> dict:
        out = {}
        for tid, t in self.p.cfg.get("asset_templates", {}).items():
            out[tid] = {**t, "slots": self._slots(t["animation_set"])}
        return out

    def _slots(self, animation_set: str) -> list[dict]:
        return [{"clip": c["clip"], "label": c.get("label", c["clip"]), "direction": d}
                for c in self.p.cfg["animation_sets"].get(animation_set, []) for d in c["directions"]]

    def _instantiate(self, cid: str) -> None:
        """Expand the character's template into one spec per (clip, direction) cell."""
        ch = self.character(cid)
        aset = ch["bible"].get("animation_set")
        have = {(s["clip"], s["direction"]) for s in self.db.all("SELECT clip, direction FROM specs WHERE character_id = ?", cid)}
        for slot in self._slots(aset):
            if (slot["clip"], slot["direction"]) not in have:
                self.db.insert("specs", character_id=cid, animation_set=aset, clip=slot["clip"], direction=slot["direction"], from_template=1)

    def _write_character_file(self, cid: str) -> None:
        ch = self.character(cid)
        self.p.characters_dir.mkdir(parents=True, exist_ok=True)
        (self.p.characters_dir / f"{cid}.json").write_text(json.dumps(ch["bible"], indent=2, ensure_ascii=False), encoding="utf-8")

    def create_character(self, cid: str, name: str, template: str, idea: str = "") -> dict:
        import re

        if not re.fullmatch(r"[a-z0-9_]+", cid):
            raise ValueError("character id must be lowercase letters, digits or underscores")
        if self.db.one("SELECT id FROM characters WHERE id = ?", cid):
            raise ValueError(f"character {cid!r} already exists")
        t = self.p.cfg.get("asset_templates", {}).get(template)
        if not t:
            raise ValueError(f"unknown asset template {template!r}")
        bible = {"id": cid, "name": name, "template": template, "asset_class": t["asset_class"],
                 "animation_set": t["animation_set"], "idea": idea, "description": "", "key_features": [], "forbidden": []}
        self.upsert_character(bible)
        self._write_character_file(cid)
        return self.character_detail(cid)

    # --- world (§25 ②) ---------------------------------------------------------------------------
    def get_world(self) -> dict:
        path = self.p.world_path
        docs = []
        for f in sorted(self.p.world_dir.glob("*")) if self.p.world_dir.exists() else []:
            if f.is_file():
                t = self.p.world_dir / ".text" / (f.name + ".txt")
                docs.append({"name": f.name, "size": f.stat().st_size, "chars": len(t.read_text(encoding="utf-8")) if t.exists() else 0})
        return {"text": path.read_text(encoding="utf-8") if path.exists() else "", "docs": docs,
                "updated_at": path.stat().st_mtime if path.exists() else None}

    @staticmethod
    def _doc_name(name: str) -> str:
        import re

        base = re.sub(r'[\\/:*?"<>|\x00-\x1f]+', "_", name.replace("\\", "/").rsplit("/", 1)[-1]).strip(". ")
        if not base:
            raise ValueError("file name is empty")
        return base

    def world_add_doc(self, name: str, data: bytes) -> dict:
        """Keep the original file and its extracted text; both feed the Agent as world context."""
        from .doctext import extract_text

        name = self._doc_name(name)
        if len(data) > 30 * 1024 * 1024:
            raise ValueError("file is larger than 30 MB")
        text = extract_text(name, data)
        (self.p.world_dir / ".text").mkdir(parents=True, exist_ok=True)
        (self.p.world_dir / name).write_bytes(data)
        (self.p.world_dir / ".text" / (name + ".txt")).write_text(text, encoding="utf-8")
        return self.get_world()

    def world_delete_doc(self, name: str) -> dict:
        name = self._doc_name(name)
        for f in (self.p.world_dir / name, self.p.world_dir / ".text" / (name + ".txt")):
            f.unlink(missing_ok=True)
        return self.get_world()

    def set_world(self, text: str) -> dict:
        self.p.world_path.write_text(text, encoding="utf-8")
        return self.get_world()

    def _world(self) -> str:
        """Everything the Agent should know about the world: the written text plus every uploaded document."""
        parts = [self.get_world()["text"].strip()]
        tdir = self.p.world_dir / ".text"
        for f in sorted(tdir.glob("*.txt")) if tdir.exists() else []:
            parts.append(f"## {f.name[:-4]}\n{f.read_text(encoding='utf-8')}")
        return "\n\n".join(p for p in parts if p)

    # --- asset roster (§25 ③) --------------------------------------------------------------------
    def _roster_view(self, r: dict) -> dict:
        ch = self.db.one("SELECT bible_status, sheet_id FROM characters WHERE id = ?", r["character_id"]) if r["character_id"] else None
        stage = "new" if not ch else "designed" if ch["sheet_id"] else "confirmed" if ch["bible_status"] == "confirmed" else "draft"
        sheets = [{"id": s["id"], "status": s["status"], "pick": s["pick"]}
                  for s in self.db.all("SELECT id, status, pick FROM sheets WHERE character_id = ? AND pick != 'rejected' ORDER BY id", r["character_id"])] if ch else []
        return {**r, "spec": r["spec"] or {}, "stage": stage, "sheet_id": ch["sheet_id"] if ch else None, "sheets": sheets}

    def roster(self) -> list[dict]:
        return [self._roster_view(r) for r in self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")]

    def _roster_entry(self, rid: str) -> dict:
        r = self.db.one("SELECT * FROM roster WHERE id = ?", rid)
        if not r:
            raise ValueError(f"unknown roster entry {rid!r}")
        return r

    def roster_update(self, rid: str, fields: dict) -> list[dict]:
        r = self._roster_entry(rid)
        if r["character_id"]:
            raise ValueError("this entry is already built; edit the character instead")
        if "template" in fields and fields["template"] not in self.p.cfg.get("asset_templates", {}):
            raise ValueError(f"unknown asset template {fields['template']!r}")
        upd = {k: fields[k] for k in ("name", "template", "idea") if k in fields}
        if upd:
            self.db.update("roster", rid, **upd)
        return self.roster()

    def roster_build(self, ids: list[str], confirm: bool = False) -> dict:
        """Turn roster entries into characters and link them. An entry without a design spec gets one drafted by the Agent first."""
        items = []
        for rid in ids:
            r = self._roster_entry(rid)
            if not r["character_id"]:
                items.append({**(r["spec"] or {}), "id": r["id"], "name": r["name"], "template": r["template"], "idea": r["idea"],
                              **({"category": r["category"]} if r.get("category") in CATEGORIES else {})})
        res = self.create_characters(items, confirm=False)
        for cid in res["created"]:
            self.db.update("roster", cid, character_id=cid)
            try:
                if not self.character(cid)["bible"].get("description"):
                    self.draft_bible(cid)
                if confirm:
                    self.update_bible(cid, {}, True)
            except (RuntimeError, ValueError) as e:
                res["errors"].append({"id": cid, "error": f"design spec: {e}"})
        return res

    # --- roster change proposals: agent plans, the user reviews a diff, only then it is written (with a backup) -----------
    def _catalog(self) -> str:
        return rosterplan.extract_catalog(self.p.world_path.read_text(encoding="utf-8") if self.p.world_path.exists() else "")

    def _roster_state(self) -> str:
        import hashlib

        rows = [(r["id"], r["name"], r["template"], r.get("category"), r.get("race"), r["idea"], r["character_id"])
                for r in self.db.all("SELECT * FROM roster ORDER BY id")]
        world = self.p.world_path.read_text(encoding="utf-8") if self.p.world_path.exists() else ""
        return hashlib.sha1(json.dumps([rows, world], ensure_ascii=False).encode("utf-8")).hexdigest()

    def roster_plan(self, mode: str, request: str = "", remove_ids: list[str] | None = None) -> dict:
        """Ask the Agent for a change (analyze the world / add what the user describes / remove entries) and store it as a pending proposal."""
        import re

        if mode not in ("analyze", "add", "remove"):
            raise ValueError(f"unknown mode {mode!r}")
        request = request.strip()
        if mode == "add" and not request:
            raise ValueError("describe what to add")
        roster = self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")
        if mode == "remove":
            ids = list(dict.fromkeys(remove_ids or []))
            if not ids:
                raise ValueError("pick the entries to remove")
            for rid in ids:
                r = next((x for x in roster if x["id"] == rid), None)
                if not r:
                    raise ValueError(f"unknown roster entry {rid!r}")
                if r["character_id"]:
                    raise ValueError(f"{r['name']} is already built into a character; it cannot be removed from the roster")
        elif not self._world().strip() and mode == "analyze":
            raise ValueError("the world has no documents yet; upload one first")
        templates = self.p.cfg.get("asset_templates", {})
        if not templates:
            raise ValueError("the project has no asset templates")
        world_before = self.p.world_path.read_text(encoding="utf-8") if self.p.world_path.exists() else ""
        res = rosterplan.plan(self.p, mode, request, roster, rosterplan.extract_catalog(world_before), templates, list(CATEGORIES),
                              world=self._world(), remove_ids=remove_ids)
        taken = {r["id"] for r in roster} | {r["id"] for r in self.db.all("SELECT id FROM characters")}
        names = {r["name"] for r in roster}
        add = []
        for c in res.get("add", []):
            if not c.get("name") or c["name"] in names:
                continue
            base = re.sub(r"[^a-z0-9_]+", "_", (c.get("id") or "").lower()).strip("_") or f"asset_{len(add) + 1}"
            rid, n = base, 2
            while rid in taken:
                rid, n = f"{base}_{n}", n + 1
            taken.add(rid)
            names.add(c["name"])
            add.append({"id": rid, "name": c["name"], "template": c["template"] if c.get("template") in templates else next(iter(templates)),
                        "category": c.get("category") if c.get("category") in CATEGORIES else "character", "race": c.get("race") or "",
                        "idea": c.get("idea", ""), "source": c.get("source", "")})
        have = {r["id"]: r for r in roster}
        remove = [{"id": r["id"], "name": have[r["id"]]["name"], "reason": r.get("reason", "")} for r in res.get("remove", [])
                  if r.get("id") in (remove_ids or []) and r["id"] in have and not have[r["id"]]["character_id"]] if mode == "remove" else []
        update = [{"id": u["id"], "category": u["category"], "race": u.get("race") or "", "name": have[u["id"]]["name"],
                   "was": {"category": have[u["id"]].get("category"), "race": have[u["id"]].get("race")}}
                  for u in res.get("update", []) if u.get("id") in have and u.get("category") in CATEGORIES
                  and (have[u["id"]].get("category"), have[u["id"]].get("race") or "") != (u["category"], u.get("race") or "")]
        if not (add or remove or update):
            raise ValueError("the Agent found nothing to change" + (f": {res.get('summary')}" if res.get("summary") else ""))
        catalog = (res.get("catalog") or "").strip()
        if not catalog:
            raise ValueError("the Agent returned no catalogue")
        pid = self.db.insert("roster_proposals", kind=mode, request=request, status="pending", summary=res.get("summary", ""),
                             changes={"add": add, "remove": remove, "update": update, "world_before": world_before,
                                      "world_after": rosterplan.splice_catalog(world_before, catalog), "base": self._roster_state()})
        return self.roster_proposal(pid)

    def roster_proposal(self, pid: int) -> dict:
        import difflib

        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not row:
            raise ValueError(f"unknown proposal {pid!r}")
        ch = row["changes"] or {}
        diff = list(difflib.unified_diff((ch.get("world_before") or "").splitlines(), (ch.get("world_after") or "").splitlines(), "WORLD.md（现在）", "WORLD.md（采用后）", n=2, lineterm=""))
        applied = self.db.all("SELECT id FROM roster_proposals WHERE status = 'applied' ORDER BY id DESC LIMIT 1")
        built = any((self.db.one("SELECT character_id FROM roster WHERE id = ?", a["id"]) or {}).get("character_id") for a in ch.get("add", []))
        return {"id": row["id"], "kind": row["kind"], "request": row["request"], "status": row["status"], "summary": row["summary"],
                "created_at": row["created_at"], "decided_at": row["decided_at"], "backup": bool(row["backup_path"]),
                "add": ch.get("add", []), "remove": ch.get("remove", []), "update": ch.get("update", []), "diff": diff,
                "stale": row["status"] == "pending" and ch.get("base") != self._roster_state(),
                "can_rollback": row["status"] == "applied" and bool(applied) and applied[0]["id"] == row["id"] and not built}

    def roster_proposals(self) -> list[dict]:
        return [self.roster_proposal(r["id"]) for r in self.db.all("SELECT id FROM roster_proposals ORDER BY id DESC LIMIT 30")]

    def roster_apply(self, pid: int) -> dict:
        """Write an approved proposal: back up the roster and WORLD.md, then add / remove / re-classify entries and update the catalogue."""
        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not row:
            raise ValueError(f"unknown proposal {pid!r}")
        if row["status"] != "pending":
            raise ValueError(f"the proposal is {row['status']}, not pending")
        ch = row["changes"]
        if ch.get("base") != self._roster_state():
            raise ValueError("the roster or the world changed since this proposal was made; ask the Agent again")
        old = {r["id"]: r for r in self.db.all("SELECT * FROM roster")}
        for r in ch["remove"]:
            if r["id"] not in old or old[r["id"]]["character_id"]:
                raise ValueError(f"{r['id']} can no longer be removed")
        bdir = self.p.root / "backups" / "roster"
        bdir.mkdir(parents=True, exist_ok=True)
        stamp = now().replace(":", "").replace("-", "")[:15]
        backup = bdir / f"{stamp}_proposal{pid}.json"
        backup.write_text(json.dumps({"proposal": pid, "roster": list(old.values()), "world": ch["world_before"]}, ensure_ascii=False, indent=1), encoding="utf-8")
        for a in ch["add"]:
            self.db.insert("roster", id=a["id"], name=a["name"], template=a["template"], idea=a["idea"], source=a["source"], category=a["category"], race=a["race"])
        with self.db.conn() as c:
            for r in ch["remove"]:
                c.execute("DELETE FROM roster WHERE id = ?", (r["id"],))
        for u in ch["update"]:
            self.db.update("roster", u["id"], category=u["category"], race=u["race"])
        self.p.world_path.write_text(ch["world_after"], encoding="utf-8")
        self.db.update("roster_proposals", pid, status="applied", backup_path=str(backup), decided_at=now(),
                       changes={**ch, "applied": {"removed_rows": [old[r["id"]] for r in ch["remove"]],
                                                  "updated_rows": [{"id": u["id"], **u["was"]} for u in ch["update"]]}})
        return self.roster_proposal(pid)

    def roster_reject(self, pid: int) -> dict:
        row = self.db.one("SELECT status FROM roster_proposals WHERE id = ?", pid)
        if not row or row["status"] != "pending":
            raise ValueError("no such pending proposal")
        self.db.update("roster_proposals", pid, status="rejected", decided_at=now())
        return self.roster_proposal(pid)

    def roster_rollback(self, pid: int) -> dict:
        """Undo the latest applied proposal from its backup: added entries go, removed ones come back, classification and WORLD.md are restored."""
        p = self.roster_proposal(pid)
        if not p["can_rollback"]:
            raise ValueError("only the latest applied proposal can be rolled back, and not after its new entries were built into characters")
        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        ch, ap = row["changes"], row["changes"]["applied"]
        with self.db.conn() as c:
            for a in ch["add"]:
                c.execute("DELETE FROM roster WHERE id = ?", (a["id"],))
        for r in ap["removed_rows"]:
            self.db.insert("roster", **{k: v for k, v in r.items() if k != "character_id" or v})
        for u in ap["updated_rows"]:
            self.db.update("roster", u["id"], category=u["category"], race=u["race"])
        self.p.world_path.write_text(ch["world_before"], encoding="utf-8")
        self.db.update("roster_proposals", pid, status="rolled_back", decided_at=now())
        return self.roster_proposal(pid)

    def draw_sheets_batch(self, n: int) -> list[str]:
        """Queue design sheets for every confirmed character that has none yet."""
        out = []
        for ch in self.db.all("SELECT id FROM characters WHERE bible_status = 'confirmed' AND sheet_id IS NULL"):
            if not self.db.one("SELECT id FROM sheets WHERE character_id = ?", ch["id"]):
                self.draw_sheets(ch["id"], n)
                out.append(ch["id"])
        return out

    def split_roster(self, text: str) -> list[dict]:
        """Agent splits a whole setting document into per-character proposals (nothing is created yet)."""
        import re

        if not text.strip():
            raise ValueError("the document is empty")
        templates = self.p.cfg.get("asset_templates", {})
        taken = {r["id"] for r in self.db.all("SELECT id FROM characters UNION SELECT id FROM roster")}
        out = []
        for c in agent.split_roster(self.p, text.strip(), templates, world=self._world()):
            base = re.sub(r"[^a-z0-9_]+", "_", (c.get("id") or "").lower()).strip("_") or f"char_{len(out) + 1}"
            cid, n = base, 2
            while cid in taken:
                cid, n = f"{base}_{n}", n + 1
            taken.add(cid)
            out.append({**c, "id": cid, "template": c["template"] if c.get("template") in templates else next(iter(templates))})
        return out

    def create_characters(self, items: list[dict], confirm: bool = False) -> dict:
        """Create the proposals as characters with their full design spec (draft unless `confirm`)."""
        created, errors = [], []
        for it in items:
            try:
                self.create_character(it["id"], it["name"], it["template"], it.get("idea", ""))
                self.update_bible(it["id"], {k: v for k, v in it.items() if k in BIBLE_FIELDS and k not in ("name", "idea")}, confirm)
                created.append(it["id"])
            except (ValueError, KeyError) as e:
                errors.append({"id": it.get("id"), "error": str(e)})
        return {"created": created, "errors": errors}

    def update_bible(self, cid: str, fields: dict, confirm: bool = False) -> dict:
        ch = self.character(cid)
        bible = {**ch["bible"], **{k: v for k, v in fields.items() if k in BIBLE_FIELDS}}
        self.db.update("characters", cid, bible=bible, name=bible["name"],
                       bible_status="confirmed" if confirm else ch["bible_status"])
        self._write_character_file(cid)
        return self.character_detail(cid)

    def draft_bible(self, cid: str) -> dict:
        """Agent fills description / key features / forbidden from the idea (status: draft)."""
        ch = self.character(cid)
        t = self.p.cfg.get("asset_templates", {}).get(ch["template"] or "", {})
        draft = agent.draft_bible(self.p, ch, t, ch["bible"].get("idea", ""), world=self._world(), image=self._sheet_ref(cid))
        self.db.update("characters", cid, bible={**ch["bible"], **draft}, bible_status="draft")
        self._write_character_file(cid)
        return self.character_detail(cid)

    def _cell(self, spec: dict, anchor_id: int | None) -> dict:
        sid = spec["id"]
        cands = self.db.all("SELECT id, status, report, play_order FROM candidates WHERE spec_id = ? ORDER BY id", sid)
        gens = self.db.one("SELECT COUNT(*) n FROM generations WHERE spec_id = ? AND status IN ('queued','running')", sid)["n"]
        approved = next((c for c in cands if c["status"] == "approved"), None)
        # once a cell has its pick, the other pending draws are spares (still listed on the spec page), not review work
        reviewable = [] if approved else [c for c in cands if c["status"] == "pending" and c["report"] and "overall" in c["report"]]
        rank = {"pass": 0, "warn": 1, "fail": 2}
        reviewable.sort(key=lambda c: (rank.get(c["report"]["overall"], 3), c["report"]["order"]["mean_step"]))
        if approved:
            status = "approved"
        elif gens or any(c["report"] is None for c in cands):
            status = "drawing"
        elif reviewable:
            status = "review"
        elif any(c["status"] in ("rejected", "error") for c in cands):
            status = "rework"
        else:
            status = "empty"
        show = approved or (reviewable[0] if reviewable else None)
        return {
            "spec_id": sid, "clip": spec["clip"], "direction": spec["direction"], "status": status,
            "pending_draws": gens, "to_review": len(reviewable),
            "rejected": sum(c["status"] == "rejected" for c in cands), "candidates": len(cands),
            "show_candidate": show and {"id": show["id"], "play_order": show["play_order"],
                                        "frames": len((show["report"] or {}).get("conversion", {}).get("native_sizes", []))},
            "is_anchor": bool(approved and anchor_id and approved["id"] == anchor_id),
        }

    def character_detail(self, cid: str) -> dict:
        ch = self.character(cid)
        specs = self.db.all("SELECT * FROM specs WHERE character_id = ? ORDER BY id", cid)
        cells = [self._cell(s, ch["anchor_candidate_id"]) for s in specs]
        aset = ch["bible"].get("animation_set")
        labels = {c["clip"]: c.get("label", c["clip"]) for c in self.p.cfg["animation_sets"].get(aset, [])}
        t = self.p.cfg.get("asset_templates", {}).get(ch["template"] or "", {})
        anchor = t.get("identity_anchor")
        sheets = [{k: s[k] for k in ("id", "status", "pick", "error", "created_at")}
                  for s in self.db.all("SELECT * FROM sheets WHERE character_id = ? ORDER BY id", cid)]
        src = self.db.one("SELECT idea, source FROM roster WHERE character_id = ?", cid)
        return {
            **ch, "sheets": sheets, "roster_source": src, "cells": cells, "clip_labels": labels, "template_label": t.get("label"),
            "draws_per_cell": t.get("draws_per_cell", 4), "anchor_slot": anchor,
            "progress": {"approved": sum(c["status"] == "approved" for c in cells), "total": len(cells),
                         "review": sum(c["to_review"] for c in cells), "drawing": sum(c["pending_draws"] for c in cells)},
        }

    def list_characters(self) -> list[dict]:
        out = []
        for ch in self.db.all("SELECT id FROM characters ORDER BY created_at, id"):
            d = self.character_detail(ch["id"])
            # overview thumbnail: the anchor clip, else the first approved cell, else the first cell with a draw to review
            shown = [c for c in d["cells"] if c["show_candidate"]]
            pick = next((c for c in shown if c["status"] == "approved"), shown[0] if shown else None)
            thumb = d["anchor_candidate_id"] or (pick and pick["show_candidate"]["id"])
            out.append({**{k: d[k] for k in ("id", "name", "template", "template_label", "asset_class", "bible_status", "progress", "anchor_candidate_id", "sheet_id")},
                        "thumb_candidate_id": thumb, "category": asset_category(d["asset_class"], d["bible"])})
        return out

    def fill(self, cid: str, per_cell: int | None = None, only_anchor: bool = False) -> dict:
        """Queue draws for every cell that has no approved asset, nothing in flight and
        nothing waiting for review (§21.2 ④). `only_anchor` draws just the identity cell."""
        d = self.character_detail(cid)
        n = per_cell or d["draws_per_cell"]
        cells = [c for c in d["cells"] if c["status"] in ("empty", "rework")]
        if only_anchor and d["anchor_slot"]:
            a = d["anchor_slot"]
            cells = [c for c in d["cells"] if c["clip"] == a["clip"] and c["direction"] == a["direction"] and c["status"] in ("empty", "rework")]
        gens = []
        for c in cells:
            gens += self.draw(c["spec_id"], n)
        return {"cells": len(cells), "draws": len(gens), "generations": gens}

    def set_anchor(self, cid: str, candidate_id: int) -> dict:
        """The approved identity-anchor pick of this character (§21.2 ③)."""
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        if spec["character_id"] != cid:
            raise ValueError("candidate belongs to another character")
        if cand["status"] != "approved":
            self.approve(candidate_id)
        self.db.update("characters", cid, anchor_candidate_id=candidate_id)
        self._anchor_ref(cid, rebuild=True)
        return self.character_detail(cid)

    # --- identity anchor: later draws attach it, conversion locks its palette, G7 compares against it ------------------
    def _anchor(self, cid: str) -> dict | None:
        aid = self.character(cid)["anchor_candidate_id"]
        cand = aid and self.db.one("SELECT * FROM candidates WHERE id = ?", aid)
        return cand if cand and cand.get("conv_dir") and Path(cand["conv_dir"], "frames").is_dir() else None

    def _identity(self, cid: str) -> dict | None:
        a = self._anchor(cid)
        if not a:
            return None
        key = (a["id"], a["conv_dir"])
        if _identity_cache.get(cid, (None,))[0] != key:
            _identity_cache[cid] = (key, identity_from_frames(self._frames(a)))
        return _identity_cache[cid][1]

    def _anchor_ref(self, cid: str, rebuild: bool = False) -> Path | None:
        """The anchor clip as a reference image: its frames side by side on the chroma background, scaled up 4x so the
        model sees the pixel clusters (the design sheet shows the character, this shows how it is drawn in pixels)."""
        a = self._anchor(cid)
        if not a:
            return None
        out = self.p.approved_dir / cid / "anchor_ref.png"
        if rebuild or not out.is_file():
            frames = self._frames(a)
            h, w = frames[0].shape[:2]
            img = Image.new("RGBA", (w * len(frames) + 8 * (len(frames) + 1), h + 16), (*self.p.chroma_rgb(), 255))
            for i, f in enumerate(frames):
                img.alpha_composite(Image.fromarray(f, "RGBA"), (8 + i * (w + 8), 8))
            out.parent.mkdir(parents=True, exist_ok=True)
            img.convert("RGB").resize((img.width * 4, img.height * 4), Image.NEAREST).save(out)
        return out

    def _refs(self, spec: dict) -> list[Path]:
        refs = [r for r in (self._sheet_ref(spec["character_id"]),) if r]
        a = self._anchor(spec["character_id"])
        if refs and a and a["spec_id"] != spec["id"]:   # the prompt calls it the second image
            refs.append(self._anchor_ref(spec["character_id"]))
        if self.video_ref_path(spec["id"]).is_file():   # the motion reference video's frames are the last image (the prompt says so)
            refs.append(self.video_ref_path(spec["id"]))
        if spec["clip_def"].get("pose_guide"):   # the pose guide is always the last image (the prompt says so)
            from .imaging.poseguide import guide_path

            cols, rows = self.p.sheet_layout(spec["clip_def"]["frames"])
            refs.append(guide_path(self.p.root, spec["clip_def"]["pose_guide"], spec["direction"], tuple(self.p.gen["canvas"]), cols, rows,
                                   spec["clip_def"]["frames"]))
        return refs

    # --- motion reference video (Google Flow) -------------------------------------------------------------
    def video_ref_path(self, spec_id: int) -> Path:
        return self.p.root / "videos" / f"spec_{spec_id}_ref.png"

    def flow_info(self, spec_id: int) -> dict:
        s = self.spec(spec_id)
        ch = self.character(s["character_id"])
        base = f"/api/projects/{self.p.id}/specs/{spec_id}"
        return {"prompt": flow_prompt(self.p, ch, s["clip_def"], s["direction"]), "negative": FLOW_NEGATIVE,
                "ref_image": f"{base}/flow_ref.png", "sheet_image": f"{base}/flow_sheet.png",
                "video_ref": f"{base}/video_ref.png" if s["video_ref"] else None}

    def flow_first_frame(self, spec_id: int) -> Image.Image:
        from .imaging.videoref import character_first_frame

        s = self.spec(spec_id)
        ref = self._sheet_ref(s["character_id"])
        if ref is None:
            raise ValueError("the character has no approved design sheet yet")
        return character_first_frame(ref, s["direction"], self.p.chroma_rgb())

    def import_video(self, spec_id: int, video: Path, direct: bool = False) -> dict:
        """Cut the walk cycle out of a generated video into a reference grid for this spec; optionally also make a candidate straight from it."""
        from .imaging.videoref import extract_reference

        s = self.spec(spec_id)
        cols, rows = self.p.sheet_layout(s["clip_def"]["frames"])
        grid, info = extract_reference(video, s["clip_def"]["frames"], tuple(self.p.gen["canvas"]), cols, rows)
        if s["direction"] == "w":   # reference videos are made facing right: mirror every cell
            cw, chh = grid.width // cols, grid.height // rows
            out = grid.copy()
            for r in range(rows):
                for c in range(cols):
                    box = (c * cw, r * chh, (c + 1) * cw, (r + 1) * chh)
                    out.paste(grid.crop(box).transpose(Image.FLIP_LEFT_RIGHT), box)
            grid = out
        dst = self.video_ref_path(spec_id)
        dst.parent.mkdir(parents=True, exist_ok=True)
        grid.save(dst)
        cand = self.import_raw(spec_id, dst) if direct else None
        return {"video_ref": f"/api/projects/{self.p.id}/specs/{spec_id}/video_ref.png", "candidate": cand, **info}

    # --- character design sheets (§23) -----------------------------------------------------------
    def draw_sheets(self, cid: str, n: int) -> list[int]:
        """Queue n design-sheet draws for the character (one image each; pick the best, it becomes the reference)."""
        self.character(cid)
        ids = [self.db.insert("sheets", character_id=cid, status="queued") for _ in range(n)]
        for sid in ids:
            _jobs.put((self.p.id, "sheet", sid))
        _ensure_worker()
        return ids

    def run_sheet(self, sid: int) -> None:
        row = self.db.one("SELECT * FROM sheets WHERE id = ?", sid)
        ch = self.character(row["character_id"])
        run_dir = self.p.runs_dir / f"sheet_{sid:05d}"
        self.db.update("sheets", sid, status="running", run_dir=str(run_dir))
        try:
            prompt = compile_sheet_prompt(self.p, ch)
            if fakegen.enabled():
                meta = fakegen.generate_sheet(prompt, run_dir)
            else:
                meta = generation.generate(prompt, [], run_dir, self.p.gen["timeout_s"], REPO_ROOT)
        except Exception as e:
            self.db.update("sheets", sid, status="failed", error=str(e))
            return
        self.db.update("sheets", sid, status=meta["status"], meta=meta, raw_path=(meta["images"] or [None])[0])

    def import_sheet(self, cid: str, src: Path, approve: bool = True) -> dict:
        """Use an existing picture (a concept board crop, hand-drawn art ...) as the design sheet: no quota."""
        self.character(cid)
        src = Path(src)
        if not src.is_file():
            raise ValueError(f"not a file: {src}")
        sid = self.db.insert("sheets", character_id=cid, status="done")
        run_dir = self.p.runs_dir / f"sheet_{sid:05d}"
        run_dir.mkdir(parents=True, exist_ok=True)
        dst = run_dir / "raw_1.png"
        Image.open(src).convert("RGB").save(dst)
        self.db.update("sheets", sid, run_dir=str(run_dir), raw_path=str(dst), meta={"status": "done", "images": [str(dst)], "imported_from": str(src)})
        return self.approve_sheet(cid, sid) if approve else self.character_detail(cid)

    def sheet(self, sid: int) -> dict:
        s = self.db.one("SELECT * FROM sheets WHERE id = ?", sid)
        if not s:
            raise KeyError(f"unknown sheet {sid}")
        return s

    def approve_sheet(self, cid: str, sid: int) -> dict:
        """The character's reference design sheet: later animation draws attach this image."""
        s = self.sheet(sid)
        if s["character_id"] != cid or not s["raw_path"]:
            raise ValueError("sheet has no image or belongs to another character")
        self.db.update("sheets", sid, pick="approved")
        for other in self.db.all("SELECT id FROM sheets WHERE character_id = ? AND pick = 'approved' AND id != ?", cid, sid):
            self.db.update("sheets", other["id"], pick="pending")
        dst = self.p.approved_dir / cid / "design_sheet.png"
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy(s["raw_path"], dst)
        self.db.update("characters", cid, sheet_id=sid)
        return self.character_detail(cid)

    def reject_sheet(self, cid: str, sid: int) -> dict:
        s = self.sheet(sid)
        self.db.update("sheets", sid, pick="rejected")
        if self.character(cid)["sheet_id"] == sid:
            self.db.update("characters", cid, sheet_id=None)
            (self.p.approved_dir / cid / "design_sheet.png").unlink(missing_ok=True)
        return self.character_detail(cid)

    def _sheet_ref(self, cid: str) -> Path | None:
        sid = self.character(cid)["sheet_id"]
        raw = sid and self.sheet(sid)["raw_path"]
        return Path(raw) if raw and Path(raw).is_file() else None

    def review_queue(self) -> list[dict]:
        """Every converted, pending candidate of a cell that has no approved pick yet, across characters, best first per cell."""
        rows = self.db.all(
            "SELECT c.id, c.spec_id, c.report, c.play_order, c.play_ms, c.edits, c.created_at, s.character_id, s.clip, s.direction, ch.name AS character_name "
            "FROM candidates c JOIN specs s ON s.id = c.spec_id JOIN characters ch ON ch.id = s.character_id "
            "WHERE c.status = 'pending' AND c.report IS NOT NULL "
            "AND NOT EXISTS (SELECT 1 FROM candidates a WHERE a.spec_id = c.spec_id AND a.status = 'approved') "
            "ORDER BY s.character_id, s.id, c.id")
        rows = [r for r in rows if "overall" in (r["report"] or {})]
        labels: dict[str, dict] = {}
        for r in rows:
            ch = labels.get(r["character_id"])
            if ch is None:
                aset = (self.character(r["character_id"])["bible"] or {}).get("animation_set")
                ch = labels[r["character_id"]] = {c["clip"]: c.get("label", c["clip"]) for c in self.p.cfg["animation_sets"].get(aset, [])}
            r["clip_label"] = ch.get(r["clip"], r["clip"])
        rank = {"pass": 0, "warn": 1, "fail": 2}
        rows.sort(key=lambda r: (r["character_id"], r["spec_id"], rank.get(r["report"]["overall"], 3), (r["report"].get("order") or {}).get("mean_step", 99)))
        return rows

    def character(self, cid: str) -> dict:
        c = self.db.one("SELECT * FROM characters WHERE id = ?", cid)
        if not c:
            raise KeyError(f"unknown character {cid!r}")
        return c

    # --- specs -------------------------------------------------------------------------
    def create_spec(self, character_id: str, clip: str, direction: str) -> dict:
        ch = self.character(character_id)
        aset = ch["bible"].get("animation_set")
        cdef = self.p.clip_def(aset, clip)
        if direction not in cdef["directions"]:
            raise ValueError(f"{clip!r} is not generated for direction {direction!r} ({cdef['directions']})")
        sid = self.db.insert("specs", character_id=character_id, animation_set=aset, clip=clip, direction=direction)
        return self.spec(sid)

    def spec(self, sid: int) -> dict:
        s = self.db.one("SELECT * FROM specs WHERE id = ?", sid)
        if not s:
            raise KeyError(f"unknown spec {sid}")
        s["clip_def"] = self.p.clip_def(s["animation_set"], s["clip"])
        reasons = [r for row in self.db.all("SELECT reject_reasons FROM candidates WHERE spec_id = ? AND status = 'rejected'", sid)
                   for r in (row["reject_reasons"] or [])]
        s["rework_hints"] = rework_hints(reasons)
        cls = self.p.cls(self.character(s["character_id"])["asset_class"])
        s["video_ref"] = self.video_ref_path(sid).is_file()
        s["prompt"] = compile_prompt(self.p, self.character(s["character_id"]), s["clip_def"], s["direction"], s["rework_hints"],
                                     reference=self._sheet_ref(s["character_id"]) is not None,
                                     anchor=bool((a := self._anchor(s["character_id"])) and a["spec_id"] != sid),
                                     static=bool(cls.get("static")), block_px=cls.get("block_hint_px", 6), view=cls.get("view"),
                                     pose_guide=bool(s["clip_def"].get("pose_guide")), video_ref=s["video_ref"],
                                     pose_legs=str(s["clip_def"].get("pose_guide") or "").endswith("_legs"),
                                     pose_steps=self._pose_steps(s["clip_def"]))
        return s

    def list_specs(self) -> list[dict]:
        rows = self.db.all("SELECT * FROM specs ORDER BY id")
        for r in rows:
            r["counts"] = {x["status"]: x["n"] for x in self.db.all(
                "SELECT status, COUNT(*) n FROM candidates WHERE spec_id = ? GROUP BY status", r["id"])}
        return rows

    # --- gacha -------------------------------------------------------------------------
    def draw(self, spec_id: int, n: int, engine: str = "codex") -> list[int]:
        self.spec(spec_id)
        if engine not in generation.ENGINES:
            raise ValueError(f"unknown engine {engine}")
        ids = [self.db.insert("generations", spec_id=spec_id, status="queued", engine=engine) for _ in range(n)]
        for gid in ids:
            _jobs.put((self.p.id, "gen", gid))
        _ensure_worker()
        return ids

    def run_generation(self, gen_id: int) -> None:
        g = self.db.one("SELECT * FROM generations WHERE id = ?", gen_id)
        spec = self.spec(g["spec_id"])
        run_dir = self.p.runs_dir / f"gen_{gen_id:05d}"
        self.db.update("generations", gen_id, status="running", run_dir=str(run_dir))
        try:
            if fakegen.enabled():  # offline loop: no Codex, no quota (fakegen.py)
                band = self.p.cls(self.character(spec["character_id"])["asset_class"]).get("native_height_px")
                meta = fakegen.generate(spec["prompt"], [], run_dir, self.p.gen["timeout_s"], REPO_ROOT,
                                        native_height=sum(band) // 2 if band else 66)
            else:
                meta = generation.generate(spec["prompt"], self._refs(spec), run_dir, self.p.gen["timeout_s"], REPO_ROOT,
                                           engine=g["engine"] or "codex")
        except Exception as e:
            self.db.update("generations", gen_id, status="failed", error=str(e))
            return
        self.db.update("generations", gen_id, status=meta["status"], meta=meta)
        for raw in meta["images"]:
            self._add_candidate(gen_id, spec["id"], Path(raw))

    def import_raw(self, spec_id: int, raw: Path) -> int:
        """Register an existing sheet as a candidate (no generation cost). For tests and
        for sheets made outside the tool."""
        self.spec(spec_id)
        gid = self.db.insert("generations", spec_id=spec_id, status="imported")
        run_dir = self.p.runs_dir / f"gen_{gid:05d}"
        run_dir.mkdir(parents=True, exist_ok=True)
        dst = run_dir / "raw_1.png"
        shutil.copy(raw, dst)
        self.db.update("generations", gid, run_dir=str(run_dir), meta={"source": str(raw), "images": [str(dst)]})
        return self._add_candidate(gid, spec_id, dst)

    def _add_candidate(self, gen_id: int, spec_id: int, raw: Path) -> int:
        cid = self.db.insert("candidates", generation_id=gen_id, spec_id=spec_id, raw_path=str(raw))
        try:
            self.process_candidate(cid)
        except Exception as e:
            self.db.update("candidates", cid, status="error", report={"error": str(e)})
        return cid

    # --- conversion + gates ----------------------------------------------------------------
    @staticmethod
    def _pose_steps(cdef: dict) -> list[str] | None:
        if not cdef.get("pose_guide") or cdef["frames"] != 8:
            return None
        from .imaging.poseguide import pose_text

        return pose_text(8, legs_only=str(cdef["pose_guide"]).endswith("_legs"))

    @staticmethod
    def _pose_expected(cdef: dict, direction: str):
        if not cdef.get("pose_guide"):
            return None
        from .imaging.poseguide import expected_signals

        return direction, expected_signals(direction, cdef["frames"])

    def process_candidate(self, cid: int) -> dict:
        cand = self.candidate(cid)
        spec = self.spec(cand["spec_id"])
        ch = self.character(spec["character_id"])
        cls = self.p.cls(ch["asset_class"])
        cdef = spec["clip_def"]
        layout = self.p.sheet_layout(cdef["frames"])
        sheet = Image.open(cand["raw_path"])
        static = bool(cls.get("static"))
        # the anchor clip is the character's identity: its colours become the locked palette and G7's yardstick
        anchor = self._anchor(ch["id"])
        identity = self._identity(ch["id"]) if anchor and anchor["id"] != cid and not static else None
        lock = identity["palette"] if identity is not None and self.p.art.get("lock_palette", True) else None
        conv = convert_sheet(sheet, self.p.chroma_rgb(), cdef["frames"], cls.get("palette_colors") or self.p.art["palette_colors"],
                             tuple(cls["cell"]) if cls.get("cell") else None, single=static, palette=lock,
                             equalize=gate_profile(cdef) == LOCOMOTION,
                             target_height=self._own_height(ch["id"], cid) if gate_profile(cdef) == LOCOMOTION else None)
        if cdef.get("mirror_half") and spec["direction"] in ("s", "n") and len(conv.frames) % 2 == 0:
            conv.frames = mirror_half(conv.frames)
            conv.notes.append("second half mirrored from the first")
        report = run_static(sheet, conv, self.p, cls) if static else run_all(
            sheet, conv, self.p, cls, layout, cdef["frames"], front_view=spec["direction"] in ("s", "n"), profile=gate_profile(cdef),
            identity=identity, pose=self._pose_expected(cdef, spec["direction"]), own_height=self._own_height(ch["id"], cid))
        report["conversion"] = {"cell": conv.cell, "block_px": conv.block_px, "native_sizes": conv.native_sizes, "notes": conv.notes}

        out = Path(cand["raw_path"]).parent / f"cand_{cid:05d}"
        (out / "frames").mkdir(parents=True, exist_ok=True)
        for i, f in enumerate(conv.frames, 1):
            Image.fromarray(f, "RGBA").save(out / "frames" / f"{i:02d}.png")
        order = report["order"]["order"]
        self._render(out, conv.frames, order, cdef["ms"])
        status = "pending" if cand["status"] == "error" else cand["status"]
        shutil.rmtree(out / "frames_orig", ignore_errors=True)  # a fresh conversion drops manual touch-ups
        self.db.update("candidates", cid, conv_dir=str(out), report=report, play_order=order, play_ms=None, edits=None, status=status)
        return self.candidate(cid)

    def _render(self, out: Path, frames, order, ms) -> None:
        sheet_image(frames, order).save(out / "sheet.png")
        preview_gif(frames, order, ms, out / "preview.gif")

    def _frames(self, cand: dict):
        import numpy as np

        return [np.asarray(Image.open(p).convert("RGBA")) for p in sorted(Path(cand["conv_dir"], "frames").glob("*.png"))]

    # --- review ------------------------------------------------------------------------
    def candidate(self, cid: int) -> dict:
        c = self.db.one("SELECT * FROM candidates WHERE id = ?", cid)
        if not c:
            raise KeyError(f"unknown candidate {cid}")
        return c

    def _own_height(self, character_id: str, exclude_cid: int) -> float | None:
        """Median native height of the character's approved clips: the size every new draw of it should match."""
        rows = self.db.all("SELECT c.id, c.report FROM candidates c JOIN specs s ON s.id = c.spec_id "
                           "WHERE s.character_id = ? AND c.status = 'approved' AND c.id != ?", character_id, exclude_cid)
        hs = [r["report"]["gates"]["G6_size"]["native_height"] for r in rows
              if r["report"] and "G6_size" in r["report"].get("gates", {}) and "native_height" in r["report"]["gates"]["G6_size"]]
        return float(np.median(hs)) if len(hs) >= 2 else None

    def list_candidates(self, spec_id: int) -> list[dict]:
        return self.db.all("SELECT c.*, g.engine AS engine FROM candidates c JOIN generations g ON g.id = c.generation_id "
                           "WHERE c.spec_id = ? ORDER BY c.id", spec_id)

    def set_order(self, cid: int, order: list[int]) -> dict:
        return self.set_animation(cid, order)

    def set_animation(self, cid: int, order: list[int], durations: list[int] | None = None, edits: dict | None = None) -> dict:
        """Save the playback order, optional per-frame durations (ms, aligned with `order`) and
        manual frame edits (None keeps the current ones, {} clears them). Originals stay in
        frames_orig/, so edits can always be redone from the converted frames."""
        cand = self.candidate(cid)
        conv = Path(cand["conv_dir"])
        if edits is not None:
            orig = conv / "frames_orig"
            if not orig.exists():
                shutil.copytree(conv / "frames", orig)
            originals = {int(p.stem): np.asarray(Image.open(p).convert("RGBA")) for p in sorted(orig.glob("*.png"))}
            h, w = next(iter(originals.values())).shape[:2]
            edits = clean_edits(edits, len(originals), (h, w))
            for k, arr in originals.items():
                Image.fromarray(apply_edit(arr, edits[str(k)]) if str(k) in edits else arr, "RGBA").save(conv / "frames" / f"{k:02d}.png")
            self.db.update("candidates", cid, edits=edits or None)
        frames = self._frames(cand)
        # Any non-empty sequence of valid frame numbers: reorder, drop or repeat frames.
        if not order or not set(order) <= set(range(1, len(frames) + 1)):
            raise ValueError(f"order must use frame numbers 1..{len(frames)}")
        if durations is not None and (len(durations) != len(order) or not all(20 <= d <= 5000 for d in durations)):
            raise ValueError("durations must be one value of 20-5000 ms per frame in the order")
        spec = self.spec(cand["spec_id"])
        default = spec["clip_def"]["ms"]
        if durations is not None and all(d == default for d in durations):
            durations = None
        self._render(conv, frames, order, durations or default)
        self.db.update("candidates", cid, play_order=order, play_ms=durations)
        return self.candidate(cid)

    def reject(self, cid: int, reasons: list[str]) -> dict:
        self.db.update("candidates", cid, status="rejected", reject_reasons=reasons)
        return self.candidate(cid)

    # Gates whose failure means the animation is broken (not just off-size): approval is refused unless forced.
    BLOCKING_GATES = ("G1_background", "G2_layout", "G8_gait")

    def approve(self, cid: int, approved_by: str = "user", force: bool = False) -> dict:
        """Promote a candidate into projects/<id>/assets/approved/<character>/<clip>_<dir>/ (§8.3)."""
        cand = self.candidate(cid)
        if cand["status"] == "error":
            raise ValueError("cannot approve a candidate that failed conversion")
        gates = (cand.get("report") or {}).get("gates", {})
        broken = [k for k in self.BLOCKING_GATES if gates.get(k, {}).get("verdict") == "fail"]
        if broken and not force:
            raise ValueError(f"candidate {cid} fails {', '.join(broken)}: " + "; ".join(
                f"{k}: {gates[k].get('fails')}" for k in broken if gates[k].get("fails")) + " (pass force=True to approve anyway)")
        spec = self.spec(cand["spec_id"])
        cdef = spec["clip_def"]
        # One approved asset per cell: a new pick puts the previous one back into review.
        replaced = [prev["id"] for prev in self.db.all("SELECT id FROM candidates WHERE spec_id = ? AND status = 'approved' AND id != ?", spec["id"], cid)]
        for prev in replaced:
            self.db.update("candidates", prev, status="pending")
        dst = self.p.approved_dir / spec["character_id"] / f"{spec['clip']}_{spec['direction']}"
        if dst.exists():
            shutil.rmtree(dst)  # re-approval replaces the previous pick for this clip
        (dst / "frames").mkdir(parents=True)
        src = Path(cand["conv_dir"])
        for f in (src / "frames").glob("*.png"):
            shutil.copy(f, dst / "frames" / f.name)
        shutil.copy(src / "sheet.png", dst / "sheet.png")
        shutil.copy(src / "preview.gif", dst / "preview.gif")
        shutil.copy(cand["raw_path"], dst / "source_raw.png")
        rep = cand["report"]
        asset = {
            "asset_id": f"{spec['character_id']}/{spec['clip']}_{spec['direction']}",
            "project": self.p.id, "status": "approved", "approved_by": approved_by, "approved_at": now(),
            "character": spec["character_id"], "clip": spec["clip"], "direction": spec["direction"],
            "playback": {"order": cand["play_order"], "duration_ms": cdef["ms"], "loop": cdef["loop"],
                         **({"durations_ms": cand["play_ms"]} if cand.get("play_ms") else {})},
            "cell": rep["conversion"]["cell"],
            "provenance": {"candidate_id": cid, "edited": bool(cand.get("edits")), "generation_id": cand["generation_id"], "prompt": spec["prompt"],
                           "gates": {k: v["verdict"] for k, v in rep["gates"].items()}},
        }
        (dst / "asset.json").write_text(json.dumps(asset, indent=2, ensure_ascii=False), encoding="utf-8")
        aid = self.db.insert("assets", candidate_id=cid, spec_id=spec["id"], path=str(dst), approved_at=now())
        self.db.update("candidates", cid, status="approved")
        self.db.update("specs", spec["id"], status="approved")
        return {"asset_id": aid, "path": str(dst), "replaced": replaced, **asset}

    def unapprove(self, cid: int, restore: int | None = None) -> dict:
        """Undo an approval: drop the promoted asset and put the candidate back into review.
        `restore` re-approves the pick this one had replaced (approve() reports it as `replaced`)."""
        cand = self.candidate(cid)
        if cand["status"] != "approved":
            raise ValueError("candidate is not approved")
        spec = self.spec(cand["spec_id"])
        dst = self.p.approved_dir / spec["character_id"] / f"{spec['clip']}_{spec['direction']}"
        if dst.exists():
            shutil.rmtree(dst)
        with self.db.conn() as c:
            c.execute("DELETE FROM assets WHERE candidate_id = ?", (cid,))
        self.db.update("candidates", cid, status="pending")
        self.db.update("specs", spec["id"], status="open")
        if restore is not None:
            self.approve(restore, force=True)
        return self.candidate(cid)

    def unreject(self, cid: int) -> dict:
        cand = self.candidate(cid)
        if cand["status"] != "rejected":
            raise ValueError("candidate is not rejected")
        self.db.update("candidates", cid, status="pending", reject_reasons=None)
        return self.candidate(cid)

    # --- export --------------------------------------------------------------------------
    def export_unity(self, assets_dir: Path) -> dict:
        """Write every approved clip as <clip>.png + <clip>.pixelpipe.json for the Unity
        importer (unity/com.pixelpipe.importer). One folder per character. Assets not in
        the workbench format (e.g. hand-curated spike assets) are skipped and reported."""
        written, skipped = [], []
        for a in sorted(self.p.approved_dir.glob("*/*/asset.json")):
            meta = json.loads(a.read_text(encoding="utf-8"))
            if not {"character", "clip", "direction"} <= meta.keys() or not (a.parent / "sheet.png").exists():
                skipped.append(str(a.parent.relative_to(self.p.approved_dir)))
                continue
            sheet = Image.open(a.parent / "sheet.png")
            n = len(meta["playback"]["order"])
            cw, ch = sheet.width // n, sheet.height
            clip = f"{meta['clip']}_{meta['direction']}"
            cls = self.p.cls(self.character(meta["character"])["asset_class"])
            pivot = [0.5, 0.5] if cls.get("pivot") == "center" else [(cw // 2) / cw, 0.0]
            out = Path(assets_dir) / meta["character"]
            out.mkdir(parents=True, exist_ok=True)
            sheet.save(out / f"{clip}.png")
            manifest = {
                "pixelpipe_version": 1, "character": meta["character"], "clip": clip, "texture": f"{clip}.png",
                "cell": [cw, ch], "ppu": self.p.art["ppu"], "pivot": pivot, "loop": meta["playback"]["loop"],
                "source": meta["asset_id"],
                "frames": [{"name": f"{clip}_{i:02d}", "rect": [i * cw, 0, cw, ch],
                            "duration_ms": (meta["playback"].get("durations_ms") or [meta["playback"]["duration_ms"]] * n)[i]}
                           for i in range(n)],
            }
            (out / f"{clip}.pixelpipe.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
            written.append(str(out / f"{clip}.png"))
        return {"written": written, "skipped": skipped}
