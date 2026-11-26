# PixelPipe

Asset pipeline for the Unity town "Echo3D": generate pixel-art characters and animations (Codex / Nano Banana images, Google Flow
videos), gate them, approve them, export them to Unity. The living spec is [`docs/HANDBOOK.md`](docs/HANDBOOK.md).

## Layout

| Folder | What is in it |
|---|---|
| `backend/` | FastAPI service, the image pipeline (`pixelpipe/`), tests, one-off tools (`scripts/`, incl. `scripts/motionpack/` for the pose-guide mocap) |
| `frontend/` | The React workbench (Vite + TypeScript + Tailwind + shadcn). Layout rules: `CLAUDE.md` |
| `projects/<id>/` | Shared `project.json` configuration is versioned. Character definitions, world content, generated assets, databases and Flow login data stay local |
| `scripts/` | Workbench automation: `flow/` (Google Flow browser server) and local-output cleanup |
| `docs/` | Workbench documentation; game plans, art reviews and experiment outputs stay local |
| `local/` | Ignored task outputs; `bin/`, `backup/` and `keep/` retain tools, backups and reusable caches |

## Run

```bash
cd backend && uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000 --reload --reload-dir pixelpipe
cd frontend && npm install && npm run dev      # http://localhost:5173
```

Checks: `npx tsc -b` and `npm run lint` in `frontend/`; `uv run pytest -q tests/<file>` in `backend/`.

## Repository scope

This repository versions the workbench. Local Unity projects (`game/`, `unity/`), source models (`assets3d/`), generated
character assets, project content, game-only tools and experiment outputs are excluded. Export asset packs from the
workbench when they are needed by a game project.

## Local outputs

Put diagnostic screenshots, logs and experiments in `local/<task>/`, outside Unity's `Assets/` tree. Keep databases, login
sessions and job recovery files in `projects/<id>/local/`; effect generation job state migrates there from its former assets path.
`python scripts/clean_tmp.py --dry` previews cleanup. The daily Windows task removes task outputs not modified for three days,
retaining `local/bin`, `local/backup`, `local/keep`, project runtime data and the official build.
