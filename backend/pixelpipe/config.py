"""Project configuration (projects/<id>/project.json) and per-project paths.

Everything project-specific lives in project.json; the tool only supplies defaults
(handbook §18). Local, non-versioned data goes to projects/<id>/local/.
"""
from __future__ import annotations

import copy
import json
import os
from dataclasses import dataclass, field, replace
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
PROJECTS_DIR = Path(os.environ.get("PIXELPIPE_PROJECTS", REPO_ROOT / "projects"))
DIRECTION_MIRRORS = {"e": "w"}


def mirror_source(direction: str) -> str | None:
    return DIRECTION_MIRRORS.get(direction)


def source_cell(cell: str) -> str:
    clip, _, direction = cell.rpartition("_")
    source = mirror_source(direction)
    return f"{clip}_{source}" if source else cell


def motion_directions(clip: dict) -> list[str]:
    directions = list(clip["directions"])
    for target, source in DIRECTION_MIRRORS.items():
        if target in directions or source in directions:
            directions = list(dict.fromkeys([*directions, source, target]))
    return directions

# Tool defaults; project.json values override these key by key.
DEFAULTS: dict = {
    "art": {"style_tags": "pixel art, crisp hard-edged pixels, limited palette, dark outline, no anti-aliasing",
            "tile_px": 32, "ppu": 32, "palette_colors": 32, "reserved_colors": {}},
    "generation": {"chroma_key": "#FF00FF", "sheet_layout": [4, 2], "canvas": [1536, 1024], "timeout_s": 300},
    "gates": {
        # Smoothness thresholds (G5). Calibrate per project against its human-approved benchmark.
        "smooth_mean": 10.0, "smooth_max": 13.0, "hold_step": 3.0,
        # Cycle completeness (G5b).
        "cycle_amp_balance": 0.7, "cycle_dur_balance": 0.6,
        # Gait continuity (G8); `gait_bands` overrides individual (warn, fail) bands. Off for the fake-art test projects.
        "gait": True,
        # Feet line (G4): (pass up to, warn up to) px of spread of the lowest row; head centre spread allowed for a pass.
        "baseline_feet": [1, 2], "baseline_head": 2,
        # Video candidates (§152) are read on one fixed grid from consecutive frames: nothing can be misplaced or shuffled, so the bands
        # that catch that in drawn sheets only measure the motion itself (a run bounces and leaves the ground). These replace the above.
        "video": {"smooth_mean": 30.0, "smooth_max": 36.0, "baseline_feet": [10, 16], "baseline_head": 5,
                  "gait_bands": {"head_w": [0.22, 0.3], "max_step": [0.4, 0.5], "bob": [0.08, 0.12], "bob_jump": [0.07, 0.12],
                                 "area_dev": [0.1, 0.15]}},
    },
    "classes": {},
    "animation_sets": {},
    "unity": {"driver": "animator_controller"},
}


def _merge(base: dict, over: dict) -> dict:
    out = copy.deepcopy(base)
    for k, v in over.items():
        out[k] = _merge(out[k], v) if isinstance(v, dict) and isinstance(out.get(k), dict) else v
    return out


