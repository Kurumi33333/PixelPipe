"""Google Flow video generation over patchright.

Faithful port of scripts/flow/flow.mjs: generate one video from a first-frame image
(+ optional motion reference), then download the newest tile at original size.
Log lines keep the `[real HH:MM:SS] ...` prefix the backend parses.
"""
from __future__ import annotations

import asyncio
import os
import re
import sys
import time
from pathlib import Path

from patchright.async_api import Page

from .human import Human
from .session import FlowError

NANO = re.compile("Nano Banana|视频 · |图片 · ")


def log(msg: str) -> None:
    print(f"[real {time.strftime('%H:%M:%S')}] {msg}", file=sys.stderr, flush=True)


def project_url(project: str, account: str) -> str:
    return f"https://flow.google.com/{'' if str(account) == '0' else f'u/{account}/'}project/{project}"


async def open_project(page: Page, project: str, account: str) -> None:
    log("opening project")
    url = project_url(project, account)
    for attempt in range(1, 4):
        try:
            await page.goto(url, wait_until="domcontentloaded", timeout=40000)
            break
        except Exception as e:
            if attempt >= 3:
                raise FlowError("NETWORK", f"could not load flow.google.com ({str(e).splitlines()[0]})")
            log(f"load failed, retrying: {str(e).splitlines()[0]}")
            await page.wait_for_timeout(2000 * attempt)
    dialog = page.get_by_role("dialog").get_by_role("button", name=re.compile("开始使用|Get started|Got it|知道了")).first
    try:
        await dialog.wait_for(timeout=6000)
        log("closing the what's-new dialog")
        await dialog.click(timeout=5000)
    except Exception:
        pass
    ok = False
    try:
        await page.get_by_role("textbox", name="您希望创作什么？").first.wait_for(timeout=60000)
        ok = True
    except Exception:
        ok = False
    if not ok:
        if await page.get_by_text(re.compile("找不到项目|Project not found")).count():
            raise FlowError("PROJECT", f"project {project} not found")
        raise FlowError("LOGIN", "not signed in or project not reachable: run scripts/flow/login.py")
    log("project open")


async def read_balance(page: Page):
    await page.get_by_text("PRO", exact=True).first.click(timeout=5000)
    txt = ""
    try:
        txt = await page.get_by_text(re.compile("个 Google Flow 点数")).first.text_content(timeout=4000) or ""
    except Exception:
        pass
    await page.keyboard.press("Escape")
    m = re.search(r"([\d,]+)\s*个", txt)
    return int(m.group(1).replace(",", "")) if m else None


async def read_cost(page: Page):
    try:
        txt = await page.get_by_text(re.compile("生成将消耗")).first.text_content(timeout=1500)
    except Exception:
        return None
    m = re.search(r"(\d+)\s*个点数", txt or "")
    return int(m.group(1)) if m else None


def settings_pill(page: Page):
    return page.get_by_text(NANO).first


async def set_slider(page: Page, seconds: int, human: Human) -> None:
    thumb = page.locator('input[type=range][aria-label="时长"]').first
    if not await thumb.count():
        log(f"duration {seconds} s: no button and no slider found")
        return
    shown = page.locator(".duration-slider-value").first

    async def label():
        try:
            return (await shown.inner_text()).strip()
        except Exception:
            return ""

    for attempt in range(1, 4):
        try:
            await human.click(thumb, timeout=3000)
        except Exception:
            await thumb.focus()
        await page.keyboard.press("Home")
        await page.wait_for_timeout(200)
        for _ in range(14):
            if await label() == f"{seconds} 秒":
                return
            await page.keyboard.press("ArrowRight")
            await page.wait_for_timeout(200)
        if await label() == f"{seconds} 秒":
            return
        log(f"duration {seconds} s: try {attempt}/3 left the label at \"{await label()}\"")
    raise FlowError("SETTINGS", f"duration {seconds} s could not be set (the slider shows \"{await label()}\")")


