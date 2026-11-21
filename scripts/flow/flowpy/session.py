"""Patchright session for Google Flow — a persistent Chrome profile of its own.

The profile lives under projects/<id>/local/ (git-ignored).  It is created empty and
signed in once with scripts/flow/login.py; after that every job reuses its cookies,
history and fingerprint (no re-warm per run).
"""
from __future__ import annotations

import os
from pathlib import Path

from patchright.async_api import async_playwright

REPO = Path(__file__).resolve().parents[3]
PROFILE = Path(os.environ.get("FLOW_PY_PROFILE", REPO / "projects" / "echo" / "local" / "flow-profile-py"))
CHROME = os.environ.get("CHROME_PATH", r"C:/Program Files/Google/Chrome/Application/chrome.exe")

# The selector set was written for this page size (wide windows move the prompt into a side chat).
VIEW = {"width": 756, "height": 801}


class FlowError(Exception):
    def __init__(self, code: str, msg: str):
        super().__init__(msg)
        self.code = code


class Session:
    def __init__(self, pw, ctx):
        self.pw = pw
        self.ctx = ctx

    async def page(self):
        return self.ctx.pages[0] if self.ctx.pages else await self.ctx.new_page()

    async def close(self) -> None:
        try:
            await self.ctx.close()
        except Exception:
            pass
        try:
            await self.pw.stop()
        except Exception:
            pass


async def launch(offscreen: bool = False, slow_mo: int = 0) -> Session:
    """Starts patchright's Chrome on our own persistent profile (real Chrome, headed, webdriver=false)."""
    PROFILE.mkdir(parents=True, exist_ok=True)
    pw = await async_playwright().start()
    args = [
        "--no-first-run",
        "--no-default-browser-check",
        f"--window-size={VIEW['width'] + 16},{VIEW['height'] + 90}",
        "--disable-blink-features=AutomationControlled",
        "--window-position=-2400,-2400" if offscreen else "--window-position=80,60",
    ]
    if offscreen:
        args += [
            "--disable-backgrounding-occluded-windows",
            "--disable-renderer-backgrounding",
            "--disable-background-timer-throttling",
        ]
    try:
        ctx = await pw.chromium.launch_persistent_context(
            str(PROFILE),
            channel="chrome",
            headless=False,
            chromium_sandbox=True,
            no_viewport=True,
            slow_mo=slow_mo,
            args=args,
        )
    except Exception:
        await pw.stop()
        raise
    return Session(pw, ctx)