@dataclass
class Project:
    id: str
    root: Path
    cfg: dict = field(repr=False)

    # --- paths -------------------------------------------------------------
    @property
    def local(self) -> Path:
        """Non-versioned data: database, runs, candidates (gitignored)."""
        p = self.root / "local"
        p.mkdir(parents=True, exist_ok=True)
        return p

    @property
    def db_path(self) -> Path:
        return self.local / "pixelpipe.db"

    @property
    def runs_dir(self) -> Path:
        return self.local / "runs"

    @property
    def approved_dir(self) -> Path:
        return self.root / "assets" / "approved"

    @property
    def world_path(self) -> Path:
        """The world-building document (handbook §25), plain text / markdown, versioned with the project."""
        return self.root / "WORLD.md"

    @property
    def world_dir(self) -> Path:
        """Uploaded world documents (md / txt / html: editable, roster changes are written back, §43) kept as originals; extracted text in world/.text/."""
        return self.root / "world"

    @property
    def characters_dir(self) -> Path:
        return self.root / "characters"

    # --- config accessors ---------------------------------------------------
    @property
    def art(self) -> dict:
        return self.cfg["art"]

    @property
    def style_text(self) -> str:
        """The style line of every picture prompt: art.style_tags only (§73). The project has its own pixel-art spec; nothing is
        analysed from the world and fed to the image model (handbook §578)."""
        return self.art["style_tags"]

    @property
    def gen(self) -> dict:
        return self.cfg["generation"]

    @property
    def gates(self) -> dict:
        return self.cfg["gates"]

    def cls(self, name: str) -> dict:
        try:
            return self.cfg["classes"][name]
        except KeyError as e:
            raise KeyError(f"project {self.id!r} has no asset class {name!r}") from e

    @property
    def grip_classes(self) -> dict:
        return self.cfg.get("grip_classes", {})

    def grip_clips(self, animation_set: str, grip: str) -> list[str]:
        """The clips of the set a grip class has its own cells of (§165): the per_grip ones, minus those the class leaves out."""
        g = self.grip_classes[grip]
        return [c["clip"] for c in self.cfg["animation_sets"].get(animation_set, [])
                if c.get("per_grip") and g.get("clips", {}).get(c["clip"], {}) is not None]

    def clip_def(self, animation_set: str, clip: str, grip: str | None = None) -> dict:
        """The clip's definition. 'attack@staff' is the staff cell of a per-grip clip (§165): the base clip with the class's
        overrides and its grip line. A plain name is the character's primary grip (`grip`), the cells drawn before grip classes."""
        base, _, suffix = clip.partition("@")
        for c in self.cfg["animation_sets"].get(animation_set, []):
            if c["clip"] == base:
                break
        else:
            raise KeyError(f"project {self.id!r}: clip {clip!r} not in animation set {animation_set!r}")
        g = suffix or grip
        if not g or not c.get("per_grip") or g not in self.grip_classes:
            if suffix:
                raise KeyError(f"project {self.id!r}: clip {base!r} has no grip class {suffix!r}")
            return c
        cls = self.grip_classes[g]
        over = cls.get("clips", {}).get(base, {})
        if over is None:
            raise KeyError(f"project {self.id!r}: grip class {g!r} has no {base!r}")
        out = {**c, **over, "clip": clip, "base": base, "grip": g, "grip_line": cls.get("prompt", ""), "grip_zh": cls.get("zh", "")}
        if suffix:
            out["label"] = f"{c.get('label', base)}·{cls.get('label', g)}"
            start = c.get("start")
            if start and any(x["clip"] == start and x.get("per_grip") for x in self.cfg["animation_sets"][animation_set]):
                out["start"] = f"{start}@{g}"   # a staff attack starts from the staff stance
        return out

    def sheet_layout(self, frames: int) -> tuple[int, int]:
        """Grid for a clip: the project default when it fits the frame count exactly,
        otherwise two rows (or one for <= 3 frames) wide enough for every frame."""
        cols, rows = self.gen["sheet_layout"]
        if cols * rows == frames:
            return cols, rows
        rows = 1 if frames <= 3 else 2
        return -(-frames // rows), rows

    def chroma_rgb(self) -> tuple[int, int, int]:
        h = self.gen["chroma_key"].lstrip("#")
        return tuple(int(h[i : i + 2], 16) for i in (0, 2, 4))

    def with_chroma(self, key: str | None) -> Project:
        """Use an asset or a saved job's key without changing the project default."""
        return replace(self, cfg={**self.cfg, "generation": {**self.gen, "chroma_key": key}}) if key and key != self.gen["chroma_key"] else self


def load_project(project_id: str) -> Project:
    root = PROJECTS_DIR / project_id
    f = root / "project.json"
    if not f.exists():
        raise FileNotFoundError(f"no project.json for project {project_id!r} at {f}")
    cfg = _merge(DEFAULTS, json.loads(f.read_text(encoding="utf-8")))
    return Project(id=project_id, root=root, cfg=cfg)


def list_projects() -> list[dict]:
    out = []
    for f in sorted(PROJECTS_DIR.glob("*/project.json")):
        cfg = json.loads(f.read_text(encoding="utf-8"))
        out.append({"id": f.parent.name, "name": cfg.get("name", f.parent.name), "description": cfg.get("description", "")})
    return out


def create_project(project_id: str, name: str, description: str = "") -> Project:
    root = PROJECTS_DIR / project_id
    if (root / "project.json").exists():
        raise FileExistsError(f"project {project_id!r} already exists")
    root.mkdir(parents=True)
    (root / "characters").mkdir()
    (root / "concept").mkdir()
    cfg = {"id": project_id, "name": name, "description": description, "schema_version": 1}
    (root / "project.json").write_text(json.dumps(cfg, indent=2, ensure_ascii=False), encoding="utf-8")
    return load_project(project_id)
