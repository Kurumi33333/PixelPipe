"""Dispatch project-wide character production through the existing generation queues."""
from __future__ import annotations

import logging
import sqlite3
import threading
import time
from contextlib import closing
from pathlib import Path

from . import videojob
from .config import PROJECTS_DIR
from .wb_flow_image import ENGINE as FLOW_IMAGE_ENGINE
from .wb_jobs import DRAW_FAILURES, WORKERS, _active_character_jobs, _job_guard
from .wb_roster import asset_category

_CAST_CATEGORIES = {"character", "creature"}
_OPEN = "('queued', 'working', 'review')"
_LOG = logging.getLogger(__name__)


def resume_batch_projects(get_workbench) -> None:
    """Resume saved batches on backend startup, even if no browser is open."""
    for config in PROJECTS_DIR.glob("*/project.json"):
        database = config.parent / "local" / "pixelpipe.db"
        if not database.is_file():
            continue
        try:
            with closing(sqlite3.connect(f"{database.resolve().as_uri()}?mode=ro", uri=True)) as db:
                exists = db.execute("SELECT 1 FROM sqlite_master WHERE name = 'batch_production'").fetchone()
                active = exists and db.execute(f"SELECT 1 FROM batch_production WHERE state IN {_OPEN} LIMIT 1").fetchone()
                if active:
                    get_workbench(config.parent.name)
        except (OSError, ValueError, sqlite3.Error):
            _LOG.exception("Could not resume batch production for %s", config.parent.name)


