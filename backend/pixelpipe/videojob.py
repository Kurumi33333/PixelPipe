"""The video route to a motion candidate (handbook §116): Flow makes a walk video from the character's view, then the video becomes a
real-pixel frame loop. This file holds the pieces around the Workbench job: the Flow command-line call, the prompt, and the raw sheet."""
from __future__ import annotations

import json
import os
import queue
import re
import subprocess
import sys
import threading
import time
import urllib.request
from collections.abc import Callable
from concurrent.futures import Future
from pathlib import Path
from typing import Literal

import numpy as np
from PIL import Image

from .config import REPO_ROOT
from .flow_image_options import FlowImageOptions

# the stages a video job goes through, in order: (key, label shown to the user)
STAGES = [("queue", "排队"), ("prepare", "准备素材"), ("video", "生成视频"), ("download", "下载视频"), ("extract", "抽帧"),
          ("pixelize", "像素化"), ("loop", "找循环"), ("gates", "入候选")]
STAGE_KEYS = [k for k, _ in STAGES]

# Defaults of the video route (§121): no motion reference video (it dragged the character into a tall realistic body and locks the clip
# to 8 s), Omni 1.2 Flash, 4 s (4 points). A reference video can still be named per job: "Figure walking in place" is in the Flow project.
DEFAULT_REF: str | None = None
DEFAULT_MODEL = "Omni 1.2 Flash"   # 1.1 Flash is retired on Dec 5 (§403)
DEFAULT_SECONDS = 4   # Omni 1.2 Flash: a 时长 slider, 4 s = 4 points
VideoResolution = Literal["360p", "720p"]
DEFAULT_RESOLUTION: VideoResolution = "360p"
DEFAULT_ASPECT = "9:16"       # a standing figure fills a portrait frame; 16:9 wasted the sides

# Several videos at once (§169): one resident Flow browser (scripts/flow/server.mjs), each job in a tab of its own. A slot is one Flow
# project (a job takes "the newest video tile" of its project as its result, so two jobs must never share a project).
# projects/echo/local/flow-slots.json: {"projects": ["<id of slot 0>", "<id of slot 1>", ...]}; without it, one slot on the default project.
SLOTS_FILE = REPO_ROOT / "projects" / "echo" / "local" / "flow-slots.json"


# Which door Flow is driven through (§440): "real" = the user's own Chrome through the Playwright extension (scripts/flow/realjob.mjs, the only
# route Flow still accepts); "own" = the resident browser with its own profile (scripts/flow/server.mjs, rolled-back route, mostly rejected).
FLOW_MODE = os.environ.get("FLOW_MODE", "real").strip().lower()
REAL = FLOW_MODE != "own"
REAL_JOB = REPO_ROOT / "scripts" / "flow" / "realjob.py"   # Python/patchright driver (was realjob.mjs)
REAL_STATE = REPO_ROOT / "projects" / "echo" / "local" / "flow-real-state.json"   # {"rejected_until": epoch seconds}
BACKOFF_S = float(os.environ.get("FLOW_BACKOFF_MIN", "60")) * 60   # pause unconfirmed submissions after a rejection (0 = off)


def slot_projects() -> list[str | None]:
    if REAL:
        return [None]   # one real browser, one job at a time; the project comes from realjob's own config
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

_server_lock = threading.Lock()
SERVER = f"http://127.0.0.1:{os.environ.get('FLOW_PORT', '8765')}"
SERVER_LOG = REPO_ROOT / "projects" / "echo" / "local" / "flow-server.log"


def _alive() -> bool:
    try:
        with urllib.request.urlopen(SERVER + "/health", timeout=3) as r:
            return json.loads(r.read()).get("ok", False)
    except (OSError, ValueError):
        return False


def ensure_server(wait_s: int = 60) -> None:
    """Starts the Flow server when it is not running. It is a process of its own (detached), so a backend restart leaves its browser alone."""
    with _server_lock:
        if _alive():
            return
        flags = subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0
        with SERVER_LOG.open("a", encoding="utf-8") as logf:
            subprocess.Popen(["node", str(REPO_ROOT / "scripts" / "flow" / "server.mjs")], cwd=str(REPO_ROOT), stdout=logf, stderr=logf,
                             stdin=subprocess.DEVNULL, creationflags=flags)
        end = time.time() + wait_s
        while time.time() < end:
            time.sleep(1)
            if _alive():
                return
        raise FlowFailed("ERROR", f"the Flow server did not start (see {SERVER_LOG})")


