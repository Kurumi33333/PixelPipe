#!/usr/bin/env python
"""Write a normal map for every exported clip that has a `*.pixelpipe.json` manifest.

    python backend/scripts/sprite_normals.py --root local/preview/pack --force

Walks `--root` recursively; for each manifest it reads `texture` (the clip's png beside it) and `cell` (one frame), makes
`<clip>_n.png` next to them with the `spritefusion-sprite-normals` CLI, and records it as the manifest's `normal`. The
manifest keeps its key order, so a diff shows the one added line.

`--root` is required and has no default on purpose: this script must never pick a project's assets by itself.
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))   # backend/, so `pixelpipe` imports from the repo root too
from pixelpipe import spritenormals  # noqa: E402


def manifests(root: Path) -> list[Path]:
    """Every export manifest under `root`, in a stable order."""
    return sorted(root.rglob("*.pixelpipe.json"))


def run(root: Path, strength: float = 1.5, force: bool = False) -> int:
    """Make the normal map of every clip under `root`; one printed line per clip. Returns the exit code."""
    if not spritenormals.available():
        print(f"missing {spritenormals.BIN}: build spritefusion-sprite-normals first", file=sys.stderr)
        return 1
    for mf in manifests(root):
        manifest = json.loads(mf.read_text(encoding="utf-8"))
        clip, cell, texture = manifest.get("clip"), manifest.get("cell"), manifest.get("texture")
        src = mf.parent / texture if texture else None
        if not clip or not cell or src is None or not src.is_file():
            print(f"{mf.relative_to(root)}: no clip/texture/cell, skipped")
            continue
        name = spritenormals.normal_name(clip)
        if (mf.parent / name).exists() and not force:
            print(f"{clip}: {name} exists, skipped (--force replaces it)")
            continue
        nrm = spritenormals.normal_map(src.read_bytes(), tuple(cell), strength)
        if not nrm:
            print(f"{clip}: no normal map (CLI went missing mid-run)", file=sys.stderr)
            continue
        (mf.parent / name).write_bytes(nrm)
        manifest["normal"] = name   # the importer pairs it with `texture`
        mf.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"{clip}: {name} ({cell[0]}x{cell[1]}, strength {strength})")
    return 0


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Write normal maps for exported sprite clips.")
    ap.add_argument("--root", required=True, help="folder to walk for *.pixelpipe.json manifests")
    ap.add_argument("--strength", type=float, default=1.5, help="normal strength (0..8, default 1.5)")
    ap.add_argument("--force", action="store_true", help="replace a normal map that already exists")
    a = ap.parse_args(argv)
    root = Path(a.root)
    if not root.is_dir():
        print(f"no such folder: {root}", file=sys.stderr)
        return 1
    return run(root, a.strength, a.force)


if __name__ == "__main__":
    raise SystemExit(main())
