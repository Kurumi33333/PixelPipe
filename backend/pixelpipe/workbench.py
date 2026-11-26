"""Workbench service: specs -> gacha draws -> candidates -> approve/reject -> promote -> export.

One Workbench per project, with an isolated store and folders. The generation
workers are shared across projects.
"""
from __future__ import annotations

import threading
from collections.abc import Iterable
from pathlib import Path

from .config import REPO_ROOT, Project, load_project
from .prompts import is_creature
from .store import Store
from .trash import Trash
from .wb_asset_lifecycle import AssetLifecycleMixin
from .wb_batch import BatchProductionMixin
from .wb_candidates import CandidateMixin
from .wb_cast import CastMixin
from .wb_character import CharacterMixin
from .wb_conversion import ConversionMixin
from .wb_draw import DrawMixin
from .wb_errors import CharacterBusy as CharacterBusy
from .wb_export import ExportMixin
from .wb_file_transaction import RosterTransactionMixin
from .wb_flow_image import FlowImageMixin
from .wb_job_history import JobHistoryMixin
from .wb_jobs import WORKERS as WORKERS
from .wb_jobs import _active_character_jobs as _active_character_jobs
from .wb_jobs import _job_guard as _job_guard
from .wb_jobs import (
    _lock,
    enqueue_jobs,
)
from .wb_jobs import queue_size as queue_size
from .wb_jobs import running_size as running_size
from .wb_library import LibraryMixin
from .wb_matrix import MatrixMixin
from .wb_normalize import NormalizeMixin
from .wb_playtest import NORMAL_STRENGTH as NORMAL_STRENGTH
from .wb_playtest import PlaytestMixin
from .wb_references import ReferenceMixin
from .wb_roster import RosterMixin
from .wb_roster_analysis import RosterAnalysisMixin
from .wb_roster_apply import RosterApplyMixin
from .wb_roster_review import RosterReviewMixin
from .wb_sheets import SheetMixin
from .wb_video import VideoMixin
from .wb_views import ViewMixin
from .wb_workflow import WorkflowMixin
from .wb_world import WorldMixin

REJECT_TAGS = ["不顺", "像踏步", "半步/单侧", "换人了", "比例不对", "画大了", "道具错", "有残留", "其他"]

# The sizes the pipeline really uses; the front-end's spec page quotes them (§435) instead of repeating numbers of its own.
CHARACTER_HEIGHTS = REPO_ROOT / "game" / "Assets" / "Echo" / "character_heights.json"   # scripts/game_res_export.py DEFAULT_HEIGHTS
ROWS_PER_M = 20          # one world metre is this many pixel rows (that script's --rows-per-m default)
MIN_ROWS = 16            # no character is drawn shorter than this (its MIN_TARGET_ROWS)

_benches: dict[str, "Workbench"] = {}

def get_workbench(project_id: str) -> "Workbench":
    with _lock:
        if project_id not in _benches:
            _benches[project_id] = Workbench(load_project(project_id))
        return _benches[project_id]


class Workbench(
    RosterTransactionMixin,
    BatchProductionMixin,
    JobHistoryMixin,
    CastMixin,
    MatrixMixin,
    ReferenceMixin,
    SheetMixin,
    AssetLifecycleMixin,
    DrawMixin,
    VideoMixin,
    FlowImageMixin,
    ViewMixin,
    ConversionMixin,
    CandidateMixin,
    PlaytestMixin,
    NormalizeMixin,
    ExportMixin,
    LibraryMixin,
    CharacterMixin,
    RosterMixin,
    WorldMixin,
    RosterAnalysisMixin,
    RosterReviewMixin,
    RosterApplyMixin,
    WorkflowMixin,
):
    MIN_ROWS = MIN_ROWS
    ROWS_PER_M = ROWS_PER_M

    last_publish: dict | None = None   # what the latest acceptance wrote to the game (§512)
    def __init__(self, project: Project):
        self.p = project
        self.db = Store(project)
        self.trash = Trash(project.root, self.db)   # the ONE way user work is deleted (trash.py, handbook §576)
        self._look_override: dict[int, dict] = {}   # candidates being converted to another look (see approve)
        self._file_batch_local = threading.local()
        self._recover_library_clear_stages()
        self._recover_roster_apply_stages()
        for c in self.db.all("SELECT id FROM characters WHERE template IS NOT NULL"):   # cells added to a template later (e.g. the four views) appear on old characters
            self._instantiate(c["id"])
        for c in self.db.all("SELECT id, asset_class FROM characters WHERE id = family_id AND variant_name = '默认' AND archived = 0 AND template IS NOT NULL"):
            if is_creature(c):
                with self._roster_file_transaction():
                    self._ensure_creature_life_stages(c["id"])
            elif str(c["asset_class"]).startswith("humanoid"):
                with self._roster_file_transaction():
                    self._ensure_human_ages(c["id"])
        self._backfill_age_heights()
        self._recover_jobs()
        self.db.conn().execute("UPDATE candidates SET busy = NULL WHERE busy IS NOT NULL")   # a conversion cut off by a restart is not running any more
        self.db.conn().commit()
        self._init_batch_production()

    def _heights_file(self) -> Path:
        return CHARACTER_HEIGHTS

    def _enqueue_jobs(self, kind: str, ids: Iterable[int], *, video: bool = False) -> None:
        enqueue_jobs(self.p.id, kind, ids, get_workbench, video=video)
