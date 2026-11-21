"""Proposal items, conflict checks, diff preview and rejection."""
from __future__ import annotations

import json
from pathlib import Path

from . import worlddocs
from .store import now


class RosterReviewMixin:
    def _roster_state(self) -> str:
        """What a proposal was planned against: the roster and the exact bytes of every editable world document."""
        docs = {f.name: worlddocs.sha(f.read_bytes()) for f in self._doc_files()}
        return worlddocs.sha(json.dumps([self._roster_rows(), docs], ensure_ascii=False))

    def _legacy_state(self) -> str:
        """The state proposals were planned against before §43 (roster + WORLD.md)."""
        world = self.p.world_path.read_text(encoding="utf-8") if self.p.world_path.exists() else ""
        return worlddocs.sha(json.dumps([self._roster_rows(), world], ensure_ascii=False))

    def _rows_after(self, add: list[dict], remove: list[dict], update: list[dict]) -> list[dict]:
        gone, upd = {r["id"] for r in remove}, {u["id"]: u for u in update}
        rows = []
        for row in self.db.all("SELECT * FROM roster ORDER BY created_at, rowid"):
            if row["id"] in gone:
                continue
            item = upd.get(row["id"])
            fields = (item.get("fields") or {"category": item["category"], "race": item.get("race") or ""}) if item else {}
            rows.append({**row, **fields})
        return rows + list(add)

    def _catalog_conflicts(self, state: dict[str, dict], rows: list[dict]) -> list[dict]:
        """Block malformed catalogues, while preserving older lines that are absent from the database."""
        out = []
        for name, doc in state.items():
            text = doc["slim"]
            starts, ends = text.count(worlddocs.CATALOG_START), text.count(worlddocs.CATALOG_END)
            if not starts and not ends:
                continue  # first catalogue insertion has nothing existing to overwrite
            try:
                worlddocs.parse_catalog(name, text)
            except ValueError as e:
                out.append({"key": "catalog", "doc": name, "reason": str(e)})
        return out

    # --- proposal items: what the user can apply or reject one by one ---------------------------------
    def _items(self, ch: dict) -> list[dict]:
        """The proposal split into items, each with a stable key: a roster entry, a document edit, the bible fields, the height,
        the character deletion. `POST .../apply` and `.../reject` take these keys in `only` (§280 D)."""
        items = []
        for a in ch.get("add", []):
            items.append({"key": f"add:{a['id']}", "kind": "add", "id": a["id"], "label": f"新增条目「{a['name']}」"})
        for lk in ch.get("link", []):
            items.append({"key": f"link:{lk['id']}", "kind": "link", "id": lk["id"], "label": f"关联已有资产「{lk['name']}」"})
        for u in ch.get("update", []):
            label = f"编辑资产「{u['name']}」" if u.get("fields") else f"改分类「{u['name']}」"
            items.append({"key": f"update:{u['id']}", "kind": "update", "id": u["id"], "label": label})
        for r in ch.get("remove", []):
            items.append({"key": f"remove:{r['id']}", "kind": "remove", "id": r["id"], "label": f"从设定集删除「{r['name']}」"})
        for i, e in enumerate(ch.get("edits", [])):
            items.append({"key": f"edit:{i}", "kind": "edit", "doc": e.get("doc", ""),
                          "label": f"改 {e.get('doc', '')}" + (f"：{e['reason']}" if e.get("reason") else "")})
        if ch.get("fields"):
            items.append({"key": "bible", "kind": "bible", "label": "写回设定字段：" + "、".join(ch["fields"])})
        if ch.get("height_m") is not None:
            items.append({"key": "height", "kind": "height", "label": f"写回身高 {ch['height_m']} 米"})
        if ch.get("character_id") and ch.get("irreversible_character"):
            items.append({"key": "delete", "kind": "delete", "id": ch["character_id"],
                          "label": f"彻底删除角色「{ch.get('name') or ch['character_id']}」"})
        return items

    def _items_view(self, ch: dict, status: str = "pending") -> list[dict]:
        """The items with their own state. A proposal from before items existed counts as all applied / rejected once decided."""
        st = ch.get("items_status") or {}
        out = []
        for it in self._items(ch):
            rec = st.get(it["key"]) or ({} if status == "pending" else {"status": status})
            out.append({**it, "status": rec.get("status"), "note": rec.get("note") or ""})
        return out

    def _pending_keys(self, ch: dict) -> list[str]:
        st = ch.get("items_status") or {}
        return [it["key"] for it in self._items(ch) if st.get(it["key"], {}).get("status") not in ("applied", "rejected")]

    def _prose_warnings(self, ch: dict, texts: dict[str, str]) -> list[str]:
        """The reviewer's nudge: an entry the prose never mentions (only the catalogue names it), or a removed one it still does."""
        prose = "\n".join(texts.values())
        expect, gone = (ch.get("prose") or {}).get("expect") or [], (ch.get("prose") or {}).get("gone") or []
        return ([f"「{n}」没有写进世界观正文，只在资产档案里" for n in expect if n not in prose]
                + [f"世界观正文里还提到「{n}」" for n in gone if n in prose])

    def _roster_conflicts(self, ch: dict, keys: set[str]) -> list[dict]:
        """Items that can no longer be applied: the entry went another way, or the character is gone. Checked against the store
        as it is now, so the review dialog shows them before the user clicks (§280 D)."""
        old = {r["id"]: r for r in self.db.all("SELECT * FROM roster")}
        character_rows = self.db.all("SELECT id, name FROM characters")
        chars = {c["id"] for c in character_rows}
        character_names = {c["name"] for c in character_rows}
        candidate_remove_ids = set(ch.get("candidate_remove_ids") or [])
        cid = ch.get("character_id") or ""
        out = []
        for it in self._items(ch):
            if it["key"] not in keys:
                continue
            kind = it["kind"]
            if kind == "add":
                asset = next((a for a in ch.get("add", []) if a["id"] == it["id"]), {})
                duplicate = next((r for r in old.values() if r["name"] == asset.get("name") and r["id"] != it["id"]), None)
                why = (f"{it['id']} 已经在设定集里了" if it["id"] in old
                       else f"{it['id']} 已经用于已建成资产" if it["id"] in chars and asset.get("character_id") != it["id"]
                       else f"「{asset.get('name')}」已经建成" if asset.get("name") in character_names and asset.get("character_id") != it["id"]
                       else f"「{asset.get('name')}」已经在设定集里了" if duplicate else None)
            elif kind in ("link", "update"):
                why = None if it["id"] in old else "这个条目已经不在了"
                if why is None and kind == "update":
                    update = next((u for u in ch.get("update", []) if u["id"] == it["id"]), {})
                    if update.get("fields") and old[it["id"]].get("character_id"):
                        why = "这个资产已经建成角色，请到角色卡修改"
                    if why is None:
                        expected = update.get("was") or {}
                        fields = update.get("fields") or {"category": update.get("was", {}).get("category"), "race": update.get("was", {}).get("race")}
                        changed = any((old[it["id"]].get(key) or "") != (expected.get(key) or "") if key == "race"
                                      else old[it["id"]].get(key) != expected.get(key) for key in fields)
                        if changed:
                            why = "资产设定在提案后已变化，请重新起草"
            elif kind == "remove":
                if it["id"] in candidate_remove_ids:
                    remove_name = next((r["name"] for r in ch.get("remove", []) if r["id"] == it["id"]), it["id"])
                    why = (f"「{remove_name}」已经加入资产清单，请从清单里删除" if it["id"] in old
                           else f"「{remove_name}」已经建成角色，请从角色页处理" if it["id"] in chars else None)
                else:
                    why = ("这个条目已经不在了" if it["id"] not in old
                           else f"{it['label']}：已经建成角色，不能只从设定集删除" if old[it["id"]]["character_id"] else None)
            elif kind in ("bible", "height", "delete"):
                why = None if cid in chars else f"角色 {cid} 已经不在了"
            else:
                why = None
            if why:
                out.append({"key": it["key"], "doc": it.get("doc") or "", "reason": why})
        return out

    def _replay(self, ch: dict, keys: set[str] | None = None) -> dict:
        """The proposal replayed on the documents as they are now: their texts, the diff and what cannot be placed. Anchors are
        looked up again per edit, so a document that moved on costs its own edit only."""
        state = self._doc_state()
        work = {n: worlddocs.strip_catalog(s["slim"]) for n, s in state.items()}
        keys = set(keys) if keys is not None else set(self._pending_keys(ch))
        conflicts = self._roster_conflicts(ch, keys)
        current_rows = self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")
        conflicts.extend(self._catalog_conflicts(state, current_rows))
        for i, e in enumerate(ch.get("edits", [])):
            k = f"edit:{i}"
            if k not in keys:
                continue
            work, why = worlddocs.apply_one(work, e)
            if why:
                conflicts.append({"key": k, "doc": e.get("doc", ""), "reason": why})
        blocked = {c["key"] for c in conflicts}
        rows = self._rows_after([a for a in ch.get("add", []) if f"add:{a['id']}" in keys and f"add:{a['id']}" not in blocked],
                                [r for r in ch.get("remove", []) if f"remove:{r['id']}" in keys and f"remove:{r['id']}" not in blocked],
                                [u for u in ch.get("update", []) if f"update:{u['id']}" in keys and f"update:{u['id']}" not in blocked])
        remove_ids = {r["id"] for r in ch.get("remove", []) if f"remove:{r['id']}" in keys and f"remove:{r['id']}" not in blocked}
        if ch.get("irreversible_character") and "delete" in keys and "delete" not in blocked:
            gone = ch.get("character_id")
            rows = [r for r in rows if r["id"] != gone and r.get("character_id") != gone]   # the catalogue shows it leaving
            remove_ids.add(gone)
        main = worlddocs.primary(list(state), {n: s["text"] for n, s in state.items()}) if state else None
        before = {n: s["slim"] for n, s in state.items()}
        after = {n: (worlddocs.splice_catalog(n, work[n], rows, preserve_catalog=state[n]["slim"], remove_ids=remove_ids)
                     if n == main or worlddocs.CATALOG_START in before[n] else work[n])
                 for n in state}
        docs = [n for n in state if after[n] != before[n]]
        if not state:
            warnings = ["世界观里没有可编辑的文档（md / txt / html），这次只改资产设定集"]
        else:
            warnings = self._prose_warnings(ch, work)
        return {"state": state, "before": before, "after": after, "docs": docs,
                "diff": [ln for n in docs for ln in worlddocs.diff(n, before[n], after[n])], "conflicts": conflicts, "warnings": warnings}

    def _upgrade(self, row: dict) -> dict:
        """A pending proposal from before §280 stored whole documents; its diff becomes one edit per document, so an unchanged
        document still applies and a changed one is a conflict for itself only."""
        ch = row["changes"] or {}
        if row["status"] != "pending" or "edits" in ch or "docs" not in ch:
            return ch
        out = {k: v for k, v in ch.items() if k != "docs"}
        out["edits"] = [{"doc": d["name"], "find": worlddocs.strip_catalog(d["before"]), "replace": worlddocs.strip_catalog(d["after"]),
                         "reason": "整篇改写（旧提案）"} for d in ch["docs"]]
        return out

    def roster_proposal(self, pid: int) -> dict:
        import difflib

        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not row:
            raise ValueError(f"unknown proposal {pid!r}")
        ch = self._upgrade(row)
        items = self._items_view(ch, row["status"])
        analysis_only = row["kind"] == "analyze"
        summary = self._analysis_summary(ch.get("add") or [], ch.get("update") or []) if analysis_only else row["summary"]
        if analysis_only:
            docs, diff, conflicts, warnings = [], [], [], list(ch.get("warnings") or [])
        elif row["status"] == "pending":
            rep = self._replay(ch, set(self._pending_keys(ch)))
            docs, diff = rep["docs"], rep["diff"]
            conflicts, warnings = rep["conflicts"], [*(ch.get("warnings") or []), *rep["warnings"]]
        else:
            saved = ch.get("applied_docs") or ch.get("docs") or []
            conflicts, warnings = [], list(ch.get("warnings") or [])
            if saved:
                docs = [d["name"] for d in saved]
                diff = [ln for d in saved for ln in worlddocs.diff(d["name"], d["before"], d["after"])]
            else:  # history from before §43 changed WORLD.md whole
                diff = list(difflib.unified_diff((ch.get("world_before") or "").splitlines(), (ch.get("world_after") or "").splitlines(),
                                                 "WORLD.md（现在）", "WORLD.md（采用后）", n=2, lineterm=""))
                docs = ["WORLD.md"] if diff else []
        applied = self.db.all("SELECT id FROM roster_proposals WHERE status = 'applied' ORDER BY id DESC LIMIT 1")
        # entries built after the proposal pin it (adopted ones arrived built): rolling back would orphan that work
        built = any((self.db.one("SELECT character_id FROM roster WHERE id = ?", a["id"]) or {}).get("character_id")
                    for a in ch.get("add", []) if not a.get("character_id"))
        return {"id": row["id"], "kind": row["kind"], "request": row["request"], "status": row["status"], "summary": summary,
                "created_at": row["created_at"], "decided_at": row["decided_at"], "backup": bool(row["backup_path"]),
                "character_id": ch.get("character_id") or None, "name": ch.get("name") or "", "error": ch.get("error") or None,
                "add": ch.get("add", []), "remove": ch.get("remove", []), "update": ch.get("update", []), "link": ch.get("link", []),
                "diff": diff, "docs": docs, "warnings": warnings, "items": items,
                "applied": [it["key"] for it in items if it["status"] == "applied"], "conflicts": conflicts,
                "dismissed": [i for i in (ch.get("dismissed") or []) if any(x["id"] == i for x in ch.get("add", []))] if analysis_only else [],
                "irreversible": bool(ch.get("irreversible_character")), "backup_zip": ch.get("backup_zip"),
                "stale": not analysis_only and row["status"] == "pending" and ch.get("base") != self._roster_state(),
                "can_rollback": (not analysis_only and row["status"] == "applied" and bool(applied) and applied[0]["id"] == row["id"] and not built
                                 and not ch.get("irreversible_character") and self._docs_untouched(ch))}

    def roster_proposal_doc(self, pid: int, name: str, side: str) -> str:
        """A document the proposal rewrites, whole, as it is before or after the change, for the review preview. The stored texts
        are slim; the embedded images and styles come from the backup (written from the file before the change) or the file itself."""
        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not row or side not in ("before", "after"):
            raise ValueError("no such proposal document")
        if row["kind"] == "analyze":
            raise ValueError("世界观分析是只读结果，没有可写回的文档差异")
        ch = self._upgrade(row)
        if row["status"] == "pending":
            rep = self._replay(ch, set(self._pending_keys(ch)))
            texts = {n: {"before": rep["before"][n], "after": rep["after"][n]} for n in rep["docs"]}
        else:
            texts = {d["name"]: {"before": d["before"], "after": d["after"]} for d in ch.get("applied_docs") or ch.get("docs") or []}
        doc = texts.get(name)
        if not doc:
            raise ValueError(f"the proposal does not change {name!r}")
        keep: list[str] = []
        for f in ([Path(row["backup_path"]) / "docs" / name] if row["backup_path"] else []) + [self.p.world_dir / name]:
            if f.is_file():
                s, k = worlddocs.slim(worlddocs.decode(f.read_bytes())[0])
                if s in (doc["before"], doc["after"]):
                    keep = k
                    break
        return worlddocs.fill(doc[side], keep)

    def roster_proposals(self) -> list[dict]:
        return [self.roster_proposal(r["id"]) for r in self.db.all("SELECT id FROM roster_proposals ORDER BY id DESC LIMIT 30")]

    def roster_reject(self, pid: int, only: list[str] | None = None) -> dict:
        """Turn the proposal (or only the items named in `only`) down; nothing is written."""
        row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
        if not row or row["status"] != "pending":
            raise ValueError("no such pending proposal")
        ch = self._upgrade(row)
        items = self._items(ch)
        status = dict(ch.get("items_status") or {})
        keys = set(self._pending_keys(ch))
        if only is not None:
            bad = [k for k in only if k not in {it["key"] for it in items}]
            if bad:
                raise ValueError(f"the proposal has no item {', '.join(bad)}")
            keys &= set(only)
        if not keys:
            raise ValueError("nothing left to reject in this proposal")
        for k in keys:
            status[k] = {"status": "rejected"}
        updated = {**ch, "items_status": status}
        left = self._pending_keys(updated)
        final = "pending" if left else ("applied" if any(v.get("status") == "applied" for v in status.values()) else "rejected")
        self.db.update("roster_proposals", pid, status=final, changes=updated, decided_at=now() if final != "pending" else None)
        return self.roster_proposal(pid)
