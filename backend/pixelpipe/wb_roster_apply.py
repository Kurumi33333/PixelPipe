"""Applying and undoing proposal writes within the shared file transaction."""
from __future__ import annotations

import json
from pathlib import Path
from sqlite3 import Connection

from . import worlddocs
from .store import now


class RosterApplyMixin:
    def roster_apply(self, pid: int, only: list[str] | None = None) -> dict:
        """Apply entries, documents, character fields, and related files as one recoverable transaction."""
        with self._roster_file_transaction() as conn:
            row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
            if not row:
                raise ValueError(f"unknown proposal {pid!r}")
            if row["kind"] == "analyze":
                raise ValueError("世界观分析只提供只读结果，不能直接写入资产清单或世界观文档")
            if row["status"] != "pending":
                raise ValueError(f"the proposal is {row['status']}, not pending")
            ch, status, keys = self._selected_proposal_items(row, only)

            applied: list[str] = []
            conflicts = self._roster_conflicts(ch, keys)
            state = self._doc_state()
            current_rows = self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")
            conflicts.extend(self._catalog_conflicts(state, current_rows))
            if any(conflict["key"] == "catalog" for conflict in conflicts):
                detail = "；".join(conflict["reason"] for conflict in conflicts if conflict["key"] == "catalog")
                raise ValueError(detail)
            work = {name: worlddocs.strip_catalog(doc["slim"]) for name, doc in state.items()}
            for i, edit in enumerate(ch.get("edits", [])):
                key = f"edit:{i}"
                if key not in keys:
                    continue
                work, why = worlddocs.apply_one(work, edit)
                if why:
                    conflicts.append({"key": key, "doc": edit.get("doc", ""), "reason": why})
                else:
                    applied.append(key)
            old = {r["id"]: r for r in current_rows}
            blocked = {conflict["key"] for conflict in conflicts}
            ok: dict[str, list] = {"add": [], "link": [], "update": [], "remove": []}
            ok["add"] = [a for a in ch.get("add", []) if f"add:{a['id']}" in keys and f"add:{a['id']}" not in blocked]
            ok["link"] = [link for link in ch.get("link", []) if f"link:{link['id']}" in keys and f"link:{link['id']}" not in blocked]
            ok["update"] = [update for update in ch.get("update", []) if f"update:{update['id']}" in keys and f"update:{update['id']}" not in blocked]
            ok["remove"] = [remove for remove in ch.get("remove", []) if f"remove:{remove['id']}" in keys and f"remove:{remove['id']}" not in blocked]
            cid = ch.get("character_id")
            do_bible = "bible" in keys and bool(ch.get("fields")) and "bible" not in blocked
            do_height = "height" in keys and ch.get("height_m") is not None and "height" not in blocked
            do_delete = "delete" in keys and bool(ch.get("irreversible_character")) and "delete" not in blocked
            if not (applied or any(ok.values()) or do_bible or do_height or do_delete):
                raise ValueError("这条提案已经没有可应用的改动了：" + "；".join(c["reason"] for c in conflicts))

            bdir = self._backup_proposal(pid, row["backup_path"], current_rows, state)

            prev_bible = prev_height = None
            if do_bible:
                prev_bible = (self.db.one("SELECT bible FROM characters WHERE id = ?", cid) or {}).get("bible")
            if do_height:
                height_of = getattr(self, "character_height", None)
                try:
                    prev_height = height_of(cid) if height_of else None
                except (ValueError, OSError):
                    prev_height = None

            applied.extend(self._apply_roster_rows(conn, ok))

            if do_delete:
                remove_character = getattr(self, "delete_character", None)
                if not remove_character:
                    raise ValueError("彻底删除还没有实现")
                result = remove_character(cid, drop_roster=True)
                applied.append("delete")
                ch = {**ch, "backup_zip": result.get("backup"), "removed": result.get("removed")}

            remove_ids = {asset["id"] for asset in ok["remove"]}
            if do_delete:
                remove_ids.add(cid)
            written = self._write_roster_docs(state, work, remove_ids)

            if do_bible:
                self.update_bible(cid, ch["fields"])
                updates = {key: ch["fields"][key] for key in ("name", "idea", "category") if key in ch["fields"]}
                if updates:
                    conn.execute(f"UPDATE roster SET {', '.join(f'{key} = ?' for key in updates)} WHERE character_id = ?",
                                 (*updates.values(), cid))
                applied.append("bible")
            if do_height:
                set_height = getattr(self, "set_character_height", None)
                if not set_height:
                    raise ValueError("写回身高还没有实现")
                set_height(cid, float(ch["height_m"]))
                applied.append("height")

            ch = self._resolve_applied_proposal_candidates(ch, applied, do_delete)

            for key in applied:
                status[key] = {"status": "applied"}
            done = ch.get("applied") or {}
            updated = {**ch, "items_status": status, "applied_docs": (ch.get("applied_docs") or []) + written,
                       "applied": {**done,
                                   "removed_rows": done.get("removed_rows", []) + [old[remove["id"]] for remove in ok["remove"] if remove["id"] in old],
                                   "updated_rows": done.get("updated_rows", []) + [{"id": update["id"], **update["was"]} for update in ok["update"]],
                                   **({"prev_bible": prev_bible} if do_bible else {}),
                                   **({"prev_height": prev_height} if do_height else {})}}
            left = self._pending_keys(updated)
            final = row["status"] if left else ("applied" if any(v.get("status") == "applied" for v in status.values()) else "rejected")
            self.db.update("roster_proposals", pid, status=final, backup_path=str(bdir), changes=updated,
                           **({"decided_at": now()} if final != "pending" else {}))
        return self.roster_proposal(pid)

    def _selected_proposal_items(self, row: dict, only: list[str] | None) -> tuple[dict, dict, set[str]]:
        ch = self._upgrade(row)
        items = self._items(ch)
        status = dict(ch.get("items_status") or {})
        keys = set(self._pending_keys(ch))
        if only is not None:
            bad = [key for key in only if key not in {it["key"] for it in items}]
            if bad:
                raise ValueError(f"the proposal has no item {', '.join(bad)}")
            keys &= set(only)
        if not keys:
            raise ValueError("nothing left to apply in this proposal" + (f": {ch['error']}" if ch.get("error") else ""))
        return ch, status, keys

    def _backup_proposal(self, pid: int, prior_path: str | None, rows: list[dict], state: dict) -> Path:
        stamp = now().replace(":", "").replace("-", "")[:15]
        bdir = Path(prior_path) if prior_path else self.p.root / "backups" / "roster" / f"{stamp}_proposal{pid}"
        if not prior_path:
            if bdir.exists() or bdir.is_symlink():
                raise FileExistsError(f"资产方案备份已存在：{bdir}")
            batch = self._current_file_batch()
            batch.write_bytes(bdir / "roster.json", json.dumps({"proposal": pid, "roster": rows},
                                                                  ensure_ascii=False, indent=1).encode("utf-8"))
            for name, doc in state.items():
                batch.write_bytes(bdir / "docs" / name, doc["raw"])
        return bdir

    def _apply_roster_rows(self, conn: Connection, ok: dict[str, list]) -> list[str]:
        applied: list[str] = []
        for asset in ok["add"]:
            self.db.insert("roster", id=asset["id"], name=asset["name"], template=asset["template"], idea=asset["idea"],
                           source=asset["source"], category=asset["category"], race=asset["race"],
                           **({"character_id": asset["character_id"]} if asset.get("character_id") else {}))
            applied.append(f"add:{asset['id']}")
        for link in ok["link"]:
            self.db.update("roster", link["id"], character_id=link["id"])
            applied.append(f"link:{link['id']}")
        for update in ok["update"]:
            fields = update.get("fields") or {"category": update["category"], "race": update.get("race") or ""}
            self.db.update("roster", update["id"], **fields)
            if "category" in fields:
                self._sync_category(update["id"], fields["category"])
            applied.append(f"update:{update['id']}")
        for remove in ok["remove"]:
            conn.execute("DELETE FROM roster WHERE id = ?", (remove["id"],))
            applied.append(f"remove:{remove['id']}")
        return applied

    def _write_roster_docs(self, state: dict, work: dict[str, str], remove_ids: set[str]) -> list[dict]:
        rows = self.db.all("SELECT * FROM roster ORDER BY created_at, rowid")
        main = worlddocs.primary(list(state), {name: doc["text"] for name, doc in state.items()}) if state else None
        written = []
        for name, doc in state.items():
            after = (worlddocs.splice_catalog(name, work[name], rows, preserve_catalog=doc["slim"], remove_ids=remove_ids)
                     if name == main or worlddocs.CATALOG_START in doc["slim"] else work[name])
            if after == doc["slim"]:
                continue
            data = worlddocs.encode(worlddocs.unslim(after, doc["keep"]), doc["fmt"])
            self._write_project_file(self.p.world_dir / name, data)
            self._reindex(name, data)
            written.append({"name": name, "before": doc["slim"], "after": after})
        return written

    def _resolve_applied_proposal_candidates(self, ch: dict, applied: list[str], do_delete: bool) -> dict:
        cid = ch.get("character_id")
        resolved_asset_ids = [key.split(":", 1)[1] for key in applied
                              if key.startswith(("add:", "link:", "update:", "remove:"))]
        resolved_asset_names = set()
        for bucket in ("add", "link", "update", "remove"):
            for asset in ch.get(bucket, []):
                if f"{bucket}:{asset['id']}" not in applied:
                    continue
                if asset.get("name"):
                    resolved_asset_names.add(asset["name"])
                if bucket == "update" and (asset.get("fields") or {}).get("name"):
                    resolved_asset_names.add(asset["fields"]["name"])
        if do_delete:
            resolved_asset_ids.append(cid)
            if ch.get("name"):
                resolved_asset_names.add(ch["name"])
        return self._resolve_analysis_candidates(ch, resolved_asset_ids, resolved_asset_names)

    def roster_rollback(self, pid: int) -> dict:
        """Undo the latest applied proposal from its backup: applied entries go, removed ones come back, classification and the
        world documents are restored byte for byte, and a character edit takes its bible fields and height back."""
        with self._roster_file_transaction():
            p = self.roster_proposal(pid)
            if not p["can_rollback"]:
                raise ValueError("only the latest applied proposal can be rolled back, not after its new entries were built into characters "
                                 "and not after the documents it changed were replaced")
            row = self.db.one("SELECT * FROM roster_proposals WHERE id = ?", pid)
            ch, ap = row["changes"], (row["changes"] or {}).get("applied") or {}
            status = ch.get("items_status") or {}
            done = {k for k, value in status.items() if value.get("status") == "applied"}
            saved = {}
            for doc in ch.get("applied_docs") or ch.get("docs") or []:
                path = Path(row["backup_path"]) / "docs" / doc["name"]
                if path.is_file():
                    saved[doc["name"]] = path.read_bytes()  # read every backup before changing any state
            conn = self.db.conn()
            for asset in ch.get("add", []):
                if f"add:{asset['id']}" in done:
                    conn.execute("DELETE FROM roster WHERE id = ?", (asset["id"],))
            for removed in ap.get("removed_rows", []):
                self.db.insert("roster", **{k: v for k, v in removed.items() if k != "character_id" or v})
            for update in ap.get("updated_rows", []):
                fields = {key: value for key, value in update.items() if key != "id"}
                self.db.update("roster", update["id"], **fields)
                if "category" in fields:
                    self._sync_category(update["id"], fields["category"])
            for link in ch.get("link", []):
                if f"link:{link['id']}" in done:
                    self.db.update("roster", link["id"], character_id=None)
            for name, data in saved.items():
                self._write_project_file(self.p.world_dir / name, data)
                self._reindex(name, data)
            if ch.get("world_before") is not None:
                self._write_project_file(self.p.world_path, ch["world_before"].encode("utf-8"))
            self._restore_analysis_candidates(ch)
            if "prev_bible" in ap and ch.get("character_id"):
                prev = ap["prev_bible"] or {}   # restore the whole bible so fields added by the edit are removed too
                self.db.update("characters", ch["character_id"], bible=prev, name=prev.get("name") or ch.get("name") or "")
                write = getattr(self, "_write_character_file", None)
                if write:
                    write(ch["character_id"])
            if "prev_height" in ap and ch.get("character_id") and ap["prev_height"] is not None:
                set_height = getattr(self, "set_character_height", None)
                if set_height:
                    set_height(ch["character_id"], float(ap["prev_height"]))
            status = {k: ({"status": "rolled_back"} if v.get("status") == "applied" else v) for k, v in status.items()}
            self.db.update("roster_proposals", pid, status="rolled_back", decided_at=now(),
                           changes={**ch, "items_status": status, "applied_docs": [], "applied": {}})
        return self.roster_proposal(pid)