async def apply_settings(page: Page, seconds: int | None, model: str | None, aspect: str, resolution: str, human: Human):
    for attempt in range(1, 3):
        await human.click(settings_pill(page))
        await page.wait_for_timeout(300)
        await page.get_by_text("视频", exact=True).last.click(timeout=15000)
        try:
            await page.get_by_text("素材", exact=True).last.click(timeout=8000)
        except Exception:
            pass
        try:
            await page.get_by_text(aspect, exact=True).click(timeout=8000)
        except Exception:
            pass
        if model:
            async def shown():
                return await page.evaluate("""() => {
                    const rows=[...document.querySelectorAll('button,[role=combobox]')].filter(e=>e.offsetParent && /^(volume_up\\s*)?(Omni|Veo)/.test(e.innerText.trim()));
                    return rows.length ? rows[0].innerText.replace(/arrow_drop_down|volume_up/g,'').trim() : '';
                }""")
            if await shown() != model:
                await page.evaluate("""() => {
                    const el=[...document.querySelectorAll('button,[role=combobox]')].find(e=>e.offsetParent && /^(Omni|Veo)/.test(e.innerText.trim()));
                    el && el.click();
                }""")
                await page.wait_for_timeout(400)
                picked = await page.evaluate("""(m) => {
                    const hit=[...document.querySelectorAll('[role=option],[role=menuitem],[role=menuitemradio],li,button,div,span')]
                      .filter(e=>e.offsetParent && e.innerText && e.innerText.replace(/volume_up|\\s+/g,' ').trim().startsWith(m) && e.innerText.length < m.length+40)
                      .sort((a,b)=>a.innerText.length-b.innerText.length)[0];
                    if(hit){hit.click(); return true;} return false;
                }""", model)
                if not picked:
                    raise FlowError("SETTINGS", f"model {model} is not in the list")
                await page.wait_for_timeout(400)
                if await shown() != model:
                    raise FlowError("SETTINGS", f"could not select model {model} (shows \"{await shown()}\")")
            log(f"model: {model}")
        await page.get_by_text(resolution, exact=True).click(timeout=10000)
        if seconds:
            ok = False
            try:
                await page.get_by_text(f"{seconds} 秒", exact=True).click(timeout=2500)
                ok = True
            except Exception:
                ok = False
            if not ok:
                await set_slider(page, seconds, human)
        await page.get_by_text("x1", exact=True).click(timeout=10000)
        cost = await read_cost(page)
        await page.keyboard.press("Escape")
        await page.wait_for_timeout(250)
        pill = ((await settings_pill(page).text_content()) or "")
        pill = re.sub(r"\s+", " ", pill).strip()
        if f"视频 · {resolution}" in pill and "x1" in pill and aspect.replace(":", "_") in pill:
            log(f"settings: {pill}" + (f" · cost {cost} points" if cost is not None else ""))
            return {"pill": pill, "cost": cost}
        log(f"settings not applied (try {attempt}): {pill}")
    raise FlowError("SETTINGS", f"could not set video / {resolution} / x1 / {aspect}")


async def open_media_list(page: Page) -> None:
    search = page.get_by_role("textbox", name="搜索资源")
    if await search.count() and await search.first.is_visible():
        return
    await page.get_by_role("button", name="在提示框中添加素材").click()
    await search.first.wait_for(state="visible", timeout=10000)


async def ensure_image(page: Page, file: str, human: Human) -> str:
    import hashlib

    buf = Path(file).read_bytes()
    digest = hashlib.sha1(buf).hexdigest()[:8]
    ext = Path(file).suffix
    await open_media_list(page)
    search = page.get_by_role("textbox", name="搜索资源")

    async def count(name: str) -> int:
        await search.fill(name)
        await page.wait_for_timeout(700)
        return await page.locator("button.asset-item", has_text=name).count()

    async def settled(name: str, secs: int) -> bool:
        for _ in range(secs):
            busy = await page.locator("button.asset-item", has_text="正在上传").count()
            busy += await page.locator("button.asset-item", has_text=name).filter(has=page.locator("[role=progressbar], .spinner, svg circle")).count()
            if not busy:
                return True
            await page.wait_for_timeout(1000)
        return False

    for attempt in range(3):
        name = f"{Path(file).stem}-{digest}{'' if attempt == 0 else f'-r{attempt}'}{ext}"
        if await count(name):
            if await settled(name, 20):
                log(f"image reused: {name}")
                await search.fill("")
                return name
            log(f"image {name} is stuck uploading, trying again under a new name")
            continue
        await search.fill("")
        await page.wait_for_timeout(500)
        import base64

        b64 = base64.b64encode(buf).decode()
        await page.evaluate("""async ({ b64, name }) => {
            const bytes = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
            const file = new File([bytes], name, { type: 'image/png' });
            const dt = new DataTransfer(); dt.items.add(file);
            const panel = document.querySelector('.add-menu-popover-container');
            const biggest = panel ? [...panel.querySelectorAll('div')].sort((a, b) => b.clientWidth * b.clientHeight - a.clientWidth * a.clientHeight)[0] : null;
            for (const t of [document.querySelector('.ProseMirror'), panel, biggest, document.body]) {
                if (!t) continue;
                t.dispatchEvent(new DragEvent('dragenter', { dataTransfer: dt, bubbles: true, cancelable: true }));
                t.dispatchEvent(new DragEvent('dragover', { dataTransfer: dt, bubbles: true, cancelable: true }));
                t.dispatchEvent(new DragEvent('drop', { dataTransfer: dt, bubbles: true, cancelable: true }));
            }
        }""", {"b64": b64, "name": name})
        seen = False
        for _ in range(40):
            await page.wait_for_timeout(1500)
            seen = (await count(name)) > 0
            if seen:
                break
        if not seen:
            raise FlowError("SUBMIT", f"upload of {name} did not appear in the media list")
        if await settled(name, 60):
            log(f"image uploaded: {name}")
            await search.fill("")
            return name
        log(f"upload of {name} still in progress after 60s, trying again under a new name")
    raise FlowError("SUBMIT", f"upload of {Path(file).name} never finished (3 tries)")


