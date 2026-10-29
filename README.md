# PixelPipe

Asset pipeline for the Unity town "Echo3D": generate pixel-art characters and animations (Codex / Nano Banana images, Google Flow
videos), gate them, approve them, export them to Unity. The living spec is [`docs/HANDBOOK.md`](docs/HANDBOOK.md).

## Layout

| Folder | What is in it |
|---|---|
| `backend/` | FastAPI service, the image pipeline (`pixelpipe/`), tests, one-off tools (`scripts/`, incl. `scripts/motionpack/` for the pose-guide mocap) |
| `frontend/` | The React workbench (Vite + TypeScript + Tailwind + shadcn). Layout rules: `CLAUDE.md` |
| `projects/<id>/` | One project's data. `project.json`, `characters/`, `world/`, `concept/`, `assets/approved/` are versioned; `local/` (database, runs, Flow login) is not |
| `game/` | The playable Unity demo (`EchoDemo/`); `tools/` has the batch-mode build scripts |
| `unity/` | `com.pixelpipe.importer`, the package that imports approved assets into Unity |
| `assets3d/` | Raw 3D models of the town (GLB) and their manifests |
| `scripts/flow/` | Google Flow automation: the resident browser server (`server.mjs`), login, one-off commands |
| `docs/` | `HANDBOOK.md`, research notes, pose guides, review previews |

## Run

```bash
cd backend && uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
cd frontend && npm install && npm run dev      # http://localhost:5173
```

Checks: `npx tsc -b` and `npm run lint` in `frontend/`; `uv run pytest -q tests/<file>` in `backend/`.
