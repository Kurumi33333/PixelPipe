"""Asset pack format and export."""
from __future__ import annotations

import io
import json
import re
import zipfile
from pathlib import Path

from PIL import Image

from . import spritenormals
from .config import DIRECTION_MIRRORS, Project, mirror_source
from .prompts import DEFAULT_RATIO
from .store import now

SPEC_CANVAS = (32, 48)   # the sprite canvas the design-sheet prompt asks for (prompts._pixel_grid)
MAX_COLORS = 14          # conversion ends with one shared palette of at most this many colours (imaging.finish.finish_frames)
PACK_README = (
    "1. 解压到 Unity 工程里，让每个角色目录落在 Assets 下：com.pixelpipe.importer 会读到这些片段。\n"
    "2. 每个 <片段>.pixelpipe.json 是该片段的导入清单：切片矩形、每帧时长、轴心、每米像素数，以及试玩时调好的缩放与偏移。\n"
    "3. 角色身高来自 game/Assets/Echo/character_heights.json：导出行数 = 身高（米）× 20，最少 16 行。\n"
)


def _head_ratio() -> float:
    """The cast's one head ratio, taken out of prompts.DEFAULT_RATIO ("3.5 头身"): never a second copy of the number."""
    m = re.match(r"[\d.]+", DEFAULT_RATIO)
    return float(m.group(0)) if m else 0.0


