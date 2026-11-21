"""Roster entries, direct edits and linking entries to assets."""
from __future__ import annotations

from . import rosterplan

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


BIBLE_FIELDS = ("name", "description", "key_features", "forbidden", "idea", "proportions", "outfit", "accessories", "palette", "category", "sheet_prompt", "sheet_negative", "look", "grips", "chroma_key", "height_px")


class RosterMixin:
    # --- asset roster (§25 ③) --------------------------------------------------------------------
    def _roster_view(self, r: dict) -> dict:
        ch = self.db.one("SELECT bible_status, sheet_id, asset_class, bible FROM characters WHERE id = ?", r["character_id"]) if r["character_id"] else None
        stage = "new" if not ch else "designed" if ch["sheet_id"] else "confirmed"
        # a built entry sits on the same shelf as its asset in the sidebar, whatever the roster row says
        category = asset_category(ch["asset_class"], ch["bible"] or {}) if ch else r.get("category")
        sheets = [{"id": s["id"], "status": s["status"], "pick": s["pick"], "check": ((s["meta"] or {}).get("check") or {}).get("verdict"),
                   "check_note": ((s["meta"] or {}).get("check") or {}).get("note")}
                  for s in self.db.all("SELECT id, status, pick, meta FROM sheets WHERE character_id = ? AND pick != 'rejected' ORDER BY id", r["character_id"])] if ch else []
        return {**r, "category": category, "spec": r["spec"] or {}, "stage": stage, "sheet_id": ch["sheet_id"] if ch else None, "sheets": sheets}

    def roster(self) -> list[dict]:
        return [self._roster_view(r) for r in self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")]

    def _roster_entry(self, rid: str) -> dict:
        r = self.db.one("SELECT * FROM roster WHERE id = ?", rid)
        if not r:
            raise ValueError(f"unknown roster entry {rid!r}")
        return r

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
        """Turn roster entries into characters and link them. The design sheet is drawn from the world text; no detailed spec is needed."""
        items = []
        for rid in ids:
            r = self._roster_entry(rid)
            if not r["character_id"]:
                items.append({**(r["spec"] or {}), "id": r["id"], "name": r["name"], "template": r["template"], "idea": r["idea"],
                              **({"category": r["category"]} if r.get("category") in CATEGORIES else {})})
        res = self.create_characters(items, confirm=False)
        for cid in res["created"]:
            self.db.update("roster", cid, character_id=cid)
        return res

    def _roster_rows(self) -> list[tuple]:
        return [(r["id"], r["name"], r["template"], r.get("category"), r.get("race"), r["idea"], r["character_id"])
                for r in self.db.all("SELECT * FROM roster ORDER BY id")]

    # ---- direct writes (handbook section 351): fields that never touch the world prose need no Codex pass and no review

    QUICK_FIELDS = ("template", "category", "race", "idea")

    def _quick_clean(self, fields: dict) -> dict:
        clean = {k: fields[k] for k in self.QUICK_FIELDS if k in (fields or {})}
        if "template" in clean and clean["template"] not in self.p.cfg.get("asset_templates", {}):
            raise ValueError(f"unknown asset template {clean['template']!r}")
        if "category" in clean and clean["category"] not in CATEGORIES:
            raise ValueError(f"unknown asset category {clean['category']!r}")
        for key in ("idea", "race"):
            if key in clean:
                clean[key] = str(clean[key]).strip()
        if not clean:
            raise ValueError("没有可直接保存的字段（名称要经 Codex 同步原文，请用编辑）")
        return clean

    def roster_entry_quick(self, ids: list[str], fields: dict) -> list[dict]:
        """Change template / category / race / idea of unbuilt roster entries right away: an ordinary one-item proposal with no
        prose edits, applied at once (so the catalogue is re-spliced, a backup is kept and the result can be rolled back)."""
        clean = self._quick_clean(fields)
        out = []
        for rid in dict.fromkeys(ids):
            entry = self._roster_entry(rid)
            if entry["character_id"]:
                raise ValueError(f"「{entry['name']}」已经建成角色，请到角色卡修改")
            diff = {k: v for k, v in clean.items()
                    if ((str(v or "").strip() != str(entry.get(k) or "").strip()) if k in ("idea", "race") else v != entry.get(k))}
            if not diff:
                continue
            was = {k: entry.get(k) for k in diff}
            was["category"], was["race"] = entry.get("category"), entry.get("race") or ""
            update = {"id": rid, "name": entry["name"], "category": diff.get("category") or entry.get("category") or "prop",
                      "race": diff.get("race", entry.get("race") or ""), "was": was, "fields": diff}
            changes = {"add": [], "remove": [], "update": [update], "edits": [],
                       "prose": {"expect": [], "gone": []}, "base": self._roster_state()}
            prid = self.db.insert("roster_proposals", kind="edit", request=f"直接改「{entry['name']}」",
                                  status="pending", summary=f"直接更新资产「{entry['name']}」的{'、'.join(diff)}", changes=changes)
            out.append(self.roster_apply(prid))
        return out

    def roster_entry_edit_plan(self, rid: str, fields: dict) -> dict:
        """Ask Codex to polish an unbuilt asset edit and propose its catalogue and prose changes together."""
        entry = self._roster_entry(rid)
        if entry["character_id"]:
            raise ValueError("这个资产已经建成角色，请到角色卡修改")
        allowed = ("name", "template", "idea", "category", "race")
        clean = {key: fields[key] for key in allowed if key in (fields or {})}
        if "name" in clean:
            clean["name"] = str(clean["name"]).strip()
            if not clean["name"]:
                raise ValueError("资产名称不能为空")
            conflict = self.db.one("SELECT id FROM roster WHERE name = ? AND id != ?", clean["name"], rid)
            if conflict:
                raise ValueError(f"资产名称「{clean['name']}」已被使用")
        if "template" in clean and clean["template"] not in self.p.cfg.get("asset_templates", {}):
            raise ValueError(f"unknown asset template {clean['template']!r}")
        if "category" in clean and clean["category"] is not None and clean["category"] not in CATEGORIES:
            raise ValueError(f"unknown asset category {clean['category']!r}")
        for key in ("idea", "race"):
            if key in clean:
                clean[key] = str(clean[key]).strip()
        clean = {key: value for key, value in clean.items()
                 if ((str(value or "").strip() != str(entry.get(key) or "").strip()) if key in ("idea", "race") else value != entry.get(key))}
        if not clean:
            raise ValueError("没有需要保存的设定变化")

        res = rosterplan.plan_entry_edit(self.p, entry["name"], clean, docs=self._agent_docs(), world=self._world())
        was = {key: entry.get(key) for key in clean}
        was["category"], was["race"] = entry.get("category"), entry.get("race") or ""
        update = {"id": rid, "name": entry["name"], "category": clean.get("category") or entry.get("category") or "prop",
                  "race": clean.get("race", entry.get("race") or ""), "was": was, "fields": clean}
        changes = {"add": [], "remove": [], "update": [update], "edits": res.get("edits") or [],
                   "prose": {"expect": [clean.get("name", entry["name"])], "gone": [entry["name"]] if "name" in clean else []},
                   "base": self._roster_state()}
        summary = res.get("summary") or f"更新资产「{entry['name']}」的设定，并同步资产档案"
        proposal_id = self.db.insert("roster_proposals", kind="edit", request=f"编辑资产「{entry['name']}」",
                                     status="pending", summary=summary, changes=changes)
        return self.roster_proposal(proposal_id)

    def roster_orphans(self) -> list[dict]:
        """Built assets that have no roster entry (made before the roster existed, or synced from characters/*.json)."""
        linked = {r["character_id"] for r in self.db.all("SELECT character_id FROM roster WHERE character_id IS NOT NULL")}
        return [{**c, "category": asset_category(c["asset_class"], c["bible"] or {})}
                for c in self.db.all("SELECT id, name, template, asset_class, bible FROM characters ORDER BY created_at, id") if c["id"] not in linked]

    def _plan_adopt(self) -> dict:
        """No Agent needed: every orphan asset gets a roster entry (linked to it) and a catalogue line, reviewed like any proposal."""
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
        summary = f"收编 {len(add)} 个已建成、但不在设定集里的资产" + (f"；{len(link)} 个同 ID 的未建条目直接关联到已有资产" if link else "")
        pid = self.db.insert("roster_proposals", kind="adopt", request="", status="pending", summary=summary,
                             changes={"add": add, "link": link, "remove": [], "update": [], "edits": [],
                                      "prose": {"expect": [], "gone": []}, "base": self._roster_state()})
        return self.roster_proposal(pid)

    def _sync_category(self, rid: str, category: str | None) -> None:
        """A built entry's re-classification moves its asset to the same sidebar shelf."""
        r = self.db.one("SELECT character_id FROM roster WHERE id = ?", rid)
        if r and r["character_id"]:
            self.update_bible(r["character_id"], {"category": category})

    def roster_edit_plan(self, cid: str, fields: dict, height_m: float | None = None) -> dict:
        """A proposal for one character card edit (§280 A): the Agent rewrites the paragraphs about this character, and the
        bible fields and the height are written with them when the diff is confirmed."""
        c = self.character(cid)
        fields = {k: v for k, v in (fields or {}).items() if k in BIBLE_FIELDS}
        if not fields and height_m is None:
            raise ValueError("nothing to change: no setting field and no height")
        if height_m is not None and not 0.5 <= float(height_m) <= 3.0:
            raise ValueError("the height must be between 0.5 and 3.0 metres")
        res = rosterplan.plan_edit(self.p, c["name"], fields, float(height_m) if height_m is not None else None,
                                   docs=self._agent_docs(), world=self._world())
        changes = {"character_id": cid, "name": c["name"], "fields": fields,
                   "height_m": float(height_m) if height_m is not None else None, "add": [], "remove": [], "update": [],
                   "edits": res.get("edits") or [], "prose": {"expect": [], "gone": []}, "base": self._roster_state()}
        pid = self.db.insert("roster_proposals", kind="edit", request="", status="pending", summary=res.get("summary", ""), changes=changes)
        return self.roster_proposal(pid)

    def roster_delete_plan(self, cid: str) -> dict:
        """A proposal that deletes a built character for good (§280 B): the passages about it go, and `delete_character` runs on
        confirmation. It keeps a backup of everything it removes, so it cannot be rolled back here."""
        c = self.character(cid)
        refs = self.character_doc_refs(cid)
        keys = [cid] + [r["name"] for r in self.db.all("SELECT name FROM roster WHERE id = ? OR character_id = ?", cid, cid)]
        res = rosterplan.plan_delete(self.p, c["name"], refs=refs, docs=self._agent_docs(), world=self._world(), keys=keys)
        summary = f"彻底删除角色「{c['name']}」：{len(refs)} 处文档段落，素材先打包到 backups/characters/ 再删（不能回滚）"
        if res.get("summary"):
            summary += f"；{res['summary']}"
        changes = {"character_id": cid, "name": c["name"], "irreversible_character": True, "add": [], "remove": [], "update": [],
                   "edits": res.get("edits") or [], "prose": {"expect": [], "gone": [c["name"]]}, "base": self._roster_state()}
        pid = self.db.insert("roster_proposals", kind="delete", request="", status="pending", summary=summary, changes=changes)
        return self.roster_proposal(pid)
