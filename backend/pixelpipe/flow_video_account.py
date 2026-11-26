"""Local account preference for new Flow video jobs."""
from __future__ import annotations

import json
import os
import re
import tempfile
from collections.abc import Mapping
from pathlib import Path

from .config import REPO_ROOT

LOCAL = REPO_ROOT / "projects" / "echo" / "local"
SETTINGS = LOCAL / "flow-video-account.json"
PROJECT_ID = r"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}"
PRIMARY = {"active": "primary", "account": None, "project": None}


def get() -> dict:
    try:
        saved = json.loads(SETTINGS.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        saved = {}
    if isinstance(saved, dict) and saved.get("active") == "browser" and valid_selection(saved):
        return saved
    return PRIMARY.copy()


def valid_selection(selection: Mapping) -> bool:
    account, project = selection.get("account"), selection.get("project")
    return (isinstance(account, str) and re.fullmatch(r"[0-9]+", account) is not None
            and isinstance(project, str) and re.fullmatch(PROJECT_ID, project) is not None)


def save(selection: dict | None = None) -> dict:
    if selection is not None and not valid_selection(selection):
        raise ValueError("没有找到刚才选中的 Flow 项目，请在切换账号后打开项目，再关闭切换账号标签页。")
    data = PRIMARY.copy() if selection is None else {"active": "browser", "account": selection["account"], "project": selection["project"]}
    SETTINGS.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=SETTINGS.parent) as directory:
        temp = Path(directory) / SETTINGS.name
        temp.write_text(json.dumps(data), encoding="utf-8")
        os.replace(temp, SETTINGS)
    return data


def balance_key(settings: dict | None) -> str:
    return f"browser:{settings['account']}" if settings and settings.get("active") == "browser" else "primary"
