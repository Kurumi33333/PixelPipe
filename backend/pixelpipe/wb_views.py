"""Four-view slicing, shared look, adoption and scale references."""
from __future__ import annotations

import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image

from .config import Project, mirror_source
from .imaging.convert import shared_look
from .imaging.sheetcheck import split_views


def _look_id(look: dict) -> str:
    identity = [look["palette"], round(look["height"], 1)]
    if look.get("native_grid"):
        identity.append("native_grid")
    if look.get("square_x"):
        identity.append("square_x")
    return hashlib.md5(json.dumps(identity).encode()).hexdigest()[:10]


class ViewMixin:
    def _view_specs(self, cid: str, clip: str = "view") -> dict[str, dict]:
        return {s["direction"]: s for s in self.db.all("SELECT * FROM specs WHERE character_id = ? AND clip = ?", cid, clip)
                if not mirror_source(s["direction"])}

    def _add_view_set(self, gen_id: int, cid: str, raw: Path, out: Path, project: Project, order: list[str], *,
                      only_views: list[str] | None = None, clip: str = "view") -> list[int]:
        specs = self._view_specs(cid, clip)
        out.mkdir(parents=True, exist_ok=True)
        ids = []
        cuts = [(d, img) for d, img in zip(order, split_views(Image.open(raw), project.chroma_rgb(), len(order))) if d in specs]
        for d, img in cuts:   # save the row before conversion so the views share one palette and height
            img.save(out / f"view_{d}.png")
        for d, _ in cuts:
            if only_views is not None and d not in only_views:
                continue
            ids.append(self._add_candidate(gen_id, specs[d]["id"], out / f"view_{d}.png"))
        return ids

    def view_sets(self, cid: str) -> list[dict]:
        """The drawn four-view rows of the character, newest first: each with its cut per direction."""
        specs = {s["id"]: s["direction"] for s in self._view_specs(cid).values()}
        if not specs:
            return []
        rows = self.db.all(f"SELECT c.*, g.engine AS engine FROM candidates c JOIN generations g ON g.id = c.generation_id "
                           f"WHERE c.spec_id IN ({','.join('?' * len(specs))}) ORDER BY c.id", *specs)
        sets: dict[str, dict] = {}
        cache: dict = {}
        for r in rows:
            r["origin"] = self._gen_origin(r["generation_id"], cache)   # one draw: the same origin on its four cuts
            key = str(Path(r["raw_path"]).parent)
            lone = r["origin"].get("edit_change") == "game camera"   # an old one-direction game-camera draw: a row with one cut, not an edit branch
            st = sets.setdefault(key, {"key": key, "generation_id": r["generation_id"], "engine": r["engine"], "created_at": r["created_at"],
                                       "edit_change": None if lone else r["origin"].get("edit_change"), "edit_of": None if lone else r["origin"].get("edit_of"), "views": {}})
            st["views"][specs[r["spec_id"]]] = r
        return sorted(sets.values(), key=lambda s: -min(v["id"] for v in s["views"].values()))

    def approve_view_set(self, candidate_id: int) -> dict:
        """Adopt a whole drawn row: every view cut of it goes into its cell (the reviewer has looked at them, gates do not block)."""
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        self._assert_source_direction(spec)
        cid = spec["character_id"]
        folder = str(Path(cand["raw_path"]).parent)
        for s in self.view_sets(cid):
            if s["key"] == folder:
                for v in s["views"].values():
                    if v["status"] not in ("approved", "error"):
                        self.approve(v["id"], force=True, row=True)
                break
        return self.character_detail(cid)

    def _view_grid_flags(self, ch: dict) -> tuple[bool, bool, float | None]:
        cls_ = self.p.cls(ch["asset_class"])
        bible = ch.get("bible") or {}
        if "native_view_grid" in bible:
            native = bool(bible["native_view_grid"])
        elif bible.get("height_px"):
            native = False
        else:
            native = bool(cls_.get("native_view_grid"))
        square_x = bool(bible["square_x_grid"]) if "square_x_grid" in bible else bool(cls_.get("square_x_grid"))
        min_nh = float(cls_["min_native_height"]) if cls_.get("min_native_height") else None
        return native, square_x, min_nh

    def _view_look(self, cand: dict) -> dict:
        """The palette and height all the still views of one character share (`look.json` beside a drawn row). A row is judged
        together; a one-picture edit inherits the look of the picture it was drawn from, so an edit never changes the colours."""
        folder = Path(cand["raw_path"]).parent
        f = folder / "look.json"
        ch = self.character(self.spec(cand["spec_id"])["character_id"])
        native, square_x, min_nh = self._view_grid_flags(ch)
        cached = json.loads(f.read_text(encoding="utf-8")) if f.is_file() else None
        if cached is not None and bool(cached.get("native_grid")) == native and bool(cached.get("square_x")) == square_x:
            return cached
        src = (self._gen_origin(cand["generation_id"], {}) or {}).get("edit_of")
        if src:
            look = self._view_look(self.candidate(src))
        else:
            cuts = sorted(folder.glob("view_?.png")) or [Path(cand["raw_path"])]
            target = None if native else self._view_target(cand)
            gen = self.db.one("SELECT meta FROM generations WHERE id = ?", cand["generation_id"]) or {}
            project = self.p.with_chroma((gen.get("meta") or {}).get("chroma_key"))
            cls_ = self.p.cls(ch["asset_class"])
            colors = cls_.get("palette_colors") or self.p.art["palette_colors"]
            look = shared_look([Image.open(p) for p in cuts], project.chroma_rgb(), colors, scale_to=target,
                               min_block=cls_.get("min_block_px"), max_block=cls_.get("max_block_px"),
                               min_cell=tuple(cls_.get("cell") or (0, 0)) if native else None,
                               square_x=square_x, min_native_height=min_nh)
            if native:
                look["native_grid"] = True
                if cached is not None:
                    look["palette"] = cached["palette"]
            if square_x:
                look["square_x"] = True
            if target:
                look["regrid"] = True   # the conversion re-grids the drawing to this height (§341)
        f.write_text(json.dumps(look), encoding="utf-8")
        return look

    def _view_target(self, cand: dict) -> float | None:
        """Game height (px) the four views of a character are re-gridded to (§341): the middle of its asset class's
        `native_height_px` band, whatever block size the picture was drawn at. None when the class has no band."""
        spec = self.spec(cand["spec_id"])
        ch = self.character(spec["character_id"])
        cls = self.p.cls(ch["asset_class"])
        fixed = (ch.get("bible") or {}).get("height_px") or cls.get("height_px")   # a fixed game height: the character's own, else the class's (a knight stands taller than a child)
        if fixed:
            return float(fixed)
        band = cls.get("native_height_px")
        return float(sum(band) / 2) if band else None

    def _adopted_look(self, cid: str, besides_spec: int | None = None) -> dict | None:
        """The look of the character's adopted views (the lowest-numbered one speaks for all: they were adopted as a row)."""
        rows = self.db.all("SELECT c.*, s.direction AS view_direction FROM candidates c JOIN specs s ON s.id = c.spec_id "
                          "WHERE s.character_id = ? AND s.clip = 'view' AND c.status = 'approved' AND s.id != ? ORDER BY c.id", cid, besides_spec or -1)
        row = next((r for r in rows if not mirror_source(r["view_direction"])), None)
        if not row:
            return None
        applied = Path(row["conv_dir"] or "", "look.json")   # what that picture was actually converted with (it may differ from its row's own)
        return json.loads(applied.read_text(encoding="utf-8")) if applied.is_file() else self._view_look(row)

    def character_palette(self, cid: str) -> list | None:
        """The one palette of a character: that of its adopted views, so the motions snap to it."""
        look = self._adopted_look(cid)
        return look["palette"] if look else None

    def _view_height(self, character_id: str, direction: str) -> float | None:
        """Native height of the character's adopted view (§74, §77): every motion is scaled to it, so the prompt never has to ask for
        a size. The view of the same direction, else the median of the adopted ones."""
        rows = self.db.all("SELECT s.direction, c.report FROM candidates c JOIN specs s ON s.id = c.spec_id "
                           "WHERE s.character_id = ? AND s.clip = 'view' AND c.status = 'approved'", character_id)
        hs = {r["direction"]: r["report"]["conversion"]["native_sizes"][0][1] for r in rows
              if not mirror_source(r["direction"]) and r["report"] and r["report"].get("conversion", {}).get("native_sizes")}
        direction = mirror_source(direction) or direction
        return float(hs[direction]) if direction in hs else (float(np.median(list(hs.values()))) if hs else None)

    def _pose_height(self, character_id: str, spec: dict, exclude_cid: int) -> float | None:
        """Height a pose still (a battle stance) is drawn back to: the adopted stances of the same clip in the other directions,
        else the adopted views. A still the model drew too big or small is resampled to it, like a video is."""
        rows = self.db.all("SELECT c.report FROM candidates c JOIN specs s ON s.id = c.spec_id "
                           "WHERE s.character_id = ? AND s.clip = ? AND c.status = 'approved' AND c.id != ?", character_id, spec["clip"], exclude_cid)
        hs = [r["report"]["conversion"]["native_sizes"][0][1] for r in rows if r["report"] and r["report"].get("conversion", {}).get("native_sizes")]
        return float(np.median(hs)) if hs else self._view_height(character_id, spec["direction"])

    def _start_height(self, character_id: str, spec: dict) -> float | None:
        """Native height of the adopted picture this clip starts from (a battle stance is lower than the standing view): the size the clip should keep."""
        start = spec["clip_def"].get("start")
        if not start or start == spec["clip"]:
            return None
        r = self.db.one("SELECT c.report FROM candidates c JOIN specs s ON s.id = c.spec_id WHERE s.character_id = ? AND s.clip = ? AND s.direction = ? "
                        "AND c.status = 'approved'", character_id, start, spec["direction"])
        ns = ((r or {}).get("report") or {}).get("conversion", {}).get("native_sizes")
        return float(ns[0][1]) if ns else None

    def _own_height(self, character_id: str, exclude_cid: int) -> float | None:
        """Median native height of the character's approved clips: the size every new draw of it should match."""
        rows = self.db.all("SELECT c.id, c.report FROM candidates c JOIN specs s ON s.id = c.spec_id "
                           "WHERE s.character_id = ? AND c.status = 'approved' AND c.id != ?", character_id, exclude_cid)
        hs = [r["report"]["gates"]["G6_size"]["native_height"] for r in rows
              if r["report"] and "G6_size" in r["report"].get("gates", {}) and "native_height" in r["report"]["gates"]["G6_size"]]
        return float(np.median(hs)) if len(hs) >= 2 else None
