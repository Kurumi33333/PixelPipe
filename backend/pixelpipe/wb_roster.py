"""World documents, the asset roster and Agent-planned roster changes (proposal -> diff -> approve -> backup -> rollback).

Mixed into Workbench; uses `self.p` (project) and `self.db` (store).
"""
from __future__ import annotations

import json

from . import rosterplan
from .store import now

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


class RosterMixin:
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
        ch = self.db.one("SELECT bible_status, sheet_id, asset_class, bible FROM characters WHERE id = ?", r["character_id"]) if r["character_id"] else None
        stage = "new" if not ch else "designed" if ch["sheet_id"] else "confirmed" if ch["bible_status"] == "confirmed" else "draft"
        # a built entry sits on the same shelf as its asset in the sidebar, whatever the roster row says
        category = asset_category(ch["asset_class"], ch["bible"] or {}) if ch else r.get("category")
        sheets = [{"id": s["id"], "status": s["status"], "pick": s["pick"]}
                  for s in self.db.all("SELECT id, status, pick FROM sheets WHERE character_id = ? AND pick != 'rejected' ORDER BY id", r["character_id"])] if ch else []
        return {**r, "category": category, "spec": r["spec"] or {}, "stage": stage, "sheet_id": ch["sheet_id"] if ch else None, "sheets": sheets}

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

    def reserved(self, cid: str) -> dict:
        """The unbuilt roster entry an asset is built from. Assets only come out of the roster: what it lacks is added there first."""
        r = self.db.one("SELECT * FROM roster WHERE id = ?", cid)
        if not r:
            raise ValueError(f"{cid!r} is not in the asset roster; add it there first (an Agent proposal reserves its place)")
        if r["character_id"]:
            raise ValueError(f"roster entry {cid!r} is already built")
        return r

    def build_reserved(self, cid: str, name: str = "", template: str = "", idea: str = "") -> dict:
        """One asset from its roster entry; the fields given override the entry's."""
        r = self.reserved(cid)
        self.create_character(cid, name or r["name"], template or r["template"], idea or r["idea"])
        if r.get("category") in CATEGORIES:
            self.update_bible(cid, {"category": r["category"]})
        self.db.update("roster", cid, character_id=cid)
        return self.character_detail(cid)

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

        if mode not in ("analyze", "add", "remove", "adopt"):
            raise ValueError(f"unknown mode {mode!r}")
        if mode == "adopt":
            return self._plan_adopt()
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

    def roster_orphans(self) -> list[dict]:
        """Built assets that have no roster entry (made before the roster existed, or synced from characters/*.json)."""
        linked = {r["character_id"] for r in self.db.all("SELECT character_id FROM roster WHERE character_id IS NOT NULL")}
        return [{**c, "category": asset_category(c["asset_class"], c["bible"] or {})}
                for c in self.db.all("SELECT id, name, template, asset_class, bible FROM characters ORDER BY created_at, id") if c["id"] not in linked]

    def _plan_adopt(self) -> dict:
        """No Agent needed: every orphan asset gets a roster entry (linked to it) and a catalogue line, reviewed like any proposal."""
        from .rosterplan import CATEGORY_LABEL

        roster = {r["id"]: r for r in self.db.all("SELECT * FROM roster")}
        add, link = [], []
        for c in self.roster_orphans():
            r = roster.get(c["id"])
            if r and not r["character_id"]:
                link.append({"id": r["id"], "name": r["name"]})  # its unbuilt entry is already there: just connect the two
            elif not r:
                b = c["bible"] or {}
                add.append({"id": c["id"], "name": c["name"], "template": c["template"] or "", "category": c["category"], "race": b.get("race") or "",
                            "idea": b.get("idea") or b.get("description") or "", "source": "", "character_id": c["id"]})
        if not (add or link):
            raise ValueError("every built asset is already in the roster")
        world_before = self.p.world_path.read_text(encoding="utf-8") if self.p.world_path.exists() else ""
        world_after = world_before
        if add:
            lines = ["## 收编的已有资产"]
            for cat, label in CATEGORY_LABEL.items():
                items = [a for a in add if a["category"] == cat]
                if items:
                    lines += ["", f"### {label}", *[f"- {a['name']}（{a['id']}）" + (f"：{a['idea']}" if a["idea"] else "") for a in items]]
            world_after = rosterplan.splice_catalog(world_before, (self._catalog() + "\n\n" + "\n".join(lines)).strip())
        summary = f"收编 {len(add)} 个已建成、但不在设定集里的资产" + (f"；{len(link)} 个同 ID 的未建条目直接关联到已有资产" if link else "")
        pid = self.db.insert("roster_proposals", kind="adopt", request="", status="pending", summary=summary,
                             changes={"add": add, "remove": [], "update": [], "link": link, "world_before": world_before,
                                      "world_after": world_after, "base": self._roster_state()})
        return self.roster_proposal(pid)

    def _sync_category(self, rid: str, category: str | None) -> None:
        """A built entry's re-classification moves its asset to the same sidebar shelf."""
        r = self.db.one("SELECT character_id FROM roster WHERE id = ?", rid)
        if r and r["character_id"]:
            self.update_bible(r["character_id"], {"category": category})

    def roster_proposal(self, pid: int) -> dict:
        import difflib

        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not row:
            raise ValueError(f"unknown proposal {pid!r}")
        ch = row["changes"] or {}
        diff = list(difflib.unified_diff((ch.get("world_before") or "").splitlines(), (ch.get("world_after") or "").splitlines(), "WORLD.md（现在）", "WORLD.md（采用后）", n=2, lineterm=""))
        applied = self.db.all("SELECT id FROM roster_proposals WHERE status = 'applied' ORDER BY id DESC LIMIT 1")
        # entries built after the proposal pin it (adopted ones arrived built): rolling back would orphan that work
        built = any((self.db.one("SELECT character_id FROM roster WHERE id = ?", a["id"]) or {}).get("character_id")
                    for a in ch.get("add", []) if not a.get("character_id"))
        return {"id": row["id"], "kind": row["kind"], "request": row["request"], "status": row["status"], "summary": row["summary"],
                "created_at": row["created_at"], "decided_at": row["decided_at"], "backup": bool(row["backup_path"]),
                "add": ch.get("add", []), "remove": ch.get("remove", []), "update": ch.get("update", []), "link": ch.get("link", []), "diff": diff,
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
            self.db.insert("roster", id=a["id"], name=a["name"], template=a["template"], idea=a["idea"], source=a["source"], category=a["category"], race=a["race"],
                           **({"character_id": a["character_id"]} if a.get("character_id") else {}))
        for lk in ch.get("link", []):
            self.db.update("roster", lk["id"], character_id=lk["id"])
        with self.db.conn() as c:
            for r in ch["remove"]:
                c.execute("DELETE FROM roster WHERE id = ?", (r["id"],))
        for u in ch["update"]:
            self.db.update("roster", u["id"], category=u["category"], race=u["race"])
            self._sync_category(u["id"], u["category"])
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
            self._sync_category(u["id"], u["category"])
        for lk in ch.get("link", []):
            self.db.update("roster", lk["id"], character_id=None)
        self.p.world_path.write_text(ch["world_before"], encoding="utf-8")
        self.db.update("roster_proposals", pid, status="rolled_back", decided_at=now())
        return self.roster_proposal(pid)