def call(route: str, body: dict | None = None, timeout_s: int = 120):
    """POSTs to the Flow server (starting it first if needed); returns the open response."""
    ensure_server()
    req = urllib.request.Request(SERVER + route, data=json.dumps(body or {}).encode(), method="POST", headers={"content-type": "application/json"})
    return urllib.request.urlopen(req, timeout=timeout_s)


class FlowFailed(Exception):
    def __init__(self, code: str, msg: str):
        super().__init__(f"{code}: {msg}")
        self.code = code


class FlowCooldown(FlowFailed):
    def __init__(self, until: float, remaining_seconds: float):
        super().__init__("COOLDOWN", f"Flow flagged unusual activity: paused for another {int(remaining_seconds // 60) + 1} more minutes")
        self.until = until
        self.remaining_seconds = remaining_seconds


_real_lock = threading.Lock()   # one real browser: one driver at a time, whatever the slots say


def _rejected_until() -> float:
    try:
        return float(json.loads(REAL_STATE.read_text(encoding="utf-8")).get("rejected_until", 0))
    except (OSError, ValueError, TypeError):
        return 0.0


def check_flow_cooldown(confirmed_until: float | None = None) -> None:
    until = _rejected_until()
    remaining = until - time.time()
    if remaining > 0 and until != confirmed_until:
        raise FlowCooldown(until, remaining)


def _set_rejected(seconds: float) -> None:
    REAL_STATE.parent.mkdir(parents=True, exist_ok=True)
    REAL_STATE.write_text(json.dumps({"rejected_until": time.time() + seconds}), encoding="utf-8")


def real_stage(line: str) -> tuple[str, int | None] | None:
    """Maps one `[real 12:00:01] message` stderr line of scripts/flow/realjob.mjs to (stage key, None)."""
    m = re.match(r"\[real [\d:]+\] (.*)", line.strip())
    if not m:
        return None
    msg = m.group(1)
    if msg.startswith(("attaching", "uploading", "upload(", "drag-drop", "asset in library")):
        return "prepare", None
    if msg.startswith("submitting"):
        return "video", None
    if msg.startswith(("submit:", "download folder", "menu:", "saved", "recovering Flow images", "recovery scan:")):
        return "download", None
    return None


def real_check(timeout_s: int = 90) -> dict:
    """Is the Playwright extension connected to Chrome? {ok, attached} or {ok: False, code: "EXTENSION", error: <what to do>}."""
    try:
        r = subprocess.run([sys.executable, str(REAL_JOB), "--check"], cwd=str(REPO_ROOT), capture_output=True, text=True, encoding="utf-8", timeout=timeout_s)
        return json.loads(r.stdout.strip().splitlines()[-1])
    except (OSError, ValueError, IndexError, subprocess.TimeoutExpired) as e:
        return {"ok": False, "code": "EXTENSION", "error": f"could not check the extension: {e}"}


def _run_real(image: Path, prompt: str, out: Path, ref_video: str | None, on_stage: Callable[[str, int | None], None], timeout_s: int = 1500,
              model: str = DEFAULT_MODEL, seconds: int = DEFAULT_SECONDS, resolution: str = DEFAULT_RESOLUTION, aspect: str = DEFAULT_ASPECT,
              dry: bool = False, video_account: dict | None = None, confirmed_cooldown_until: float | None = None, **_ignored) -> dict:
    """One video through the user's real Chrome (realjob.mjs); its stdout's last line is the verdict, stderr the progress. Raises FlowFailed(code)."""
    if ref_video:
        raise FlowFailed("SETTINGS", "the real-browser route has no motion reference video (set none, or FLOW_MODE=own)")
    pf = out.with_suffix(".prompt.txt")
    pf.write_text(prompt, encoding="utf-8")
    args = ["--image", str(image), "--seconds", str(seconds), "--resolution", resolution, "--aspect", aspect, "--model", model]
    if video_account and video_account["active"] == "browser":
        args += ["--account", video_account["account"], "--project", video_account["project"]]
    elif video_account and video_account["active"] != "primary":
        raise FlowFailed("SETTINGS", "该任务用了旧的视频账号设置，请在 Flow 中重新选择账号后再提交。")
    return _run_real_job(args + (["--dry"] if dry else []), pf, out, on_stage, timeout_s,
                         confirmed_cooldown_until=confirmed_cooldown_until)


