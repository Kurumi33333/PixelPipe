"""The video route to a motion candidate (handbook §116): Flow makes a walk video from the character's view, then the video becomes a
real-pixel frame loop. This file holds the pieces around the Workbench job: the Flow command-line call, the prompt, and the raw sheet."""
from __future__ import annotations

import json
import os
import queue
import re
import subprocess
import threading
from pathlib import Path
from typing import Callable

import numpy as np
from PIL import Image

from .config import REPO_ROOT

# the stages a video job goes through, in order: (key, label shown to the user)
STAGES = [("queue", "排队"), ("prepare", "准备素材"), ("video", "生成视频"), ("download", "下载视频"), ("extract", "抽帧"),
          ("pixelize", "像素化"), ("clean", "统一配色"), ("loop", "找循环"), ("gates", "入候选")]
STAGE_KEYS = [k for k, _ in STAGES]

# Defaults of the video route (§121): no motion reference video (it dragged the character into a tall realistic body and locks the clip
# to 8 s), Omni 1.1 Flash, 4 s (7 points). A reference video can still be named per job: "Figure walking in place" is in the Flow project.
DEFAULT_REF: str | None = None
DEFAULT_MODEL = "Omni 1.1 Flash"
DEFAULT_SECONDS = 4

# Several Flow videos at once (§168). A slot is one copy of the signed-in browser profile (a profile cannot be opened twice) and one Flow
# project of its own (a job takes "the newest video tile" of its project as its result, so two jobs must never share a project).
# projects/echo/local/flow-slots.json: {"projects": ["<id of slot 0>", "<id of slot 1>", ...]}; without it, one slot on the default project.
SLOTS_FILE = REPO_ROOT / "projects" / "echo" / "local" / "flow-slots.json"


def slot_projects() -> list[str | None]:
    try:
        return json.loads(SLOTS_FILE.read_text(encoding="utf-8"))["projects"] or [None]
    except (OSError, ValueError, KeyError):
        return [None]


_free_slots: "queue.Queue[int]" = queue.Queue()
for _i in range(len(slot_projects())):
    _free_slots.put(_i)


class flow_slot:
    """`with flow_slot() as slot:` waits for a free slot (the job shows as "queue" meanwhile) and gives it back afterwards."""
    def __enter__(self) -> int:
        self.slot = _free_slots.get()
        return self.slot

    def __exit__(self, *exc) -> None:
        _free_slots.put(self.slot)

class FlowFailed(Exception):
    def __init__(self, code: str, msg: str):
        super().__init__(f"{code}: {msg}")
        self.code = code


def flow_stage(line: str) -> tuple[str, int | None] | None:
    """Maps one `[flow  12s] message` log line of scripts/flow/cli.mjs to (stage key, flow's own percentage)."""
    m = re.match(r"\[flow\s+\d+s\] (.*)", line.strip())
    if not m:
        return None
    msg = m.group(1)
    if msg.startswith(("opening project", "load failed", "project open", "image ", "settings")):
        return "prepare", None
    if msg.startswith(("submitted", "generating")):
        return "video", None
    if p := re.match(r"progress (\d+)%", msg):
        return "video", int(p.group(1))
    if msg.startswith("done"):
        return "download", None
    return None


def run_flow(image: Path, prompt: str, out: Path, ref_video: str | None, on_stage: Callable[[str, int | None], None], timeout_s: int = 900,
             model: str = DEFAULT_MODEL, seconds: int = DEFAULT_SECONDS, slot: int = 0) -> dict:
    """Runs `node scripts/flow/cli.mjs video`, following its log lines as stages; raises FlowFailed(code) from its JSON verdict."""
    pf = out.with_suffix(".prompt.txt")
    pf.write_text(prompt, encoding="utf-8")
    cmd = ["node", str(REPO_ROOT / "scripts" / "flow" / "cli.mjs"), "video", "--image", str(image), "--prompt-file", str(pf), "--out", str(out)]
    cmd += ["--model", model]
    if ref_video:
        cmd += ["--ref", ref_video]   # the clip length then follows the reference video (8 s)
    else:
        cmd += ["--seconds", str(seconds)]
    env = {**os.environ, "FLOW_SLOT": str(slot)}
    if project := slot_projects()[slot]:
        env["FLOW_PROJECT"] = project
    proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", cwd=str(REPO_ROOT), env=env)
    timer = threading.Timer(timeout_s, proc.kill)
    timer.start()
    try:
        with out.with_suffix(".flow.log").open("w", encoding="utf-8") as logf:   # kept next to the video, to see why a step failed
            for line in proc.stderr:
                logf.write(line)
                logf.flush()
                if s := flow_stage(line):
                    on_stage(*s)
        stdout = proc.stdout.read()
        proc.wait()
    finally:
        timer.cancel()
    try:
        res = json.loads(stdout.strip().splitlines()[-1])
    except (IndexError, ValueError):
        raise FlowFailed("ERROR", f"no verdict from the flow script (exit {proc.returncode})")
    if not res.get("ok"):
        raise FlowFailed(res.get("code", "ERROR"), res.get("error", "failed"))
    return res


def frames_to_sheet(frames: list[np.ndarray], layout: tuple[int, int], chroma: tuple[int, int, int], zoom: int = 4, pad: int = 12) -> Image.Image:
    """The real-pixel frames as a drawn sheet: each art pixel a zoom x zoom block on the chroma background, one cell per frame, so the
    normal conversion (pixel-grid fit, palette, gates) takes them like any other candidate."""
    cols, rows = layout
    h, w = frames[0].shape[:2]
    cw, ch = w * zoom + 2 * pad, h * zoom + 2 * pad
    sheet = Image.new("RGBA", (cw * cols, ch * rows), (*chroma, 255))
    for i, f in enumerate(frames):
        im = Image.fromarray(f, "RGBA").resize((w * zoom, h * zoom), Image.NEAREST)
        sheet.alpha_composite(im, ((i % cols) * cw + pad, (i // cols) * ch + pad))
    return sheet.convert("RGB")