class ExportMixin:
    # --- what the pipeline fixes, quoted by the front-end's spec page (§435) ----------------------------------------
    def format_spec(self) -> dict:
        """The sizes and end-of-conversion rules every character shares right now: rows from a world height, one head ratio,
        the sprite canvas, the shared palette. Heights come from the game's own table (the export script's source), names from
        the store, and the numbers from the constants above: no second copy of any of them."""
        characters = []
        for h in self._height_rows():
            height = h.get("height")
            rows = max(self.MIN_ROWS, int(round(height * self.ROWS_PER_M))) if isinstance(height, (int, float)) else self.MIN_ROWS
            row = self.db.one("SELECT name FROM characters WHERE id = ?", h["id"])
            characters.append({"id": h["id"], "name": (row or {}).get("name") or h["id"], "height_m": height, "rows": rows})
        return {"rows_per_m": self.ROWS_PER_M, "min_rows": self.MIN_ROWS, "head_ratio": _head_ratio(), "canvas": list(SPEC_CANVAS),
                "max_colors": MAX_COLORS, "characters": characters}

    # --- export: one zip asset pack for the Unity importer ------------------------------------------------
    @staticmethod
    def _approved_meta(a: Path) -> dict | None:
        """The asset.json of one approved clip folder, or None when the folder holds some other format (a hand-curated
        spike asset, say): those are skipped, never fatal."""
        meta = json.loads(a.read_text(encoding="utf-8"))
        if not {"character", "clip", "direction"} <= meta.keys() or not (a.parent / "sheet.png").exists():
            return None
        return meta

    @staticmethod
    def _motion_assets(project: Project, cid: str):
        for asset in sorted((project.approved_dir / cid).glob("*/asset.json")):
            meta = ExportMixin._approved_meta(asset)
            if not meta or meta["clip"] == "view" or mirror_source(meta["direction"]):
                continue
            yield asset, meta
            for target, source in DIRECTION_MIRRORS.items():
                if meta["direction"] == source:
                    yield asset, {**meta, "direction": target, "mirror_from": source}

    @staticmethod
    def _clip_asset(project: Project, asset_class: str, a: Path, meta: dict, tuning: dict) -> tuple[str, bytes, dict] | None:
        """One approved clip as (clip name, sheet.png bytes, importer manifest): the one place that says what a clip is called
        and what its manifest holds (attack@staff -> attack_staff_s, §165). None for the four views: they are the references
        the motions are drawn from, not game assets."""
        if meta["clip"] == "view":
            return None
        sheet = Image.open(a.parent / "sheet.png")
        n = len(meta["playback"]["order"])
        cw, cell_h = sheet.width // n, sheet.height
        mirrored = bool(meta.get("mirror_from"))
        if mirrored:
            row = Image.new("RGBA", sheet.size)
            for i in range(n):
                frame = sheet.crop((i * cw, 0, (i + 1) * cw, cell_h)).transpose(Image.Transpose.FLIP_LEFT_RIGHT)
                row.paste(frame, (i * cw, 0))
            sheet = row
        clip = f"{meta['clip'].replace('@', '_')}_{meta['direction']}"
        cls = project.cls(asset_class)
        pivot = [0.5, 0.5] if cls.get("pivot") == "center" else [(cw // 2) / cw, 0.0]
        fix = tuning.get(a.parent.name, {})   # mirrored clips inherit the source's tuning
        if mirrored:
            pivot[0] = 1.0 - pivot[0]
        manifest = {
            "pixelpipe_version": 1, "character": meta["character"], "clip": clip, "texture": f"{clip}.png",
            "cell": [cw, cell_h], "ppu": project.art["ppu"], "pivot": pivot, "loop": meta["playback"]["loop"],
            "source": meta["asset_id"],
            "scale": fix.get("scale", 1.0), "offset": [(-1 if mirrored else 1) * fix.get("dx", 0), fix.get("dy", 0)],
            "frames": [{"name": f"{clip}_{i:02d}", "rect": [i * cw, 0, cw, cell_h],
                        "duration_ms": (list(meta["playback"].get("durations_ms") or [meta["playback"]["duration_ms"]] * n) + [meta["playback"]["duration_ms"]] * n)[i]}
                       for i in range(n)],
        }
        buf = io.BytesIO()
        sheet.save(buf, format="PNG")
        return clip, buf.getvalue(), manifest

    def _character_name(self, cid: str) -> str:
        row = self.db.one("SELECT name FROM characters WHERE id = ?", cid)
        return (row or {}).get("name") or cid

    @staticmethod
    def export_character_files(project: Project, cid: str, asset_class: str, tuning: dict, strength: float) -> tuple[list[tuple[str, bytes]], list[str]]:
        """The shared approved-asset export for web downloads and offline game rebuilds; no database or server required."""
        files: list[tuple[str, bytes]] = []
        clips = []
        for asset, meta in ExportMixin._motion_assets(project, cid):
            built = ExportMixin._clip_asset(project, asset_class, asset, meta, tuning)
            if not built:
                continue
            clip, png, manifest = built
            normal = spritenormals.normal_map(png, tuple(manifest["cell"]), strength) if spritenormals.available() else None
            if normal:
                normal = spritenormals.settle(normal, tuple(manifest["cell"]), spritenormals.settle_for(clip))   # idle loops: no frame-to-frame flicker
                manifest["normal"] = spritenormals.normal_name(clip)
                files.append((f"{cid}/{manifest['normal']}", normal))
            files += [(f"{cid}/{clip}.png", png), (f"{cid}/{clip}.pixelpipe.json", json.dumps(manifest, indent=2).encode())]
            clips.append(clip)
        return files, clips

    def export_pack(self, cid: str | None = None) -> tuple[str, bytes]:
        """Every approved clip (or only `cid`'s) as one zip the Unity importer reads: one folder per character with
        <clip>.png + <clip>.pixelpipe.json, plus pack.json (where each clip's height comes from) and README.txt. Built in
        memory: nothing is written outside the project, and nothing unapproved is ever in it. An archived character keeps its
        work but leaves the game's pack (§436 B): it is in neither the whole pack nor its own download."""
        archived = {r["id"] for r in self.db.all("SELECT id FROM characters WHERE archived = 1")}
        if cid:
            self.character(cid)   # unknown character -> 404
            characters = [] if cid in archived else [cid]   # archived -> the same 404 as "nothing approved"
        else:
            characters = sorted({a.parent.parent.name for a in self.p.approved_dir.glob("*/*/asset.json")} - archived)
        heights = {h["id"]: h.get("height") for h in self._height_rows()}
        files: list[tuple[str, bytes]] = []
        entries = []
        for c in characters:
            exported, clips = self.export_character_files(self.p, c, self.character(c)["asset_class"], self.tuning(c), self.normal_strength(c))
            files.extend(exported)
            if clips:
                entries.append({"id": c, "name": self._character_name(c), "height_m": heights.get(c), "clips": clips})
        if not entries:
            raise KeyError(f"{cid or self.p.id} has no approved clips to pack")
        pack = {"project": self.p.id, "exported_at": now(), "ppu": self.p.art["ppu"], "rows_per_m": self.ROWS_PER_M, "characters": entries}
        files += [("pack.json", json.dumps(pack, ensure_ascii=False, indent=2).encode()), ("README.txt", PACK_README.encode())]
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
            for name, data in files:
                z.writestr(name, data)
        return f"{self.p.id}-assets{'-' + cid if cid else ''}.zip", buf.getvalue()
