"""Playtest state, approved assets and publishing."""
from __future__ import annotations

import io
import json
from pathlib import Path

from PIL import Image

from . import spritenormals
from .config import REPO_ROOT, source_cell
from .wb_errors import CharacterLocked

NORMAL_STRENGTH = 1.5   # the sprite-normals tool's default bend (§404); a character can set its own
_NORMAL_CACHE: dict[tuple[str, int, float, bool], bytes] = {}


class PlaytestMixin:
    # --- playtest review (§176) ------------------------------------------------------------
    def _tuning_file(self, cid: str) -> Path:
        return self.p.approved_dir / cid / "tuning.json"

    def tuning(self, cid: str) -> dict:
        """Per-cell size and offset fixes made while playing the character: {"walk_w": {"scale": 1.08, "dx": 0, "dy": 0}}.
        Kept beside the approved cells, not inside them: re-approving a cell replaces its folder but not this file."""
        f = self._tuning_file(cid)
        return json.loads(f.read_text(encoding="utf-8")) if f.exists() else {}

    def _passed_file(self, cid: str) -> Path:
        return self.p.approved_dir / cid / "playtest_passed.json"

    def locked(self, cid: str) -> bool:
        """Acceptance locks edits even when first import is pending (§512): the playtest verdict file is the lock."""
        return self._passed_file(cid).is_file()

    def _assert_unlocked(self, cid: str) -> None:
        if self.locked(cid):
            raise CharacterLocked(f"{cid} 已验收，处于锁定状态：先在试玩页点「解锁」才能再调整")

    def publish_to_game(self, cid: str) -> dict:
        """Write the approved cells into the game's character folder (the same exporter as scripts/export_game_assets.py). Nothing is written
        when the game has no folder for this character yet (the first import is a deliberate step); Unity's own metadata is never touched."""
        dest = (REPO_ROOT / "game" / "Assets" / "Echo" / "Characters").resolve()
        if not (dest / cid).is_dir():
            return {"clips": 0, "written": 0, "note": "游戏里还没有这个角色，未落库（先做首次导入）"}
        character = json.loads((self.p.characters_dir / f"{cid}.json").read_text(encoding="utf-8"))
        files, clips = self.export_character_files(self.p, cid, character["asset_class"], self.tuning(cid), self.normal_strength(cid))
        if not clips:
            raise ValueError(f"{cid}: 没有可导出的已采用动作")
        exported = {name for name, _ in files}
        missing = [m.name[:-5] for m in (dest / cid).glob("*.png.meta") if f"{cid}/{m.name[:-5]}" not in exported]
        if missing:
            raise ValueError(f"{cid}: 游戏里已有的贴图无法重建 {missing}；检查法线工具与已采用动作")
        written = 0
        for relative, data in files:
            path = (dest / relative).resolve()
            if not path.is_relative_to(dest / cid):
                raise ValueError(f"export path escaped the character folder: {relative}")
            if path.is_file() and path.read_bytes() == data:
                continue
            tmp = path.with_name(path.name + ".tmp")
            tmp.write_bytes(data)
            tmp.replace(path)
            written += 1
        return {"clips": len(clips), "written": written, "note": ""}

    def set_playtest_passed(self, cid: str, passed: bool) -> dict:
        """Keep the write receipt with the manual verdict, including first-import notices."""
        self.character(cid)
        f = self._passed_file(cid)
        if not passed:
            f.unlink(missing_ok=True)
            return {"passed": False, "publish": None}
        f.parent.mkdir(parents=True, exist_ok=True)
        was_locked = f.is_file()
        if not was_locked:
            f.write_text('{"passed": true}', encoding="utf-8")  # prevent edits during export
        try:
            receipt = {"passed": True, "publish": self.publish_to_game(cid)}
            tmp = f.with_suffix(".json.tmp")
            tmp.write_text(json.dumps(receipt, ensure_ascii=False), encoding="utf-8")
            tmp.replace(f)
            return receipt
        except Exception:
            if not was_locked:
                f.unlink(missing_ok=True)
            raise

    def normal_strength(self, cid: str) -> float:
        """How strongly this character's baked normal map bends (§479): the workbench previews it and the export uses it."""
        f = self.p.approved_dir / cid / "normal_strength.json"
        return float(json.loads(f.read_text(encoding="utf-8")).get("strength", NORMAL_STRENGTH)) if f.exists() else NORMAL_STRENGTH

    def set_normal_strength(self, cid: str, strength: float | None) -> float:
        self._assert_unlocked(cid)
        self.character(cid)
        f = self.p.approved_dir / cid / "normal_strength.json"
        if strength is None:
            f.unlink(missing_ok=True)
            return NORMAL_STRENGTH
        if not 0.2 <= strength <= 4:
            raise ValueError("normal strength must be 0.2–4")
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(json.dumps({"strength": round(float(strength), 2)}), encoding="utf-8")
        return round(float(strength), 2)

    def approved_normal(self, cid: str, cell: str, n: str, strength: float | None = None) -> bytes:
        """The normal map of one approved frame, made on demand (not stored): the same tool and strength the export uses, so what
        the workbench shows is what the game gets. Cached by file time, so dragging the strength only re-makes what changed."""
        frame, mirrored = self.approved_frame(cid, cell, n)
        if not spritenormals.available():
            raise KeyError("the sprite-normals tool is not built (local/bin)")
        s = round(self.normal_strength(cid) if strength is None else float(strength), 2)
        key = (str(frame), frame.stat().st_mtime_ns, s, mirrored)
        hit = _NORMAL_CACHE.get(key)
        if hit is None:
            png = self.frame_png(frame, mirrored)
            with Image.open(io.BytesIO(png)) as im:
                size = im.size
            hit = spritenormals.normal_map(png, size, s)
            if len(_NORMAL_CACHE) > 400:
                _NORMAL_CACHE.clear()
            _NORMAL_CACHE[key] = hit
        return hit

    def set_tuning(self, cid: str, cells: dict) -> dict:
        self._assert_unlocked(cid)
        self.character(cid)
        t = self.tuning(cid)
        for k, v in cells.items():
            source = source_cell(k)
            if source != k:
                if source in cells:
                    continue
                v = {**v, "dx": -v.get("dx", 0)} if v is not None else None
                k = source
            if v is None or (abs(v.get("scale", 1) - 1) < 1e-6 and not v.get("dx") and not v.get("dy")):
                t.pop(k, None)   # back to the drawn size: nothing to remember
            else:
                t[k] = {"scale": round(float(v.get("scale", 1)), 4), "dx": int(v.get("dx", 0)), "dy": int(v.get("dy", 0))}
        f = self._tuning_file(cid)
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(json.dumps(t, indent=1, ensure_ascii=False), encoding="utf-8")
        return t

    def playtest(self, cid: str) -> dict:
        """What the playtest page needs: every approved motion cell of the character with its measured figure (height of the
        opaque part, and how far its feet are from the cell's bottom edge) and the fixes made so far."""
        self.character(cid)
        cells = []
        tuning = self.tuning(cid)
        for a, meta in self._motion_assets(self.p, cid):
            if not (a.parent / "frames").is_dir():
                continue
            mirrored = bool(meta.get("mirror_from"))
            hs, ws, feet, cx = [], [], [], []
            for f in sorted((a.parent / "frames").glob("*.png")):
                box = Image.open(f).convert("RGBA").getchannel("A").point(lambda v: 255 if v > 8 else 0).getbbox()
                if box:
                    w, h = Image.open(f).size
                    x0, x1 = (w - box[2], w - box[0]) if mirrored else (box[0], box[2])
                    hs.append(box[3] - box[1]); ws.append(x1 - x0); feet.append(h - box[3]); cx.append((x0 + x1) // 2 - w // 2)
            if not hs:
                continue
            med = lambda xs: sorted(xs)[len(xs) // 2]
            pb = meta["playback"]
            sw, sh, mdx = self._cell_body(meta)
            name = f"{meta['clip']}_{meta['direction']}" if mirrored else a.parent.name
            if mirrored:
                if fix := tuning.get(a.parent.name):
                    tuning[name] = {**fix, "dx": -fix.get("dx", 0)}
                else:
                    tuning.pop(name, None)
            cells.append({"name": name, "mirror_from": meta.get("mirror_from"), "sw": sw, "sh": sh, "dx": -mdx if mirrored else mdx, "rev": int((a.parent / "sheet.png").stat().st_mtime), "clip": meta["clip"], "direction": meta["direction"], "grip": meta["clip"].partition("@")[2] or None,
                          "frames": len(pb["order"]), "order": pb["order"], "ms": pb.get("durations_ms") or [pb["duration_ms"]] * len(pb["order"]),
                          "loop": pb["loop"], "cell": meta["cell"], "body_h": med(hs), "body_w": med(ws), "feet": med(feet), "cx": med(cx),
                          "fh": hs, "ff": feet, "fx": cx})   # per frame (by file number - 1): the join check compares the frames either side of a cut
        verdict = self._passed_file(cid)
        record = json.loads(verdict.read_text(encoding="utf-8")) if verdict.is_file() else {}
        return {"cells": cells, "tuning": tuning, "ppu": self.p.art["ppu"],
                "passed": self.locked(cid), "publish": record.get("publish")}

    def approved_frame(self, cid: str, cell: str, n: str) -> tuple[Path, bool]:
        base = (self.p.approved_dir / cid).resolve()
        source = source_cell(cell)
        target = (base / source / "frames" / n).resolve()
        if base not in target.parents or not target.is_file():
            raise KeyError(f"no such frame: {cell}/{n}")
        return target, source != cell

    @staticmethod
    def frame_png(frame: Path, mirrored: bool) -> bytes:
        if not mirrored:
            return frame.read_bytes()
        buf = io.BytesIO()
        with Image.open(frame) as image:
            image.transpose(Image.Transpose.FLIP_LEFT_RIGHT).save(buf, format="PNG")
        return buf.getvalue()
