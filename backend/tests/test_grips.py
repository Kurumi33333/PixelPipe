"""Grip classes (§165): 'clip@grip' cells resolve to the base clip with the class's overrides."""
import json

import pytest

from conftest import REPO
from pixelpipe.config import DEFAULTS, Project, _merge
from pixelpipe.prompts import _clip


def load_project(pid: str) -> Project:   # the real echo set: the grip classes are project data
    root = REPO / "projects" / pid
    return Project(id=pid, root=root, cfg=_merge(DEFAULTS, json.loads((root / "project.json").read_text(encoding="utf-8"))))


def test_grip_clip_resolves():
    p = load_project("echo")
    d = p.clip_def("humanoid_main", "attack@bare")
    assert d["base"] == "attack" and d["grip"] == "bare"
    assert d["pose_guide"] == "attack_bare_render" and d["start"] == "stance@bare"   # §217: guides are render-based now
    assert "·" in d["label"]
    # a plain name is the primary grip: same overrides, same start and label as before grip classes
    cast = p.clip_def("humanoid_main", "cast", "staff")
    assert cast["start"] == "stance" and "staff" in cast["prompt"]
    # the grip line reaches the prompt
    en, zh, _ = _clip(p.clip_def("humanoid_main", "stance@staff"))
    assert "staff" in en and "法杖" in zh


def test_unknown_grip_or_clip():
    p = load_project("echo")
    with pytest.raises(KeyError):
        p.clip_def("humanoid_main", "attack@spear")
    with pytest.raises(KeyError):
        p.clip_def("humanoid_main", "walk@bare")   # walk is the same for every grip


def test_melee_grip_has_no_spellcasting():
    """A one-hand melee grip does not cast: its cast and charge are null in project.json, so it gets no such cells (§171)."""
    p = load_project("echo")
    onehand = set(p.grip_clips("humanoid_main", "onehand"))
    assert {"stance", "battle_idle", "attack"} <= onehand and "cast" not in onehand
    assert "cast" in set(p.grip_clips("humanoid_main", "staff")) and "charge" not in set(p.grip_clips("humanoid_main", "staff"))
    with pytest.raises(KeyError):
        p.clip_def("humanoid_main", "cast@onehand")
