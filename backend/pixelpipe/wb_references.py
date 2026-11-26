"""Approved references and pose guides consumed by generation."""
from __future__ import annotations

import shutil
from pathlib import Path

from PIL import Image

from .config import Project, mirror_source
from .imaging.gates import identity_from_frames
from .prompts import VIEW_ORDER

_identity_cache: dict[str, tuple] = {}  # character -> ((anchor id, conv dir), identity from its frames)


class ReferenceMixin:
    def set_anchor(self, cid: str, candidate_id: int) -> dict:
        """The approved identity-anchor pick of this character (§21.2 ③)."""
        cand = self.candidate(candidate_id)
        spec = self.spec(cand["spec_id"])
        if spec["character_id"] != cid:
            raise ValueError("candidate belongs to another character")
        if cand["status"] != "approved":
            self.approve(candidate_id)
        self.db.update("characters", cid, anchor_candidate_id=candidate_id)
        self._anchor_ref(cid, rebuild=True)
        return self.character_detail(cid)

    # --- identity anchor: later draws attach it, conversion locks its palette, G7 compares against it ------------------
    def _anchor(self, cid: str) -> dict | None:
        aid = self.character(cid)["anchor_candidate_id"]
        cand = aid and self.db.one("SELECT * FROM candidates WHERE id = ?", aid)
        return cand if cand and cand.get("conv_dir") and Path(cand["conv_dir"], "frames").is_dir() else None

    def _identity(self, cid: str) -> dict | None:
        a = self._anchor(cid)
        if not a:
            return None
        key = (a["id"], a["conv_dir"])
        if _identity_cache.get(cid, (None,))[0] != key:
            _identity_cache[cid] = (key, identity_from_frames(self._frames(a)))
        return _identity_cache[cid][1]

    def _anchor_ref(self, cid: str, rebuild: bool = False) -> Path | None:
        """The anchor clip as a reference image: its frames side by side on the chroma background, scaled up 4x so the
        model sees the pixel clusters (the design sheet shows the character, this shows how it is drawn in pixels)."""
        a = self._anchor(cid)
        if not a:
            return None
        out = self.p.approved_dir / cid / "anchor_ref.png"
        if rebuild or not out.is_file():
            frames = self._frames(a)
            h, w = frames[0].shape[:2]
            img = Image.new("RGBA", (w * len(frames) + 8 * (len(frames) + 1), h + 16), (*self.p.chroma_rgb(), 255))
            for i, f in enumerate(frames):
                img.alpha_composite(Image.fromarray(f, "RGBA"), (8 + i * (w + 8), 8))
            out.parent.mkdir(parents=True, exist_ok=True)
            img.convert("RGB").resize((img.width * 4, img.height * 4), Image.NEAREST).save(out)
        return out

    def _row_guide(self, cd: dict, direction: str, r: int) -> Path | None:
        """One row of the pose-guide sheet (cut beside it), for a motion drawn row by row."""
        full = self._guide_for(cd, direction)
        if not full:
            return None
        rows = self.p.sheet_layout(cd["frames"])[1]
        out = full.with_name(f"{full.stem}_row{r}.png")
        if not out.is_file() or out.stat().st_mtime < full.stat().st_mtime:
            im = Image.open(full)
            h = im.height // rows
            im.crop((0, r * h, im.width, (r + 1) * h)).save(out)
        return out

    def _refs(self, spec: dict, no_guide: bool = False, row: int | None = None, project: Project | None = None) -> list[Path]:
        # Views and combat stances are redrawn from the design sheet; a motion gets only the approved view of its own direction (the sheet when the
        # template has no views) and the pose guide of the motion
        view = None if spec["clip_def"].get("view") or spec["clip_def"].get("pose_still") else self._view_ref(
            spec["character_id"], spec["direction"], spec["clip_def"].get("start", "view"), project)
        if not spec["clip_def"].get("pose_still") and spec["clip_def"].get("start", "view") != "view" and not view:
            raise ValueError("请先采用对应朝向和握法的战斗姿势")
        refs = [r for r in (view or self._sheet_ref(spec["character_id"]),) if r]
        if row is not None and spec["clip_def"].get("pose_guide") and not no_guide:
            refs.append(self._row_guide(spec["clip_def"], spec["direction"], row))
        elif spec["clip_def"].get("pose_guide") and not no_guide:   # the pose guide is always the last image (the prompt says so)
            from .imaging.poseguide import guide_path

            cols, rows = self.p.sheet_layout(spec["clip_def"]["frames"])
            refs.append(guide_path(self.p.root, spec["clip_def"]["pose_guide"], spec["direction"], tuple(self.p.gen["canvas"]), cols, rows,
                                   spec["clip_def"]["frames"]))
        return refs

    def pose_guide_file(self, spec_id: int) -> Path | None:
        """The pose-guide sheet a motion draw is given (its frame sequence), or None for a clip without one."""
        spec = self.spec(spec_id)
        return self._guide_for(spec["clip_def"], spec["direction"])

    def _guide_for(self, cd: dict, direction: str) -> Path | None:
        if not cd.get("pose_guide"):
            return None
        from .imaging.poseguide import guide_path

        cols, rows = self.p.sheet_layout(cd["frames"])
        return guide_path(self.p.root, cd["pose_guide"], direction, tuple(self.p.gen["canvas"]), cols, rows, cd["frames"])

    def _view_ref(self, cid: str, direction: str, clip: str = "view", project: Project | None = None) -> Path | None:
        """The approved still of one view (or of another single still, e.g. the battle stance, §156) as a reference image: enlarged 4x
        on the chroma background so the model sees the pixel blocks."""
        source = mirror_source(direction)
        row = self.db.one("SELECT c.conv_dir FROM candidates c JOIN specs s ON s.id = c.spec_id "
                          "WHERE s.character_id = ? AND s.clip = ? AND s.direction = ? AND c.status = 'approved'", cid, clip, source or direction)
        src = row and Path(row["conv_dir"], "frames", "01.png")
        if not src or not src.is_file():
            return None
        project = project or self.p
        suffix = "" if project is self.p else "_" + bytes(project.chroma_rgb()).hex()
        if source:
            suffix = f"_from_{source}{suffix}"
        out = self.p.approved_dir / cid / f"{clip}_{direction}_ref2{suffix}.png"
        if not out.is_file() or out.stat().st_mtime < src.stat().st_mtime:
            # the figure is cropped, centred on a 9:16 chroma canvas and enlarged by a whole number to ~70 % of the height: a small figure
            # gets redrawn by the video model, a big centred one is held (the size is pulled back after, §401)
            f = Image.open(src).convert("RGBA")
            if source:
                f = f.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
            box = f.getchannel("A").point(lambda a: 255 if a > 8 else 0).getbbox()
            f = f.crop(box) if box else f
            W, H = 576, 1024
            k = max(1, min(int(H * 0.70) // f.height, int(W * 0.80) // f.width))
            f = f.resize((f.width * k, f.height * k), Image.NEAREST)
            img = Image.new("RGBA", (W, H), (*project.chroma_rgb(), 255))
            img.alpha_composite(f, ((W - f.width) // 2, (H - f.height) // 2))
            out.parent.mkdir(parents=True, exist_ok=True)
            img.convert("RGB").save(out)
        return out

    def _source_character_references(self, cid: str, project: Project | None = None) -> list[dict]:
        """The selected design sheet and up to four adopted sprites used to preserve identity in a new variant."""
        ch = self.character(cid)
        refs: list[dict] = []
        selected = self.db.one("SELECT * FROM sheets WHERE id = ? AND character_id = ?", ch["sheet_id"], cid) if ch.get("sheet_id") else None
        if not selected or selected["character_id"] != cid or selected["status"] != "done" or not selected.get("raw_path"):
            selected = self.db.one(
                "SELECT * FROM sheets WHERE character_id = ? AND status = 'done' AND pick != 'rejected' "
                "ORDER BY CASE WHEN pick = 'approved' THEN 0 ELSE 1 END, id DESC LIMIT 1", cid)
        if selected and selected.get("raw_path"):
            approved = self.p.approved_dir / cid / "design_sheet.png"
            raw = Path(approved if selected["id"] == ch.get("sheet_id") and approved.is_file() and not approved.is_symlink()
                       else selected["raw_path"])
            image = self._inside(raw) if not raw.is_symlink() else None
            if image and image.is_file():
                refs.append({"path": image, "label": "原角色设计稿", "kind": "sheet", "sheet_id": selected["id"]})

        assets = self.db.all(
            "SELECT s.clip, s.direction FROM candidates c JOIN specs s ON s.id = c.spec_id "
            "WHERE s.character_id = ? AND c.status = 'approved' "
            "GROUP BY s.clip, s.direction "
            "ORDER BY CASE WHEN s.clip = 'view' THEN 0 WHEN s.clip IN ('idle', 'stance') THEN 1 ELSE 2 END, s.clip, s.direction", cid)
        directions: set[str] = set()
        asset_count = 0
        for asset in assets:
            if asset_count >= 4:
                break
            if asset["direction"] in directions or mirror_source(asset["direction"]):
                continue
            image = self._view_ref(cid, asset["direction"], asset["clip"], project)
            image = self._inside(image) if image and not image.is_symlink() else None
            if image and image.is_file():
                refs.append({"path": image, "label": f"已采用资产 · {asset['clip']} {asset['direction']}",
                             "kind": "asset", "clip": asset["clip"], "direction": asset["direction"]})
                directions.add(asset["direction"])
                asset_count += 1
        return refs

    def _snapshot_character_references(self, source_cid: str, variant_cid: str) -> list[dict]:
        """Copy the source images into this variant so later changes to the source cannot alter its references."""
        sources = self._source_character_references(source_cid)
        if not sources:
            return []
        folder = self.p.runs_dir / f"variant_refs_{variant_cid}"
        if folder.is_symlink() or self._inside(folder) is None or folder.exists():
            raise ValueError("无法安全保存角色变体的参考图")
        folder.mkdir(parents=True)
        root = self.p.root.resolve()
        records = []
        try:
            for i, source in enumerate(sources, 1):
                image = folder / f"{i:02d}.png"
                shutil.copy2(source["path"], image)
                record = {k: v for k, v in source.items() if k != "path"}
                record["path"] = image.resolve().relative_to(root).as_posix()
                records.append(record)
        except Exception:
            shutil.rmtree(folder, ignore_errors=True)
            raise
        return records

    def _character_reference_images(self, cid: str, records: list[dict] | None = None) -> list[dict]:
        """List active references, or resolve the snapshots already selected by a queued draw."""
        ch = self.character(cid)
        if records is None and (life := self._creature_life_stage(ch)):
            previous = life["previous"]
            if not previous or not previous["sheet_id"]:
                return []
            sheet = self.sheet(previous["sheet_id"])
            path = self._inside(sheet["raw_path"])
            if not path or not path.is_file() or sheet["status"] != "done" or sheet["pick"] != "approved":
                return []
            label = previous["variant_name"]
            refs = [{"path": path, "label": f"已采用的{label}设计稿", "kind": "stage_sheet", "required": True, "index": 0}]
            for ref in self._source_character_references(previous["id"], self._draw_project(ch)):
                if ref["kind"] == "asset" and ref["direction"] in VIEW_ORDER:
                    refs.append({**ref, "label": f"{label} · {ref['clip']} {ref['direction']}", "kind": "stage_asset",
                                 "index": 1 + VIEW_ORDER.index(ref["direction"])})
            return refs
        stored = records if records is not None else ch.get("reference_images") or []
        if records is None and not stored and ch.get("reference_character_id") is None:
            source_cid = ch.get("family_id") or cid
            if source_cid != cid:
                return [{**ref, "index": index} for index, ref in enumerate(self._source_character_references(source_cid))]
        folder = self.p.runs_dir / f"variant_refs_{cid}"
        expected = folder.resolve()
        out = []
        source_cid = ch.get("reference_character_id") or ch.get("family_id")
        # Keep the original index so a removed sheet never shifts another picture into a saved selection.
        for index, item in enumerate(stored):
            live_stage_ref = records is not None and item.get("kind") in ("stage_sheet", "stage_asset")
            if records is None and item.get("kind") == "sheet":
                source = self.db.one("SELECT id FROM sheets WHERE id = ? AND character_id = ? AND status = 'done' AND pick != 'rejected'",
                                     item.get("sheet_id"), source_cid)
                if not source:
                    continue
            raw = Path(item.get("path") or "")
            raw = raw if raw.is_absolute() else self.p.root / raw
            image = self._inside(raw) if not raw.is_symlink() else None
            if image and image.is_file() and (live_stage_ref or (not folder.is_symlink() and image.parent == expected)):
                out.append({**item, "index": index, "path": image})
            elif live_stage_ref and item.get("required"):
                raise ValueError("上一阶段的设计稿已移除，请重新定稿后再生成")
        return out

    def _snapshot_legacy_variant_references(self, cid: str, indices: list[int] | None) -> None:
        """Save a legacy variant's family source when it first uses it, so queued draws stay independent."""
        if not indices:
            return
        ch = self.character(cid)
        if self._creature_life_stage(ch):
            return
        source_cid = ch.get("family_id") or cid
        if source_cid == cid or ch.get("reference_character_id") is not None or ch.get("reference_images"):
            return
        refs = self._source_character_references(source_cid)
        if any(index < 0 or index >= len(refs) for index in indices):
            raise ValueError("unknown design-sheet reference image")
        records = self._snapshot_character_references(source_cid, cid)
        if records:
            self.db.update("characters", cid, reference_character_id=source_cid, reference_images=records)

    def sheet_reference_image(self, cid: str, index: int) -> Path:
        for ref in self._character_reference_images(cid):
            if ref["index"] == index:
                return ref["path"]
        raise KeyError("unknown design-sheet reference image")

    def _selected_character_reference_images(self, cid: str, indices: list[int] | None) -> list[dict]:
        """Return only the reference snapshots the user selected for this draw; an empty selection means text only."""
        refs = self._character_reference_images(cid)
        life = self._creature_life_stage(self.character(cid))
        if life and life["previous"] and not any(ref.get("required") for ref in refs):
            raise ValueError(f"先采用{life['previous']['variant_name']}的设计稿")
        selected = set(indices or [])
        if selected - {ref["index"] for ref in refs}:
            raise ValueError("参考图已移除，请刷新后重新选择")
        return [{**ref, "path": ref["path"].resolve().relative_to(self.p.root.resolve()).as_posix()}
                for ref in refs if ref.get("required") or ref["index"] in selected]

    def _sheet_ref(self, cid: str) -> Path | None:
        sid = self.character(cid)["sheet_id"]
        raw = sid and self.sheet(sid)["raw_path"]
        return Path(raw) if raw and Path(raw).is_file() else None

    def _view_cut_ref(self, cand: dict, project: Project) -> Path | None:
        src = Path(cand["conv_dir"] or "", "frames", "01.png")
        if not src.is_file():
            return None
        out = Path(cand["raw_path"]).with_name(f"ref_{cand['id']}_{bytes(project.chroma_rgb()).hex()}.png")
        f = Image.open(src).convert("RGBA")
        img = Image.new("RGBA", (f.width + 16, f.height + 16), (*project.chroma_rgb(), 255))
        img.alpha_composite(f, (8, 8))
        img = img.resize((img.width * 4, img.height * 4), Image.NEAREST)
        img.save(out)
        return out

    @staticmethod
    def _pose_steps(cdef: dict) -> list[str] | None:
        # the per-frame wording and G9's expected signals describe a walk cycle; other motions only get the guide image
        if not str(cdef.get("pose_guide") or "").startswith("walk") or cdef["frames"] != 8 or str(cdef["pose_guide"]).endswith("_render"):
            return None   # a render guide shows the poses itself; no per-frame wording
        from .imaging.poseguide import pose_text

        name = str(cdef["pose_guide"])
        return pose_text(8, legs_only=name.endswith("_legs"), swing=name.endswith(("_limbs", "_body")))

    @staticmethod
    def _pose_expected(cdef: dict, direction: str):
        if not str(cdef.get("pose_guide") or "").startswith("walk"):
            return None
        from .imaging.poseguide import expected_signals

        return direction, expected_signals(direction, cdef["frames"])
