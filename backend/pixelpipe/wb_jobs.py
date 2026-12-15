"""Generation queues and worker lifecycle shared across projects."""
from __future__ import annotations

import queue
import sqlite3
import threading
import traceback
from collections.abc import Iterable

from . import videojob

DRAW_FAILURES = {"failed", "timeout", "no_image"}

# --- global generation queue ----------------------------------------------------------
_jobs: "queue.Queue[tuple[str, str, int]]" = queue.Queue()  # (project, "gen" | "sheet" | "texture", job id)
# Flow videos have their own line and worker (§154): Flow and Codex never wait for each other, and the Flow browser takes one video at a time
_conversion_guard = threading.Lock()

_video_jobs: "queue.Queue[tuple[str, str, int]]" = queue.Queue()
_workers: list[threading.Thread] = []

_lock = threading.Lock()
_job_guard = threading.RLock()
_active_character_jobs: dict[tuple[str, str], dict[str, int]] = {}
_stitch_lock = threading.Lock()   # the rows of one draw finish on different workers; only one of them stitches

WORKERS = 4   # generations run four at a time; fixed, not user-adjustable


_running = 0   # draws a worker is busy with right now; qsize() only counts the ones still waiting


def _worker_loop(jobs: "queue.Queue[tuple[str, str, int]]", get_workbench) -> None:
    global _running
    while True:
        project_id, kind, row_id = jobs.get()
        with _lock:
            _running += 1
        active_key = None
        try:
            wb = get_workbench(project_id)
            if kind == "texture":
                from .texture_generation import run_texture
                run_texture(wb.p, row_id)
                continue
            with _job_guard:
                owner = (wb.db.one("SELECT character_id FROM sheets WHERE id = ?", row_id) if kind == "sheet"
                         else wb.db.one("SELECT s.character_id, s.clip FROM generations g JOIN specs s ON s.id = g.spec_id WHERE g.id = ?", row_id))
                if owner:
                    step = "sheet" if kind == "sheet" else "views" if owner["clip"] == "view" else "motions"
                    active_key = (project_id, owner["character_id"])
                    counts = _active_character_jobs.setdefault(active_key, {})
                    counts[step] = counts.get(step, 0) + 1
            wb.run_sheet(row_id) if kind == "sheet" else wb.run_generation(row_id)
        except Exception as error:  # post-processing can fail after the generator has already returned an image
            traceback.print_exc()
            if active_key:
                try:
                    table = "sheets" if kind == "sheet" else "generations"
                    row = wb.db.one(f"SELECT status FROM {table} WHERE id = ?", row_id)
                    if row and row["status"] not in DRAW_FAILURES:
                        wb.db.update(table, row_id, status="failed", error=str(error))
                except sqlite3.Error:
                    traceback.print_exc()
        finally:
            if active_key:
                with _job_guard:
                    counts = _active_character_jobs[active_key]
                    n = counts[step] - 1
                    if n:
                        counts[step] = n
                    else:
                        del counts[step]
                    if not counts:
                        del _active_character_jobs[active_key]
            with _lock:
                _running -= 1
            jobs.task_done()


def ensure_workers(get_workbench) -> None:
    _workers[:] = [w for w in _workers if w.is_alive()]
    names = {w.name for w in _workers}
    for i in range(WORKERS):
        if f"pixelpipe-gen-{i}" not in names:
            w = threading.Thread(target=_worker_loop, args=(_jobs, get_workbench), name=f"pixelpipe-gen-{i}", daemon=True)
            w.start(); _workers.append(w)
    for i in range(len(videojob.slot_projects())):   # one video worker per Flow slot (§169)
        if f"pixelpipe-video-{i}" not in names:
            w = threading.Thread(target=_worker_loop, args=(_video_jobs, get_workbench), name=f"pixelpipe-video-{i}", daemon=True)
            w.start(); _workers.append(w)


def enqueue_jobs(project_id: str, kind: str, ids: Iterable[int], get_workbench, *, video: bool = False) -> None:
    jobs = _video_jobs if video else _jobs
    for row_id in ids:
        jobs.put((project_id, kind, row_id))
    ensure_workers(get_workbench)


def queue_size() -> int:
    return _jobs.qsize() + _video_jobs.qsize()


def running_size() -> int:
    return _running
