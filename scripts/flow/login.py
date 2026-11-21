"""One-time login for the patchright Flow profile.

Opens a plain, visible Chrome on the profile the automation uses. Sign in to Google
there, then close the window. The workbench can ask for the selected Flow project.
(The sign-in must happen in a Chrome nothing is attached to: Google's sign-in page
refuses a browser driven over a debugging transport.)
"""
from __future__ import annotations

import json
import re
import sqlite3
import subprocess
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
    from flowpy.session import CHROME, PROFILE

    PROFILE.mkdir(parents=True, exist_ok=True)
    capture = "--capture-flow-selection" in sys.argv
    if not capture:
        print(f"profile: {PROFILE}")
        print("A Chrome window will open. Sign in to Google there, open Flow once, then CLOSE the window.")
    started = time.time()
    proc = subprocess.Popen([
        CHROME,
        f"--user-data-dir={PROFILE}",
        "--no-first-run",
        "--no-default-browser-check",
        "--window-position=80,60",
        "--window-size=1000,900",
        "--new-window",
        "--disable-extensions",
        "https://flow.google.com/",
    ], stdout=subprocess.DEVNULL if capture else None, stderr=subprocess.DEVNULL if capture else None)
    proc.wait()
    if capture:
        try:
            selection = flow_selection(PROFILE, started)
            print(json.dumps({"selection": selection}))
        except (OSError, sqlite3.Error):
            print(json.dumps({"selection": None}))


if __name__ == "__main__":
    main()