async def pick_media(page: Page, title: str) -> None:
    search = page.get_by_role("textbox", name="搜索资源")
    await search.fill(title)
    await page.wait_for_timeout(700)
    item = page.locator("button.asset-item", has_text=title).first
    if not await item.count():
        raise FlowError("NOREF", f'media "{title}" not found in the project')
    try:
        await item.click(timeout=10000)
    except Exception:
        log("item click retry")
        await page.wait_for_timeout(1500)
        await item.evaluate("b => b.click()")
    await page.wait_for_timeout(300)


async def _first_tile_text(page: Page) -> str:
    try:
        return await page.locator("flow-video-tile").first.inner_text()
    except Exception:
        return ""


async def _tile_ready(page: Page) -> bool:
    try:
        return await page.locator("flow-video-tile").first.evaluate("t => !!t.querySelector('img.thumbnail[src]')")
    except Exception:
        return False


async def generate(page: Page, *, image: str, prompt: str, seconds: int | None, model: str | None, aspect: str, resolution: str,
                   ref_video: str | None = None, dry: bool = False, timeout_ms: int = 8 * 60 * 1000, human: Human | None = None) -> dict:
    if not Path(image).exists():
        raise FlowError("NOREF", f"image not found: {image}")
    if not prompt or not prompt.strip():
        raise FlowError("SUBMIT", "empty prompt")
    human = human or Human(page)
    img_name = await ensure_image(page, image, human)
    await pick_media(page, img_name)
    if ref_video:
        await open_media_list(page)
        await pick_media(page, ref_video)
    await page.keyboard.press("Escape")
    settings = await apply_settings(page, seconds if not ref_video else None, model, aspect, resolution, human)
    box = page.get_by_role("textbox", name="您希望创作什么？").first
    await human.fill(box, prompt)
    if dry:
        log("dry run: stopped before submitting")
        return {"dry": True, "cost": settings["cost"]}
    before = await _first_tile_text(page)
    await human.click(page.get_by_role("button", name="开始生成").first)
    log("submitted")
    seen = False
    last_pct = ""
    end = time.time() + timeout_ms / 1000
    while time.time() < end:
        await page.wait_for_timeout(1000)
        txt = await _first_tile_text(page)
        if not seen and txt != before:
            seen = True
            log("generating")
        if not seen:
            continue
        m = re.search(r"(\d+)%", txt)
        pct = m.group(1) if m else ""
        if re.search(r"失败|无法生成|failed|error", txt, re.I) and not pct:
            raise FlowError("FAILED", f"Flow rejected the generation: {re.sub(r'\\s+', ' ', txt)[:120]}")
        if pct and (last_pct == "" or int(pct) - int(last_pct) >= 5 or pct == "100"):
            last_pct = pct
            log(f"progress {pct}%")
        if not pct and txt.strip() and await _tile_ready(page):
            log("done")
            return {"tile": re.sub(r"\s+", " ", txt).strip()[:60], "cost": settings["cost"]}
    raise FlowError("TIMEOUT", f"generation not finished after {timeout_ms // 1000}s")


async def download_newest(page: Page, out: str, nth: int = 0) -> str:
    tile = page.locator("flow-video-tile").nth(nth)
    dl = None
    for attempt in range(1, 4):
        if attempt > 1:
            log(f"download did not start, retry {attempt}/3")
            await page.keyboard.press("Escape")
            await page.wait_for_timeout(5000)
        try:
            await tile.hover()
            await tile.locator('button[aria-label="更多选项"]').evaluate("b => b.click()")
            await page.get_by_role("menuitem", name=re.compile("下载")).click(timeout=15000)
            async with page.expect_download(timeout=60000) as dl_info:
                await page.get_by_role("menuitem", name=re.compile("原始尺寸")).click(timeout=15000)
            dl = await dl_info.value
        except Exception as e:
            log(f"download attempt {attempt}: {str(e).splitlines()[0]}")
    if not dl:
        raise FlowError("DOWNLOAD", "no download started after 3 tries")
    Path(out).parent.mkdir(parents=True, exist_ok=True)
    await dl.save_as(out)
    size = os.path.getsize(out)
    if size < 50_000:
        raise FlowError("DOWNLOAD", f"downloaded file too small ({size} bytes)")
    log(f"saved {out} ({size / 1e6:.1f} MB)")
    return out
