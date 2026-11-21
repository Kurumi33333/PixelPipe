"""Character creation, family stages and asset matrix setup."""
from __future__ import annotations

import json
import re

from . import agent
from .config import motion_directions
from .prompts import (
    CHROMA_NAMES,
    CREATURE_LIFE_STAGES,
    is_creature,
)
from .wb_roster import BIBLE_FIELDS

VARIANT_AGES = {"幼年", "年少", "少年", "青年", "成年", "老年"}
AGE_HEIGHT_PX = {"幼年": 48, "老年": 54}   # game height of the low-res humanoid by age; the adult keeps the class height (58). Not drawn: set at conversion (§341)
HUMAN_AGE_STAGES = ("幼年", "成年", "老年")   # every humanoid character has these by default (handbook §581); the adult is the root


class CastMixin:
    def sync_characters(self) -> list[dict]:
        """Load characters/<id>.json files of the project into the store."""
        for f in sorted(self.p.characters_dir.glob("*.json")):
            c = json.loads(f.read_text(encoding="utf-8"))
            self.upsert_character(c)
        return self.db.all("SELECT * FROM characters ORDER BY id")

    def upsert_character(self, c: dict) -> None:
        c = dict(c)
        family_id = c.pop("_family_id", None)
        variant_name = c.pop("_variant_name", None)
        reference_character_id = c.pop("_reference_character_id", None)
        reference_images = c.pop("_reference_images", None)
        self.p.cls(c["asset_class"])  # validate
        if self.db.one("SELECT id FROM characters WHERE id = ?", c["id"]):
            fields = {"name": c["name"], "asset_class": c["asset_class"], "bible": c, "template": c.get("template")}
            if family_id is not None:
                fields["family_id"] = family_id
            if variant_name is not None:
                fields["variant_name"] = variant_name
            if reference_character_id is not None:
                fields["reference_character_id"] = reference_character_id
            if reference_images:
                fields["reference_images"] = reference_images
            self.db.update("characters", c["id"], **fields)
        else:
            self.db.insert("characters", id=c["id"], name=c["name"], asset_class=c["asset_class"], bible=c, template=c.get("template"),
                           family_id=family_id or c["id"], variant_name=variant_name or "默认",
                           reference_character_id=reference_character_id, reference_images=reference_images or [])
        if c.get("template"):
            self._instantiate(c["id"])

    # --- asset templates & matrix (§21) ---------------------------------------------------
    def templates(self) -> dict:
        out = {}
        for tid, t in self.p.cfg.get("asset_templates", {}).items():
            out[tid] = {**t, "slots": self._slots(t["animation_set"])}
        return out

    def _slots(self, animation_set: str, grips: list[str] | tuple = ()) -> list[dict]:
        """One slot per (clip, direction). The first grip class owns the plain per-grip clips; every further one adds its own
        'clip@grip' cells (§165)."""
        clips = list(self.p.cfg["animation_sets"].get(animation_set, []))
        if grips:   # a plain per-grip clip the primary grip class switches off (null, e.g. no cast for one-hand melee, §171) has no cell
            off = {k for k, v in self.p.grip_classes[grips[0]].get("clips", {}).items() if v is None}
            clips = [c for c in clips if not (c.get("per_grip") and c["clip"] in off)]
        clips += [self.p.clip_def(animation_set, f"{k}@{g}") for g in grips[1:] for k in self.p.grip_clips(animation_set, g)]
        return [{"clip": c["clip"], "label": c.get("label", c["clip"]), "direction": d} for c in clips for d in motion_directions(c)]

    def _grips(self, ch: dict) -> list[str]:
        """The character's grip classes (§165), primary first; [] for a character without them (the plain clips only)."""
        return [g for g in (ch["bible"].get("grips") or []) if g in self.p.grip_classes]

    def _clip_def(self, spec: dict) -> dict:
        return self.p.clip_def(spec["animation_set"], spec["clip"], next(iter(self._grips(self.character(spec["character_id"]))), None))

    def _instantiate(self, cid: str) -> None:
        """Expand the character's template into one spec per (clip, direction) cell."""
        ch = self.character(cid)
        aset = ch["bible"].get("animation_set")
        have = {(s["clip"], s["direction"]) for s in self.db.all("SELECT clip, direction FROM specs WHERE character_id = ?", cid)}
        for slot in self._slots(aset, self._grips(ch)):
            if (slot["clip"], slot["direction"]) not in have:
                self.db.insert("specs", character_id=cid, animation_set=aset, clip=slot["clip"], direction=slot["direction"], from_template=1)

    def _write_character_file(self, cid: str) -> None:
        ch = self.character(cid)
        data = {**ch["bible"], "_family_id": ch.get("family_id") or cid, "_variant_name": ch.get("variant_name") or "默认",
                "_reference_character_id": ch.get("reference_character_id"), "_reference_images": ch.get("reference_images") or []}
        self._write_project_file(self.p.characters_dir / f"{cid}.json",
                                 json.dumps(data, indent=2, ensure_ascii=False).encode("utf-8"))

    def create_character(self, cid: str, name: str, template: str, idea: str = "") -> dict:
        import re

        if not self._current_file_batch():
            with self._roster_file_transaction():
                return self.create_character(cid, name, template, idea)
        if not re.fullmatch(r"[a-z0-9_]+", cid):
            raise ValueError("character id must be lowercase letters, digits or underscores")
        if self.db.one("SELECT id FROM characters WHERE id = ?", cid):
            raise ValueError(f"character {cid!r} already exists")
        t = self.p.cfg.get("asset_templates", {}).get(template)
        if not t:
            raise ValueError(f"unknown asset template {template!r}")
        bible = {"id": cid, "name": name, "template": template, "asset_class": t["asset_class"],
                 "animation_set": t["animation_set"], "idea": idea, "description": "", "key_features": [], "forbidden": []}
        self.upsert_character(bible)
        if is_creature(bible):
            self._ensure_creature_life_stages(cid)
        elif str(bible["asset_class"]).startswith("humanoid"):
            self._ensure_human_ages(cid)
        else:
            self._write_character_file(cid)
        return self.character_detail(cid)

    def _ensure_human_ages(self, cid: str) -> None:
        """A humanoid family always has 幼年 / 成年 / 老年. The character itself is the adult (the identity anchor); the other two
        are empty variants that cost nothing until used. A variant the user does not want is archived, and stays gone."""
        existing = {v["variant_name"] for v in self.db.all("SELECT variant_name FROM characters WHERE family_id = ?", cid)}
        if "成年" not in existing and "默认" in existing:
            self.db.update("characters", cid, variant_name="成年")
            existing.add("成年")
        self._write_character_file(cid)
        for stage in HUMAN_AGE_STAGES:
            if stage not in existing:
                self.create_character_variant(cid, stage)

    def _backfill_age_heights(self) -> None:
        """幼年 / 老年 variants of the low-res humanoid get their game height unless the user already set one."""
        for v in self.db.all("SELECT id, variant_name, asset_class, bible FROM characters WHERE asset_class = 'humanoid_lowres' AND variant_name IN ('幼年', '老年')"):
            h = AGE_HEIGHT_PX[v["variant_name"]]
            if not (v["bible"] or {}).get("height_px"):
                self.db.update("characters", v["id"], bible={**v["bible"], "height_px": h})
                self._write_character_file(v["id"])

    def _ensure_creature_life_stages(self, cid: str) -> None:
        stages = list(CREATURE_LIFE_STAGES)
        existing = {v["variant_name"] for v in self.db.all("SELECT variant_name FROM characters WHERE family_id = ?", cid)}
        if stages[0] not in existing:
            self.db.update("characters", cid, variant_name=stages[0])
            existing.add(stages[0])
            self._write_character_file(cid)
        for stage in stages:
            if stage not in existing:
                self.create_character_variant(cid, stage)

    def _creature_life_stage(self, ch: dict, variants: list[dict] | None = None) -> dict | None:
        stages = list(CREATURE_LIFE_STAGES)
        if not is_creature(ch) or ch["variant_name"] not in stages:
            return None
        if variants is None:
            variants = self.db.all("SELECT id, variant_name, sheet_id FROM characters WHERE family_id = ? AND archived = 0",
                                   ch.get("family_id") or ch["id"])
        by_stage = {v["variant_name"]: v for v in variants}
        index = stages.index(ch["variant_name"])
        previous = (by_stage.get(stages[index - 1]) or {"variant_name": stages[index - 1], "id": None, "sheet_id": None}) if index else None
        return {"previous": previous, "next": by_stage.get(stages[index + 1]) if index + 1 < len(stages) else None}

    def create_character_variant(self, cid: str, name: str) -> dict:
        """Create an independent production line under the same character family."""
        label = (name or "").strip()
        if not label or len(label) > 40:
            raise ValueError("变体名称不能为空，且不能超过 40 个字")
        base = self.character(cid)
        family_id = base.get("family_id") or cid
        if not re.fullmatch(r"[a-z0-9_]+", family_id):
            raise ValueError("角色 ID 格式不正确，无法创建变体")
        if self.db.one("SELECT id FROM characters WHERE family_id = ? AND variant_name = ?", family_id, label):
            raise ValueError(f"这个角色已经有「{label}」变体")

        index = 2
        variant_id = f"{family_id}_v{index}"
        while self.db.one("SELECT id FROM characters WHERE id = ?", variant_id):
            index += 1
            variant_id = f"{family_id}_v{index}"

        bible = {**base["bible"], "id": variant_id}
        if label in VARIANT_AGES:
            bible["look"] = {**(bible.get("look") or {})}
            bible["look"].pop("age", None)
        if label in AGE_HEIGHT_PX and base["asset_class"] == "humanoid_lowres":
            bible["height_px"] = AGE_HEIGHT_PX[label]
        growth_stage = is_creature(base) and label in CREATURE_LIFE_STAGES
        reference_images = [] if growth_stage else self._snapshot_character_references(cid, variant_id)
        self.db.insert("characters", id=variant_id, name=base["name"], asset_class=base["asset_class"], bible=bible,
                       template=base["template"], bible_status=base["bible_status"], family_id=family_id, variant_name=label,
                       reference_character_id=None if growth_stage else cid, reference_images=reference_images)
        self._instantiate(variant_id)
        self._write_character_file(variant_id)
        return self.character_detail(variant_id)

    def rename_character_variant(self, cid: str, name: str) -> dict:
        label = (name or "").strip()
        if not label or len(label) > 40:
            raise ValueError("变体名称不能为空，且不能超过 40 个字")
        ch = self.character(cid)
        if is_creature(ch) and ch["variant_name"] in CREATURE_LIFE_STAGES and label != ch["variant_name"]:
            raise ValueError("生物的成长阶段名称固定")
        family_id = ch.get("family_id") or cid
        duplicate = self.db.one("SELECT id FROM characters WHERE family_id = ? AND variant_name = ? AND id != ?", family_id, label, cid)
        if duplicate:
            raise ValueError(f"这个角色已经有「{label}」变体")
        fields = {"variant_name": label}
        if label in VARIANT_AGES:
            look = {**(ch["bible"].get("look") or {})}
            look.pop("age", None)
            fields["bible"] = {**ch["bible"], "look": look}
        self.db.update("characters", cid, **fields)
        self._write_character_file(cid)
        return self.character_detail(cid)

    def split_roster(self, text: str) -> list[dict]:
        """Agent splits a whole setting document into per-character proposals (nothing is created yet)."""
        import re

        if not text.strip():
            raise ValueError("the document is empty")
        templates = self.p.cfg.get("asset_templates", {})
        taken = {r["id"] for r in self.db.all("SELECT id FROM characters UNION SELECT id FROM roster")}
        out = []
        for c in agent.split_roster(self.p, text.strip(), templates, world=self._world()):
            base = re.sub(r"[^a-z0-9_]+", "_", (c.get("id") or "").lower()).strip("_") or f"char_{len(out) + 1}"
            cid, n = base, 2
            while cid in taken:
                cid, n = f"{base}_{n}", n + 1
            taken.add(cid)
            out.append({**c, "id": cid, "template": c["template"] if c.get("template") in templates else next(iter(templates))})
        return out

    def create_characters(self, items: list[dict], confirm: bool = False) -> dict:
        """Create roster entries as characters with their full design spec (draft unless `confirm`)."""
        created, errors = [], []
        for it in items:
            try:
                self.reserved(it["id"])  # only what the roster has reserved can be built
                self.create_character(it["id"], it["name"], it["template"], it.get("idea", ""))
                self.db.update("roster", it["id"], character_id=it["id"])
                self.update_bible(it["id"], {k: v for k, v in it.items() if k in BIBLE_FIELDS and k not in ("name", "idea")}, confirm)
                created.append(it["id"])
            except (ValueError, KeyError) as e:
                errors.append({"id": it.get("id"), "error": str(e)})
        return {"created": created, "errors": errors}

    def update_bible(self, cid: str, fields: dict, confirm: bool = False) -> dict:
        if not self._current_file_batch():
            with self._roster_file_transaction():
                return self.update_bible(cid, fields, confirm)
        ch = self.character(cid)
        bible = {**ch["bible"], **{k: v for k, v in fields.items() if k in BIBLE_FIELDS}}
        key = bible.get("chroma_key")
        if key is not None and (not isinstance(key, str) or key not in CHROMA_NAMES):
            raise ValueError("请选择可用的抠图背景色")
        bad = [g for g in bible.get("grips") or [] if g not in self.p.grip_classes]
        if bad:
            raise ValueError(f"unknown grip class {', '.join(bad)} (known: {', '.join(self.p.grip_classes)})")
        self.db.update("characters", cid, bible=bible, name=bible["name"],
                       bible_status="confirmed" if confirm else ch["bible_status"])
        self._write_character_file(cid)
        if "grips" in fields:   # a grip class added: its cells; one taken away keeps its drawn cells, only hidden (§165)
            self._instantiate(cid)
        return self.character_detail(cid)

    def character(self, cid: str) -> dict:
        c = self.db.one("SELECT * FROM characters WHERE id = ?", cid)
        if not c:
            raise KeyError(f"unknown character {cid!r}")
        return c
