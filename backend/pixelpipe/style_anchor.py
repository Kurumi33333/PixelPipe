"""The target-quality image attached to every design-sheet draw (handbook §339): a lineup of hand-pixeled characters.

It carries the craft (shading, proportions, expressiveness) that words alone do not; the prompt tells the model to copy
none of its characters. Replace the PNG to move the quality bar; delete it to draw without an anchor."""
from __future__ import annotations

from pathlib import Path

ANCHOR = Path(__file__).parent / "style_anchor" / "target_lineup.png"


def path() -> Path | None:
    return ANCHOR if ANCHOR.exists() else None
