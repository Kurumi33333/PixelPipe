# PixelPipe backend

Project-isolated workbench service: specs → gacha draws (Codex CLI) → conversion → gates →
review → promote to `projects/<id>/assets/approved/` → Unity export. Design: `docs/HANDBOOK.md`.

```bash
uv sync
uv run pytest -q
uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
```

For video frame extraction, place the CLI from the
[Pixel Pusher v0.0.7 release](https://github.com/wjhrdy/pixel-pusher/releases/tag/v0.0.7)
in the repository's `local/bin/` as `pixel-pusher.exe` on Windows or
`pixel-pusher` elsewhere. Set `PIXELPIPE_PIXEL_PUSHER` to use another path.

| Module | Role |
|---|---|
| `config.py` | loads `projects/<id>/project.json` over tool defaults; per-project paths |
| `store.py` | one SQLite file per project (`projects/<id>/local/pixelpipe.db`) |
| `prompts.py` | public image prompt entry points; `prompt_*.py` own shared wording, appearance, sheets and motions |
| `generation.py` | Codex CLI adapter (read-only sandbox, timeout, quota snapshots) |
| `imaging/convert.py` | chroma key, sprite detection, shared pixel grid, palette, pad to class cell |
| `imaging/gates.py` | G1–G6, G5b and cycle-aware frame ordering |
| `workbench.py` | project service entry point and startup recovery |
| `wb_jobs.py`, `wb_job_history.py` | shared generation workers and per-project job history |
| `wb_views.py`, `wb_conversion.py` | shared four-view palette and height, candidate conversion, outline and quality gates |
| `wb_world.py`, `wb_roster*.py` | world documents, roster entries, analysis and proposal review/application |
| `wb_file_transaction.py`, `wb_files.py`, `wb_library.py` | transaction markers, file staging, asset library backups and recovery |
| `api.py`, `api_*.py` | app setup, feature routers and shared HTTP error handling |

Keep HTTP handling in the routers and image processing in `imaging/`. Workbench
operations keep the database and file writes together, so applying a proposal and
undoing it go through the same recoverable transaction.

Tests run against a temporary projects directory and stub image generation (no quota used).

## Running without Codex (offline loop)

```bash
PIXELPIPE_FAKE_GENERATION=synthetic uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
```

Draws produce synthetic sheets (see `pixelpipe/fakegen.py`, handbook §22): the queue, conversion,
gates, review, approve and Unity export all run for real; only the image source is fake.
`PIXELPIPE_FAKE_PROFILE=good,merged` picks the quality of successive draws. To get real sheets
into offline runs, record on a machine with Codex (`PIXELPIPE_RECORD_DIR=fixtures/runs`), commit
the folder, then replay with `PIXELPIPE_FAKE_GENERATION=replay PIXELPIPE_REPLAY_DIR=fixtures/runs`.

Web e2e on a machine with its own Chromium: `PW_CHROMIUM=/path/to/chromium npm run e2e` (in `frontend/`).
