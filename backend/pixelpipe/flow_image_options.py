"""Selection saved with a Flow image job and auto-maintained model catalog."""
from __future__ import annotations

import json
import re
from collections.abc import Sequence
from datetime import datetime, timezone
from pathlib import Path
from typing import Literal

from pydantic import BaseModel, field_validator

from .config import REPO_ROOT

DEFAULT_IMAGE_MODEL = "Nano Banana 3"
FALLBACK_IMAGE_MODELS: tuple[dict[str, object], ...] = (
    {"name": "Nano Banana 3", "thinking": True},
    {"name": "Nano Banana 2.1", "thinking": True},
    {"name": "Nano Banana 2 Lite", "thinking": False},
)
CATALOG_PATH = REPO_ROOT / "projects" / "echo" / "local" / "flow-image-catalog.json"


class FlowImageOptions(BaseModel):
    model: str = DEFAULT_IMAGE_MODEL
    resolution: Literal["1K", "2K"] = "1K"
    thinking: Literal["低", "中", "高"] = "高"
    agent: bool = False

    @field_validator("model")
    @classmethod
    def _strip_model(cls, value: str) -> str:
        cleaned = value.strip()
        if not cleaned:
            raise ValueError("model must not be blank")
        return cleaned


class FlowImageModelInfo(BaseModel):
    name: str
    thinking: bool | None = None


class FlowImageCatalog(BaseModel):
    models: list[FlowImageModelInfo]
    default_model: str
    updated_at: str | None = None
    source: Literal["live", "fallback"] = "fallback"


def _model_rank(name: str) -> tuple[int, tuple[int, ...], str]:
    lower = name.lower()
    is_not_lite = 0 if "lite" in lower else 1
    nums = tuple(int(part) for part in re.findall(r"\d+", name))
    return (is_not_lite, nums, lower)


def pick_default_model(names: Sequence[str], preferred: str | None = None) -> str:
    cleaned = [n.strip() for n in names if n and n.strip()]
    if not cleaned:
        return DEFAULT_IMAGE_MODEL
    ranked = sorted(cleaned, key=_model_rank, reverse=True)
    if ranked:
        return ranked[0]
    if preferred and preferred in cleaned:
        return preferred
    return cleaned[0]


def _fallback_catalog() -> FlowImageCatalog:
    models = [FlowImageModelInfo(**item) for item in FALLBACK_IMAGE_MODELS]
    return FlowImageCatalog(
        models=models,
        default_model=pick_default_model([m.name for m in models], preferred=DEFAULT_IMAGE_MODEL),
        updated_at=None,
        source="fallback",
    )


def load_catalog(path: Path | None = None) -> FlowImageCatalog:
    target = path or CATALOG_PATH
    try:
        data = json.loads(target.read_text(encoding="utf-8"))
        catalog = FlowImageCatalog.model_validate(data)
        if catalog.models:
            return catalog
    except (OSError, ValueError):
        pass
    return _fallback_catalog()


def save_catalog(
    models: Sequence[FlowImageModelInfo | dict | str],
    *,
    current_model: str | None = None,
    path: Path | None = None,
) -> FlowImageCatalog:
    target = path or CATALOG_PATH
    prior = {m.name: m.thinking for m in load_catalog(target).models}
    deduped: list[FlowImageModelInfo] = []
    seen: set[str] = set()
    for item in models:
        if isinstance(item, str):
            name = item.strip()
            thinking = None
        elif isinstance(item, FlowImageModelInfo):
            name = item.name.strip()
            thinking = item.thinking
        else:
            name = str(item.get("name", "")).strip()
            thinking = item.get("thinking")
        if not name or name in seen:
            continue
        seen.add(name)
        if thinking is None:
            thinking = prior.get(name)
        deduped.append(FlowImageModelInfo(name=name, thinking=thinking))

    if not deduped:
        return _fallback_catalog()

    catalog = FlowImageCatalog(
        models=deduped,
        default_model=pick_default_model([m.name for m in deduped], preferred=current_model),
        updated_at=datetime.now(timezone.utc).isoformat(timespec="seconds"),
        source="live",
    )
    target.parent.mkdir(parents=True, exist_ok=True)
    tmp = target.with_suffix(".tmp")
    tmp.write_text(catalog.model_dump_json(indent=2), encoding="utf-8")
    tmp.replace(target)
    return catalog
