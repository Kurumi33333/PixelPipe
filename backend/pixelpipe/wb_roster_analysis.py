"""Read-only world analysis and handling of analysis candidates."""
from __future__ import annotations

from . import rosterplan, worlddocs
from .wb_roster import CATEGORIES


class RosterAnalysisMixin:
    @staticmethod
    def _analysis_summary(add: list[dict], update: list[dict]) -> str:
        found = f"识别到 {len(add)} 项候选资产" if add else "没有发现尚未收录的候选资产"
        suggestions = f"另有 {len(update)} 条分类建议" if update else "没有分类建议"
        return f"{found}，{suggestions}。结果仅供查看，未写入资产清单或世界观原文。"

    def roster_plan(self, mode: str, request: str = "", remove_ids: list[str] | None = None, category: str | None = None) -> dict:
        """Analyse assets as read-only candidates, or draft a roster/document change for review."""
        import re

        if mode not in ("analyze", "add", "remove", "adopt"):
            raise ValueError(f"unknown mode {mode!r}")
        if category is not None and (mode != "add" or category not in CATEGORIES):
            raise ValueError(f"unknown asset category {category!r}")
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
                    raise ValueError(f"{r['name']} is already built into a character; use the character page to delete it")
        elif not self._world().strip() and mode == "analyze":
            raise ValueError("the world has no documents yet; upload one first")
        templates = self.p.cfg.get("asset_templates", {})
        if not templates:
            raise ValueError("the project has no asset templates")
        doc_state = self._doc_state()
        legacy = worlddocs.catalog_entries(doc_state)
        legacy_by_name = {r["name"]: r for r in legacy}
        legacy_by_id = {r["id"]: r for r in legacy}
        docs = {n: worlddocs.strip_catalog(s["slim"]) for n, s in doc_state.items()}
        res = rosterplan.plan(self.p, mode, request, roster, templates, list(CATEGORIES), world=self._world(), docs=docs, remove_ids=remove_ids)
        taken = {r["id"] for r in roster} | {r["id"] for r in self.db.all("SELECT id FROM characters")}
        names = {r["name"] for r in roster}
        add = []
        for c in res.get("add", []):
            if not c.get("name") or c["name"] in names:
                continue
            legacy_match = legacy_by_name.get(c["name"])
            base = legacy_match["id"] if legacy_match else re.sub(r"[^a-z0-9_]+", "_", (c.get("id") or "").lower()).strip("_") or f"asset_{len(add) + 1}"
            rid, n = base, 2
            while rid in taken or (rid in legacy_by_id and legacy_by_id[rid]["name"] != c["name"]):
                rid, n = f"{base}_{n}", n + 1
            taken.add(rid)
            names.add(c["name"])
            add.append({"id": rid, "name": c["name"], "template": c["template"] if c.get("template") in templates else next(iter(templates)),
                        "category": category or (c.get("category") if c.get("category") in CATEGORIES else "character"), "race": c.get("race") or "",
                        "idea": c.get("idea", ""), "source": c.get("source", "")})
        have = {r["id"]: r for r in roster}
        remove = [{"id": r["id"], "name": have[r["id"]]["name"], "reason": r.get("reason", "")} for r in res.get("remove", [])
                  if r.get("id") in (remove_ids or []) and r["id"] in have and not have[r["id"]]["character_id"]] if mode == "remove" else []
        update = [{"id": u["id"], "category": u["category"], "race": u.get("race") or "", "name": have[u["id"]]["name"],
                   "was": {"category": have[u["id"]].get("category"), "race": have[u["id"]].get("race")}}
                  for u in res.get("update", []) if u.get("id") in have and u.get("category") in CATEGORIES
                  and (have[u["id"]].get("category"), have[u["id"]].get("race") or "") != (u["category"], u.get("race") or "")]
        if not (add or remove or update) and mode != "analyze":
            raise ValueError("the Agent found nothing to change" + (f": {res.get('summary')}" if res.get("summary") else ""))
        changes = {"add": add, "remove": remove, "update": update, "edits": res.get("edits") or [],
                   "prose": {"expect": [a["name"] for a in add] if mode == "add" else [], "gone": [r["name"] for r in remove]},
                   "base": self._roster_state()}
        if mode == "analyze":
            summary = self._analysis_summary(add, update)
        else:
            summary = res.get("summary", "")
        pid = self.db.insert("roster_proposals", kind=mode, request=request, status="pending", summary=summary, changes=changes)
        return self.roster_proposal(pid)

    def roster_select_candidates(self, pid: int, ids: list[str]) -> dict:
        """Make checked analysis candidates into a normal proposal; nothing is stored until that proposal is approved."""
        source = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not source or source["kind"] != "analyze":
            raise ValueError("only a world analysis can be used to select candidate assets")
        selected_ids = list(dict.fromkeys(ids or []))
        if not selected_ids:
            raise ValueError("先勾选要加入的候选资产")
        candidates = {a["id"]: a for a in (source["changes"] or {}).get("add", [])}
        missing = [rid for rid in selected_ids if rid not in candidates]
        if missing:
            raise ValueError("分析结果已变化，请重新分析后再选择")

        roster = self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")
        by_id = {r["id"]: r for r in roster}
        by_name = {r["name"]: r for r in roster}
        chars = {r["id"] for r in self.db.all("SELECT id FROM characters")}
        legacy = worlddocs.catalog_entries(self._doc_state())
        legacy_by_name = {r["name"]: r for r in legacy}
        add = []
        source_candidates = {}
        for candidate_id in selected_ids:
            candidate = candidates[candidate_id]
            if not self._candidate_is_current(candidate):
                raise ValueError(f"「{candidate['name']}」已不在当前世界观中，请重新分析后再选择")
            old = by_name.get(candidate["name"])
            if old:
                raise ValueError(f"「{candidate['name']}」已经在资产清单中")
            old_catalog = legacy_by_name.get(candidate["name"])
            rid = old_catalog["id"] if old_catalog else candidate["id"]
            if rid in by_id or rid in chars:
                raise ValueError(f"资产 ID「{rid}」已被使用，请重新分析后再选择")
            add.append({**candidate, "id": rid})
            source_candidates[rid] = candidate_id

        summary = f"准备加入 {len(add)} 项候选资产。已登记到资产清单并更新世界观 HTML 后才算完成。"
        if any(a["id"] in {r["id"] for r in legacy} for a in add):
            summary += "其中有资产已在旧 HTML 档案中，采用时会补回清单并更新对应条目。"
        changes = {"add": add, "remove": [], "update": [], "edits": [], "source_analysis_id": pid,
                   "source_analysis_candidates": source_candidates,
                   "prose": {"expect": [], "gone": []}, "base": self._roster_state()}
        proposal_id = self.db.insert("roster_proposals", kind="add", request=f"从世界观分析 #{pid} 选择候选资产",
                                     status="pending", summary=summary, changes=changes)
        return self.roster_proposal(proposal_id)

    def _analysis_candidate(self, pid: int, rid: str) -> dict:
        source = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not source or source["kind"] != "analyze":
            raise ValueError("only a world analysis has editable candidate assets")
        candidate = next((a for a in (source["changes"] or {}).get("add", []) if a["id"] == rid), None)
        if not candidate:
            raise ValueError("分析候选已变化，请重新分析后再操作")
        if self.db.one("SELECT id FROM roster WHERE id = ?", rid) or self.db.one("SELECT id FROM characters WHERE id = ?", rid):
            raise ValueError("这个候选已经加入资产清单或建成角色，请到对应资产页修改")
        if not self._candidate_is_current(candidate):
            raise ValueError("这个候选已不在当前世界观中，请重新分析后再操作")
        return candidate

    def _resolve_analysis_candidates(self, changes: dict, asset_ids: list[str], asset_names: set[str] | None = None) -> dict:
        """Remove successfully applied candidates from every analysis in the same DB transaction."""
        mapping = changes.get("source_analysis_candidates") or {}
        if not asset_ids and not asset_names:
            return changes
        candidate_ids = {mapping[asset_id] for asset_id in asset_ids if mapping.get(asset_id)}
        names = set(asset_names or ())
        removed = list(changes.get("source_resolved_candidates") or [])
        newly_removed = []
        for source in self.db.all("SELECT * FROM roster_proposals WHERE kind = 'analyze' ORDER BY id"):
            source_changes = source["changes"] or {}
            candidates = list(source_changes.get("add", []))
            original_indexes = {candidate["id"]: index for index, candidate in enumerate(candidates)}
            matched = [(index, candidate) for index, candidate in enumerate(candidates)
                       if candidate["id"] in candidate_ids or candidate["id"] in asset_ids or candidate["name"] in names]
            if not matched:
                continue
            source_changes["add"] = [candidate for candidate in candidates if candidate["id"] not in {c["id"] for _, c in matched}]
            self.db.update("roster_proposals", source["id"], changes=source_changes,
                           summary=self._analysis_summary(source_changes["add"], source_changes.get("update", [])))
            newly_removed.extend({"analysis_id": source["id"], "index": original_indexes[candidate["id"]], "candidate": candidate}
                                 for _, candidate in matched)
        if not newly_removed:
            return changes
        return {**changes, "source_resolved_candidates": removed + newly_removed}

    def _restore_analysis_candidates(self, changes: dict) -> None:
        """Restore candidates hidden by a rolled-back add/edit/remove proposal."""
        resolved = changes.get("source_resolved_candidates") or []
        if not resolved:
            return
        fallback_source_id = changes.get("source_analysis_id")
        grouped: dict[int, list[dict]] = {}
        for item in resolved:
            source_id = item.get("analysis_id") or fallback_source_id
            if source_id:
                grouped.setdefault(source_id, []).append(item)
        for source_id, items in grouped.items():
            source = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", source_id)
            if not source or source["kind"] != "analyze":
                continue
            source_changes = source["changes"] or {}
            candidates = list(source_changes.get("add", []))
            existing_ids = {candidate["id"] for candidate in candidates}
            for item in sorted(items, key=lambda row: row["index"]):
                candidate = item["candidate"]
                if candidate["id"] not in existing_ids:
                    candidates.insert(min(item["index"], len(candidates)), candidate)
                    existing_ids.add(candidate["id"])
            source_changes["add"] = candidates
            self.db.update("roster_proposals", source_id, changes=source_changes,
                           summary=self._analysis_summary(candidates, source_changes.get("update", [])))

    def _candidate_is_current(self, candidate: dict) -> bool:
        state = self._doc_state()
        if any(entry["id"] == candidate["id"] or entry["name"] == candidate["name"]
               for entry in worlddocs.catalog_entries(state)):
            return True
        prose = "\n".join(worlddocs.strip_catalog(doc["slim"]) for doc in state.values())
        return candidate["name"] in prose or candidate["id"] in prose

    def roster_candidate_edit_plan(self, pid: int, rid: str, fields: dict) -> dict:
        """Edit an analysis candidate in place as a reviewed proposal; its ID stays stable."""
        candidate = self._analysis_candidate(pid, rid)
        allowed = ("name", "template", "idea", "category", "race")
        clean = {key: fields[key] for key in allowed if key in (fields or {})}
        if "name" in clean:
            clean["name"] = str(clean["name"]).strip()
            if not clean["name"]:
                raise ValueError("资产名称不能为空")
            conflict = self.db.one("SELECT id FROM roster WHERE name = ?", clean["name"])
            source = self.db.one("SELECT changes FROM roster_proposals WHERE id = ?", pid)
            other_candidate = next((a for a in (source["changes"] or {}).get("add", [])
                                    if a["id"] != rid and a["name"] == clean["name"]), None) if source else None
            legacy_name = next((entry for entry in worlddocs.catalog_entries(self._doc_state())
                                if entry["id"] != rid and entry["name"] == clean["name"]), None)
            if conflict or other_candidate or legacy_name or self.db.one("SELECT id FROM characters WHERE name = ?", clean["name"]):
                raise ValueError(f"资产名称「{clean['name']}」已被使用")
        if "template" in clean and clean["template"] not in self.p.cfg.get("asset_templates", {}):
            raise ValueError(f"unknown asset template {clean['template']!r}")
        if "category" in clean and clean["category"] not in CATEGORIES:
            raise ValueError(f"unknown asset category {clean['category']!r}")
        for key in ("idea", "race"):
            if key in clean:
                clean[key] = str(clean[key]).strip()
        clean = {key: value for key, value in clean.items() if value != candidate.get(key)}
        if not clean:
            raise ValueError("没有需要保存的设定变化")

        res = rosterplan.plan_entry_edit(self.p, candidate["name"], clean,
                                         docs=self._agent_docs(), world=self._world())
        asset = {**candidate, **clean}
        changes = {"add": [asset], "remove": [], "update": [], "edits": res.get("edits") or [],
                   "source_analysis_id": pid, "source_analysis_candidates": {rid: rid},
                   "prose": {"expect": [asset["name"]], "gone": [candidate["name"]] if asset["name"] != candidate["name"] else []},
                   "base": self._roster_state()}
        summary = res.get("summary") or f"更新候选资产「{candidate['name']}」的设定，并同步资产档案"
        proposal_id = self.db.insert("roster_proposals", kind="edit", request=f"编辑分析候选「{candidate['name']}」",
                                     status="pending", summary=summary, changes=changes)
        return self.roster_proposal(proposal_id)

    def roster_candidate_remove_plan(self, pid: int, rid: str) -> dict:
        """Draft removal of an unregistered analysis candidate from the world and generated HTML catalogue."""
        candidate = self._analysis_candidate(pid, rid)
        res = rosterplan.plan_remove_asset(self.p, candidate["name"], docs=self._agent_docs(), world=self._world(), keys=[rid])
        remove = {"id": rid, "name": candidate["name"], "reason": "从世界观和资产档案中移除"}
        changes = {"add": [], "remove": [remove], "update": [], "edits": res.get("edits") or [],
                   "candidate_remove_ids": [rid], "source_analysis_id": pid, "source_analysis_candidates": {rid: rid},
                   "prose": {"expect": [], "gone": [candidate["name"]]},
                   "base": self._roster_state()}
        summary = res.get("summary") or f"从世界观和资产档案中移除「{candidate['name']}」"
        proposal_id = self.db.insert("roster_proposals", kind="remove", request=f"删除分析候选「{candidate['name']}」",
                                     status="pending", summary=summary, changes=changes)
        return self.roster_proposal(proposal_id)

    def roster_candidate_quick(self, pid: int, ids: list[str], fields: dict) -> dict:
        """Change fields of analysis candidates in place (no Codex, no proposal); they stay candidates."""
        clean = self._quick_clean(fields)
        source = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not source or source["kind"] != "analyze":
            raise ValueError("only a world analysis has editable candidate assets")
        ch = source["changes"] or {}
        want = set(ids)
        add = list(ch.get("add", []))
        if want - {a["id"] for a in add}:
            raise ValueError("分析候选已变化，请重新分析后再操作")
        ch["add"] = [{**a, **clean} if a["id"] in want else a for a in add]
        self.db.update("roster_proposals", pid, changes=ch)
        return self.roster_proposal(pid)

    def roster_candidate_dismiss(self, pid: int, ids: list[str], dismissed: bool) -> dict:
        """Set candidates aside (or bring them back). Nothing in the world documents or the roster changes."""
        source = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not source or source["kind"] != "analyze":
            raise ValueError("only a world analysis has candidate assets")
        ch = source["changes"] or {}
        known = {a["id"] for a in ch.get("add", [])}
        cur = [i for i in (ch.get("dismissed") or []) if i in known]
        picked = [i for i in dict.fromkeys(ids) if i in known]
        ch["dismissed"] = [i for i in cur if i not in picked] + (picked if dismissed else [])
        self.db.update("roster_proposals", pid, changes=ch)
        return self.roster_proposal(pid)
