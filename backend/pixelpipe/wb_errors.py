"""Conflicts reported by workbench operations."""
from __future__ import annotations


class CharacterBusy(RuntimeError):
    """A character has active or queued image work and cannot be reset yet."""


class CharacterLocked(CharacterBusy):
    """The character's playtest was accepted and published to the game: its approved cells are locked until someone unlocks it by hand (§512)."""
