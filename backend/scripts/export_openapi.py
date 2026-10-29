"""Write the API's OpenAPI schema to frontend/openapi.json (the front-end generates its types from it: `npm run gen:api`).

Run from backend/: uv run python scripts/export_openapi.py        (add --check to fail when the file is stale)
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

OUT = Path(__file__).resolve().parents[2] / "frontend" / "openapi.json"


def current() -> str:
    from pixelpipe.api import app

    return json.dumps(app.openapi(), ensure_ascii=False, indent=2, sort_keys=True) + "\n"


if __name__ == "__main__":
    text = current()
    if "--check" in sys.argv:
        if not OUT.exists() or OUT.read_text(encoding="utf-8").replace("\r\n", "\n") != text:
            sys.exit("frontend/openapi.json is stale: run `uv run python scripts/export_openapi.py` and `npm run gen:api` in frontend/")
    else:
        OUT.write_text(text, encoding="utf-8", newline="\n")
        print(f"wrote {OUT}")
