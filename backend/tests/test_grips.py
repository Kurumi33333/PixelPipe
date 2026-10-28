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
    assert d["pose_guide"] == "attack_bare" and d["start"] == "stance@bare"
    assert "·" in d["label"]
    # a plain name is the primary grip: same overrides, same start and label as before grip classes
    cast = p.clip_def("humanoid_main", "cast", "onehand")
    assert cast["start"] == "stance" and "off hand" in cast["prompt"]
    assert p.clip_def("humanoid_main", "cast").get("grip") is None
    # the grip line reaches the prompt
    en, zh, _ = _clip(p.clip_def("humanoid_main", "stance@staff"))
    assert "staff" in en and "法杖" in zh


def test_unknown_grip_or_clip():
    p = load_project("echo")
    with pytest.raises(KeyError):
        p.clip_def("humanoid_main", "attack@spear")
    with pytest.raises(KeyError):
        p.clip_def("humanoid_main", "walk@bare")   # walk is the same for every grip
