# PixelPipe backend

Project-isolated workbench service: specs → gacha draws (Codex CLI) → conversion → gates →
review → promote to `projects/<id>/assets/approved/` → Unity export. Design: `docs/HANDBOOK.md`.

```bash
uv sync
uv run pytest -q
uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
```

| Module | Role |
|---|---|
| `config.py` | loads `projects/<id>/project.json` over tool defaults; per-project paths |
| `store.py` | one SQLite file per project (`projects/<id>/local/pixelpipe.db`) |
| `prompts.py` | compiles prompts from project style + character bible + clip wording |
| `generation.py` | Codex CLI adapter (read-only sandbox, timeout, quota snapshots) |
| `imaging/convert.py` | chroma key, sprite detection, shared pixel grid, palette, pad to class cell |
| `imaging/gates.py` | G1–G6, G5b and cycle-aware frame ordering |
| `workbench.py` | service layer + global serial generation queue |
| `api.py` | FastAPI routes under `/api/projects/{pid}/...` |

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
