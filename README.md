# PixelPipe

Workbench for generating, reviewing, and exporting pixel-art characters and animations. The living spec is [`docs/HANDBOOK.md`](docs/HANDBOOK.md).

## Layout

| Folder | What is in it |
|---|---|
| `backend/` | FastAPI service, the image pipeline (`pixelpipe/`), tests, one-off tools (`scripts/`, incl. `scripts/motionpack/` for the pose-guide mocap) |
| `frontend/` | The React workbench (Vite + TypeScript + Tailwind + shadcn). Layout rules: `CLAUDE.md` |
| `projects/<id>/` | Project configuration in `project.json`. Project content and local state stay in the local checkout. |
| `scripts/flow/` | Google Flow automation: the resident browser server (`server.mjs`), login, one-off commands |
| `docs/` | Workbench design handbook |

## Run

```bash
cd backend && uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
cd frontend && npm install && npm run dev      # http://localhost:5173
```

Checks: `npx tsc -b` and `npm run lint` in `frontend/`; `uv run pytest -q tests/<file>` in `backend/`.
