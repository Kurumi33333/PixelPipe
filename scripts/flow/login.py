"""One-time login for the patchright Flow profile.

Opens a Flow tab in the shared browser and reads the project selected before it closes.
"""
from __future__ import annotations

import asyncio
import json
import re
import sqlite3
import sys
import time
from contextlib import closing
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

PROJECT_PATH = re.compile(r"/(?:u/(?P<account>[0-9]+)/)?project/(?P<project>[0-9a-f-]{36})/?", re.IGNORECASE)
CHROME_EPOCH_OFFSET = 11_644_473_600


def flow_selection(profile: Path, since: float) -> dict | None:
    """Read only Flow project visits from the manual session that just ended."""
    cutoff = int((since + CHROME_EPOCH_OFFSET) * 1_000_000)
    last = None
    for history in profile.glob("*/History"):
        with closing(sqlite3.connect(history.resolve().as_uri() + "?mode=ro", uri=True)) as db:
            visits = db.execute(
                "SELECT v.visit_time, u.url FROM visits v JOIN urls u ON u.id = v.url "
                "WHERE v.visit_time >= ? AND u.url LIKE 'https://flow.google.com/%' ORDER BY v.visit_time DESC", (cutoff,)
            )
            for when, url in visits:
                address = urlsplit(url)
                match = PROJECT_PATH.fullmatch(address.path)
                if not match or address.netloc != "flow.google.com":
                    continue
                account = match["account"] or parse_qs(address.query).get("authuser", ["0"])[0]
                if not re.fullmatch(r"[0-9]+", account):
                    continue
                if last is None or when > last[0]:
                    last = (when, {"account": account, "project": match["project"].lower()})
                break
    return last[1] if last else None


def main() -> None:
    from flowpy.session import PROFILE, launch

    PROFILE.mkdir(parents=True, exist_ok=True)
    capture = "--capture-flow-selection" in sys.argv
    if not capture:
        print(f"profile: {PROFILE}")
        print("A Flow tab will open. Sign in, open the project, then close that tab.")
    started = time.time()
    async def wait_for_selection():
        session = await launch()
        try:
            page = await session.ctx.new_page()
            await page.goto("https://flow.google.com/", wait_until="domcontentloaded", timeout=60000)
            await page.bring_to_front()
            while not page.is_closed():
                await asyncio.sleep(.5)
        finally:
            await session.close()

    asyncio.run(wait_for_selection())
    if capture:
        try:
            selection = flow_selection(PROFILE, started)
            print(json.dumps({"selection": selection}))
        except (OSError, sqlite3.Error):
            print(json.dumps({"selection": None}))


if __name__ == "__main__":
    main()