_account_window: Future[dict | None] | None = None


def open_flow_account_window() -> None:
    """Open the usual Flow browser for the user to change accounts in Flow."""
    global _account_window
    if not _real_lock.acquire(blocking=False):
        raise FlowFailed("BUSY", "Flow 正在处理任务或登录，等当前操作结束再试。")
    try:
        proc = subprocess.Popen([sys.executable, str(REAL_JOB.with_name("login.py")), "--capture-flow-selection"],
                                cwd=str(REPO_ROOT), stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, stdin=subprocess.DEVNULL,
                                creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    except OSError:
        _real_lock.release()
        raise

    selection: Future[dict | None] = Future()
    _account_window = selection

    def capture_when_closed() -> None:
        try:
            stdout, _ = proc.communicate()
            selection.set_result(json.loads(stdout).get("selection"))
        except (OSError, ValueError, AttributeError) as e:
            selection.set_exception(e)
        finally:
            _real_lock.release()

    threading.Thread(target=capture_when_closed, name="flow-account-window", daemon=True).start()


def selected_flow_account() -> dict:
    selection = _account_window
    if selection is None:
        raise FlowFailed("LOGIN", "请先打开 Flow 切换账号。")
    if not selection.done():
        raise FlowFailed("BUSY", "请在 Flow 里切换账号并打开项目，然后关闭切换账号标签页。")
    try:
        result = selection.result()
    except (OSError, ValueError, AttributeError) as e:
        raise FlowFailed("LOGIN", "无法读取 Flow 浏览器里的选择，请重新打开窗口。") from e
    if not result:
        raise FlowFailed("PROJECT", "没有找到刚才打开的 Flow 项目。请先切换账号、打开项目，再关闭切换账号标签页。")
    return result


def run_flow_images(images: list[Path], prompt_file: Path, out: Path, on_stage: Callable[[str, int | None], None], *, count: int | None = None,
                    recover: str | None = None, options: FlowImageOptions | None = None,
                    confirmed_cooldown_until: float | None = None) -> dict:
    if recover:
        args = ["--image-recover"]
        if recover == "latest":
            args.extend(("--latest", "--count", str(count or 1)))
    else:
        args = ["--image-job", *(arg for image in images for arg in ("--image", str(image)))]
    if count is not None and not recover:
        args.extend(("--count", str(count)))
    if options is not None and not recover:
        args.extend(("--image-options", options.model_dump_json()))
    return _run_real_job(args, prompt_file, out, on_stage, 1500, generation_stage="image", _recovery=bool(recover),
                         confirmed_cooldown_until=confirmed_cooldown_until)


def _run_real_job(args: list[str], prompt_file: Path, out: Path, on_stage: Callable[[str, int | None], None], timeout_s: int,
                  *, generation_stage: str = "video", _recovery: bool = False,
                  confirmed_cooldown_until: float | None = None) -> dict:
    cmd = [sys.executable, str(REAL_JOB), *args, "--prompt-file", str(prompt_file), "--out", str(out)]
    on_stage("prepare", None)
    last = ""
    with _real_lock:   # a second job waits here as "prepare"; the lock also keeps two jobs off the same tab
        check_flow_cooldown(confirmed_cooldown_until)
        try:
            proc = subprocess.Popen(cmd, cwd=str(REPO_ROOT), stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                    stdin=subprocess.DEVNULL, text=True, encoding="utf-8", errors="replace")
        except OSError as e:
            raise FlowFailed("ERROR", f"could not start node: {e}")
        killed: list[bool] = []
        timer = threading.Timer(timeout_s, lambda: (killed.append(True), proc.kill()))
        timer.start()
        try:
            with out.with_suffix(".flow.log").open("a" if _recovery else "w", encoding="utf-8") as logf:
                for line in proc.stdout:
                    logf.write(line)
                    logf.flush()
                    if line.strip().startswith("{"):
                        last = line
                    elif st := real_stage(line):
                        key, pct = st
                        on_stage(generation_stage if key == "video" else key, pct)
            proc.wait()
        finally:
            timer.cancel()
        try:
            res = json.loads(last)
        except ValueError:
            res = None
        if res and not res.get("ok") and res.get("code") == "FAILED" and BACKOFF_S > 0:
            _set_rejected(BACKOFF_S)
    if res is None:
        checkpoint = out.with_suffix(".flow-state.json")
        if generation_stage == "image" and not _recovery and not killed and checkpoint.is_file():
            with out.with_suffix(".flow.log").open("a", encoding="utf-8") as logf:
                logf.write("[backend] browser job ended without a verdict; trying read-only image recovery\n")
            return _run_real_job(["--image-recover"], prompt_file, out, on_stage, timeout_s,
                                 generation_stage="image", _recovery=True, confirmed_cooldown_until=confirmed_cooldown_until)
        raise FlowFailed("TIMEOUT" if killed else "ERROR", "no verdict from the real-browser job (see the .flow.log in the run folder)")
    if not res.get("ok"):
        code = res.get("code", "ERROR")
        checkpoint = out.with_suffix(".flow-state.json")
        if generation_stage == "image" and not _recovery and code in {"TIMEOUT", "SUBMIT", "DOWNLOAD", "ERROR"} and checkpoint.is_file():
            with out.with_suffix(".flow.log").open("a", encoding="utf-8") as logf:
                logf.write(f"[backend] browser returned {code}; trying read-only image recovery\n")
            return _run_real_job(["--image-recover"], prompt_file, out, on_stage, timeout_s,
                                 generation_stage="image", _recovery=True, confirmed_cooldown_until=confirmed_cooldown_until)
        raise FlowFailed(code, res.get("error", "failed"))
    return res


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


def _run_flow_once(image: Path, prompt: str, out: Path, ref_video: str | None, on_stage: Callable[[str, int | None], None], timeout_s: int = 900,
             model: str = DEFAULT_MODEL, seconds: int = DEFAULT_SECONDS, slot: int = 0,
             resolution: str = DEFAULT_RESOLUTION, aspect: str = DEFAULT_ASPECT) -> dict:
    """Runs one video on the Flow server, in the slot's project, following its log lines as stages; raises FlowFailed(code) from its verdict."""
    pf = out.with_suffix(".prompt.txt")
    pf.write_text(prompt, encoding="utf-8")
    body = {"image": str(image), "prompt": prompt, "out": str(out), "model": model, "resolution": resolution, "aspect": aspect, "project": slot_projects()[slot], "tag": f"slot{slot}"}
    if ref_video:
        body["ref"] = ref_video   # the clip length then follows the reference video (8 s)
    else:
        body["seconds"] = seconds
    last = ""
    try:
        # timeout_s is per read: while a job runs the server sends a log line every few seconds
        with call("/video", body, timeout_s) as r, out.with_suffix(".flow.log").open("w", encoding="utf-8") as logf:   # kept next to the video
            for raw in r:
                line = raw.decode("utf-8")
                logf.write(line)
                logf.flush()
                last = line
                if st := flow_stage(line):
                    on_stage(*st)
    except OSError as e:
        raise FlowFailed("ERROR", f"lost the Flow server: {e}")
    try:
        res = json.loads(last)
    except ValueError:
        raise FlowFailed("ERROR", "no verdict from the Flow server")
    if not res.get("ok"):
        raise FlowFailed(res.get("code", "ERROR"), res.get("error", "failed"))
    return res


def run_flow(*a, on_stage: Callable[[str, int | None], None], **kw) -> dict:
    """One try, never asked again on its own: a rejection as "unusual activity" is not repeated (a quiet period follows, §409/§432)."""
    if REAL:
        kw.pop("slot", None)
        return _run_real(*a, on_stage=on_stage, **kw)
    if (kw.pop("video_account", None) or {}).get("active", "primary") != "primary":
        raise FlowFailed("SETTINGS", "浏览器账号切换需要 Patchright 模式。")
    return _run_flow_once(*a, on_stage=on_stage, **kw)


def frames_to_sheet(frames: list[np.ndarray], layout: tuple[int, int], chroma: tuple[int, int, int], zoom: int = 4, pad: int = 12) -> Image.Image:
    """Pack sampled RGBA frames in known grid cells with the chroma colour under transparent padding."""
    cols, rows = layout
    h, w = frames[0].shape[:2]
    cw, ch = w * zoom + 2 * pad, h * zoom + 2 * pad
    sheet = Image.new("RGBA", (cw * cols, ch * rows), (*chroma, 0))
    for i, f in enumerate(frames):
        im = Image.fromarray(f, "RGBA").resize((w * zoom, h * zoom), Image.NEAREST)
        sheet.alpha_composite(im, ((i % cols) * cw + pad, (i // cols) * ch + pad))
    return sheet