class BatchProductionMixin:
    def _init_batch_production(self) -> None:
        self._batch_thread: threading.Thread | None = None
        self._batch_thread_lock = threading.Lock()
        self._resume_batch_production()

    def _resume_batch_production(self) -> None:
        with self._batch_thread_lock:
            if self._batch_thread is not None and self._batch_thread.is_alive():
                return
            if not self.db.one(f"SELECT 1 FROM batch_production WHERE state IN {_OPEN} LIMIT 1"):
                return
            self._batch_thread = threading.Thread(
                target=self._batch_loop, name=f"pixelpipe-batch-{self.p.id}", daemon=True,
            )
            self._batch_thread.start()

    def batch_production_status(self) -> dict:
        rows = self.db.all(
            "SELECT b.id, b.state, b.error, COALESCE(c.name, r.name, b.id) AS name, c.id AS character_id "
            "FROM batch_production b LEFT JOIN characters c ON c.id = b.id LEFT JOIN roster r ON r.id = b.roster_id "
            "WHERE COALESCE(c.archived, 0) = 0 AND (c.id IS NOT NULL OR r.id IS NOT NULL) ORDER BY b.rowid"
        )
        return {
            "total": len(rows),
            "working": sum(r["state"] in ("queued", "working") for r in rows),
            "done": sum(r["state"] == "done" for r in rows),
            "review": [self._batch_public_row(r) for r in rows if r["state"] == "review"],
            "errors": [self._batch_public_row(r) for r in rows if r["state"] == "failed"],
        }

    @staticmethod
    def _batch_public_row(row: dict) -> dict:
        return {key: row[key] for key in ("id", "name", "character_id", "error")}

    def start_batch_production(self) -> dict:
        templates = self.p.cfg.get("asset_templates", {})
        unbuilt = self.db.all("SELECT id, template, category FROM roster WHERE character_id IS NULL ORDER BY rowid")
        cast = self.db.all(
            "SELECT id, asset_class, bible FROM characters c WHERE archived = 0 AND "
            "(COALESCE(family_id, id) = id OR sheet_id IS NOT NULL "
            "OR EXISTS (SELECT 1 FROM sheets WHERE character_id = c.id AND pick != 'rejected')) ORDER BY rowid"
        )
        targets = {
            r["id"]: r["id"] for r in unbuilt
            if asset_category(templates.get(r["template"], {}).get("asset_class", ""), r) in _CAST_CATEGORIES
        }
        for c in cast:
            if asset_category(c["asset_class"], c["bible"] or {}) in _CAST_CATEGORIES:
                targets.setdefault(c["id"], None)
        if not targets:
            raise ValueError("资产设定集里还没有可批量制作的角色")
        with self.db.transaction() as db:
            db.executemany(
                "INSERT INTO batch_production (id, roster_id) VALUES (?, ?) ON CONFLICT(id) DO UPDATE SET "
                "state = 'queued', task = NULL, attempts = 0, recovery_id = NULL, error = NULL "
                "WHERE batch_production.state IN ('failed', 'done')",
                targets.items(),
            )
        self._resume_batch_production()
        return self.batch_production_status()

    def _batch_loop(self) -> None:
        while True:
            with _job_guard:
                self._batch_tick()
            with self._batch_thread_lock:
                if not self.db.one(f"SELECT 1 FROM batch_production WHERE state IN {_OPEN} LIMIT 1"):
                    self._batch_thread = None
                    return
            time.sleep(2)

    def _batch_tick(self) -> None:
        rows = self.db.all(f"SELECT * FROM batch_production WHERE state IN {_OPEN} ORDER BY state = 'queued', rowid")
        slots = {
            "image": WORKERS - self.db.one("SELECT count(*) AS n FROM sheets WHERE status IN ('queued', 'running')")["n"],
            "video": max(1, len(videojob.slot_projects())),
        }
        for job in self.db.all("SELECT engine, count(*) AS n FROM generations WHERE status IN ('queued', 'running') GROUP BY engine"):
            slots["video" if job["engine"] in ("video", FLOW_IMAGE_ENGINE) else "image"] -= job["n"]
        for row in rows:
            try:
                self._advance_batch_character(row, slots)
            except Exception as exc:
                _LOG.warning("Batch production stopped for %s: %s", row["id"], exc, exc_info=True)
                self.db.update("batch_production", row["id"], state="failed", error=str(exc) or type(exc).__name__)

    def _advance_batch_character(self, row: dict, slots: dict[str, int]) -> None:
        cid = row["id"]
        char = self.db.one("SELECT id, sheet_id, archived FROM characters WHERE id = ?", cid)
        if not char and row["roster_id"]:
            if slots["image"] <= 0:
                return
            result = self.roster_build([row["roster_id"]])
            if result["errors"]:
                raise ValueError(result["errors"][0]["error"])
            char = self.db.one("SELECT id, sheet_id, archived FROM characters WHERE id = ?", cid)
        if not char or char["archived"] or self.locked(cid):
            self.db.update("batch_production", cid, state="done")
            return
        if not char["sheet_id"]:
            slots["image"] -= self._batch_design(row, slots["image"])
            return
        if row["sheet_id"] != char["sheet_id"]:
            row.update(sheet_id=char["sheet_id"], task=None, attempts=0, recovery_id=None)
            self.db.update("batch_production", cid, state="working", sheet_id=row["sheet_id"],
                           task=None, attempts=0, recovery_id=None)
        if self._batch_busy(cid):
            if row["state"] != "working":
                self.db.update("batch_production", cid, state="working")
            return
        self._batch_assets(row, slots)

    def _batch_busy(self, cid: str) -> bool:
        return bool(_active_character_jobs.get((self.p.id, cid))) or bool(self.db.one(
            "SELECT 1 FROM specs s JOIN generations g ON g.spec_id = s.id "
            "WHERE s.character_id = ? AND g.status IN ('queued', 'running') UNION ALL "
            "SELECT 1 FROM specs s JOIN candidates c ON c.spec_id = s.id WHERE s.character_id = ? AND c.busy IS NOT NULL LIMIT 1",
            cid, cid,
        ))

    def _batch_design(self, row: dict, slots: int) -> int:
        cid = row["id"]
        sheets = self.db.all("SELECT status, pick, raw_path, error FROM sheets WHERE character_id = ? ORDER BY id DESC", cid)
        if any(s["status"] in ("queued", "running") for s in sheets):
            self.db.update("batch_production", cid, state="working")
            return 0
        if any(s["status"] == "done" and s["pick"] != "rejected" and s["raw_path"] and Path(s["raw_path"]).is_file()
               for s in sheets):
            if row["state"] != "review":
                self.db.update("batch_production", cid, state="review", task=None, attempts=0)
            return 0
        if slots <= 0:
            return 0
        self._batch_attempt(row, "sheet", sheets[0].get("error") if sheets else None)
        return len(self.draw_sheets(cid, min(2, slots)))

    def _batch_attempt(self, row: dict, task: str, error: str | None) -> None:
        attempts = row["attempts"] if row["task"] == task else 0
        if attempts:
            raise ValueError(error or "没有通过检查的候选")
        self.db.update("batch_production", row["id"], state="working", task=task, attempts=1,
                       recovery_id=row["recovery_id"] if row["task"] == task else None)

    def _batch_assets(self, row: dict, slots: dict[str, int]) -> None:
        cid = row["id"]
        detail = self.character_detail(cid)
        cells = [c for c in detail["cells"] if c["status"] != "approved"]
        if not cells:
            self.db.update("batch_production", cid, state="done")
            return
        views = [c for c in cells if c["clip"] == "view"]
        ready = views or [c for c in cells if c["ready"]]
        if not ready:
            raise ValueError("缺少所需的参考动作")
        for cell in ready:
            if self._batch_adopt(cell):
                return  # refresh prerequisites before choosing the next cell
        cell = ready[0]
        clip = cell["clip"]
        queue = "image" if views or cell["still"] else "video"
        if slots[queue] <= 0:
            return
        group = [c for c in ready if c["clip"] == clip]
        task = clip
        jobs = self.db.all(
            "SELECT g.id, g.engine, g.status, g.error, g.meta, g.spec_id FROM generations g JOIN specs s ON s.id = g.spec_id "
            "WHERE s.character_id = ? AND s.clip = ? ORDER BY g.id DESC", cid, clip,
        )
        missing = {c["spec_id"] for c in group}
        if not views and not cell["still"] and self._batch_recover_video(row, task, jobs, missing):
            slots[queue] -= 1
            return
        last_error = next((job["error"] for job in jobs if job["status"] in DRAW_FAILURES | {"skipped"} and job["error"]), None)
        self._batch_attempt(row, task, f"{clip} · {last_error or '没有通过检查的候选'}")
        if views:
            ids = self.draw(cell["spec_id"], 1, only_views={c["direction"] for c in views})
        elif cell["still"]:
            ids = self.draw(cell["spec_id"], 1, only_views={c["direction"] for c in group})
        else:
            ids = self.draw_video(cell["spec_id"], only_specs=missing)
        slots[queue] -= len(ids)

    def _batch_adopt(self, cell: dict) -> bool:
        pick = cell["show_candidate"]
        if not pick:
            return False
        cand = self.candidate(pick["id"])
        if cand["status"] != "pending" or cand.get("busy") or (cand.get("report") or {}).get("overall") != "pass":
            return False
        self.approve(pick["id"], approved_by="batch", require_pass=True)
        return True

    def _batch_recover_video(self, row: dict, task: str, jobs: list[dict], missing: set[int]) -> bool:
        if row["task"] == task and row["recovery_id"] is not None:
            return False
        for job in jobs:
            if job["engine"] != "video" or job["status"] not in ("failed", "done"):
                continue
            if job["status"] == "done" and row["task"] == task and row["attempts"]:
                continue  # this batch already tried a fresh video for the action
            ids = set(((job["meta"] or {}).get("video_specs") or {}).values()) or {job["spec_id"]}
            if not missing & ids:
                continue
            try:
                self.generation_video(job["id"])
            except KeyError:
                continue
            attempts = row["attempts"] if row["task"] == task else 0
            self.db.update("batch_production", row["id"], state="working", task=task,
                           attempts=attempts, recovery_id=job["id"])
            self.retry_video_processing(job["id"], only_specs=missing)
            return True
        return False
