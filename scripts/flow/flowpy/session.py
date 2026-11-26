"""Patchright session for Google Flow — a persistent Chrome profile of its own.

The profile lives under projects/<id>/local/ (git-ignored).  It is created empty and
signed in once with scripts/flow/login.py; after that every job reuses its cookies,
history and fingerprint (no re-warm per run).
"""
from __future__ import annotations

import asyncio
import json
import os
import socket
import subprocess
import urllib.error
import urllib.request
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
            await self.pw.stop()
        except Exception:
            pass


async def launch(offscreen: bool = False, slow_mo: int = 0) -> Session:
    """Attach to the existing Flow browser or start a separate persistent Chrome."""
    PROFILE.mkdir(parents=True, exist_ok=True)
    state = PROFILE / "pixelpipe-browser.json"

    def endpoint(port: int) -> dict:
        with urllib.request.urlopen(f"http://127.0.0.1:{port}/json/version", timeout=1) as response:
            return json.load(response)

    port = None
    try:
        saved = json.loads(state.read_text(encoding="utf-8"))
        candidate = int(saved["port"])
        if endpoint(candidate).get("webSocketDebuggerUrl") == saved["websocket"]:
            port = candidate
    except (OSError, ValueError, KeyError, urllib.error.URLError):
        pass

    if port is None:
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        await asyncio.to_thread(subprocess.Popen,
            [CHROME, f"--user-data-dir={PROFILE}", f"--remote-debugging-port={port}",
             "--no-first-run", "--no-default-browser-check", "--disable-extensions",
             f"--window-size={VIEW['width'] + 16},{VIEW['height'] + 90}",
             "--window-position=80,60", "about:blank"],
            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
        for _ in range(100):
            try:
                info = endpoint(port)
                state.write_text(json.dumps({"port": port, "websocket": info["webSocketDebuggerUrl"]}), encoding="utf-8")
                break
            except (OSError, ValueError, KeyError, urllib.error.URLError):
                await asyncio.sleep(.2)
        else:
            raise FlowError("BUSY", "Flow 浏览器无法启动，请检查同一配置的 Chrome 是否已经打开。")
    pw = await async_playwright().start()
    try:
        browser = await pw.chromium.connect_over_cdp(f"http://127.0.0.1:{port}", slow_mo=slow_mo)
        ctx = browser.contexts[0]
    except Exception:
        await pw.stop()
        raise
    return Session(pw, ctx)
