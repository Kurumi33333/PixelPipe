"""Google Flow image generation (Nano Banana) over patchright — port of realimage.mjs +
the image half of realjob.mjs (upload by drag/drop, submit, wait for tiles, save)."""
from __future__ import annotations

import asyncio
import base64
import hashlib
import re
import time
from pathlib import Path

from patchright.async_api import Page

from .human import Human
from .session import FlowError
from .video import log, open_media_list

IMAGE_SETTINGS = {"model": "Nano Banana 2.1", "aspect": "4:3", "thinking": "高", "count": 4}


async def _choose(page: Page, name: str, human: Human) -> None:
    text = page.get_by_text(name, exact=True)
    item = page.get_by_role("radio").filter(has=text)
    await human.click(item, force=True)
    await page.get_by_role("radio", checked=True).filter(has=text).wait_for(timeout=5000)


async def prepare_image(page: Page, settings: dict, human: Human) -> dict:
    trigger = page.get_by_role("button", name="设置触发器")
    model = page.get_by_role("button", name="选择模型系列")
    try:
        await human.click(trigger, force=True)
        await _choose(page, "图片", human)

        async def shown() -> str:
            return re.sub(r"🍌|arrow_drop_down", "", await model.inner_text()).strip()

        if await shown() != settings["model"]:
            await human.click(model, force=True)
            await page.get_by_role("menuitem").filter(has=page.get_by_text(settings["model"], exact=True)).click(force=True)
        if await shown() != settings["model"]:
            raise ValueError(f"model is {await shown()}")
        if await page.get_by_text("付费方案专属", exact=True).is_visible():
            raise ValueError("「高」思考等级需要支持该选项的 Flow 账号")
        for option in (settings["aspect"], settings["thinking"], f"x{settings['count']}"):
            await _choose(page, option, human)
        cost_text = ""
        try:
            cost_text = await page.get_by_text(re.compile("生成将消耗")).first.inner_text(timeout=3000)
        except Exception:
            pass
        m = re.search(r"([\d,]+)\s*个点数", cost_text or "")
        cost = int(m.group(1).replace(",", "")) if m else None
        await page.keyboard.press("Escape")
        return {"ok": True, "settings": settings, "cost": cost}
    except Exception as e:
        return {"ok": False, "code": "SETTINGS", "error": str(e).splitlines()[0]}


async def read_tiles(page: Page) -> list[dict]:
    return await page.locator("flow-grid-tile-container").evaluate_all("""tiles => tiles.map(tile => {
        const img = tile.querySelector('flow-image-tile img.image[src]');
        return { id: img ? new URL(img.src).pathname : null, label: tile.getAttribute('aria-label'), text: tile.innerText.trim() };
    })""")


async def wait_for_images(page: Page, count: int, submit, baseline, timeout_ms: int = 8 * 60 * 1000) -> dict:
    """Waits for the image generation result.

    The authoritative source is the generation RPC response (`ogiZ0b`): it carries the
    exact flow-content.google/image/<uuid> URLs of the images just made.  Falling back
    to tile diffing is unreliable here — the grid lazy-loads older tiles, which then
    look "new" and get downloaded by mistake.
    """
    new_urls: list[str] = []

    def on_response(resp):
        try:
            if "batchexecute" not in resp.url:
                return
        except Exception:
            return

        async def grab():
            try:
                body = (await resp.body()).decode("utf-8", "replace")
            except Exception:
                return
            for m in re.finditer(r"https://flow-content\.google/image/[0-9a-f-]{36}\?[^\"'\s]+", body):
                url = m.group(0).replace("\\u003d", "=").replace("\\u0026", "&")
                if url not in new_urls:
                    new_urls.append(url)

        asyncio.create_task(grab())

    page.on("response", on_response)
    before = baseline if baseline is not None else await read_tiles(page)
    known = {t["id"] for t in before if t.get("id")}
    known_errors = {f"{t.get('label', '')}\0{t.get('text', '')}" for t in before
                    if not t.get("id") and re.search(r"失败|无法生成|failed|error|异常活动", t.get("text", ""), re.I)}
    try:
        await submit()
        end = time.time() + timeout_ms / 1000
        ready: set[str] = set()
        errors: list[str] = []
        while time.time() < end:
            await page.wait_for_timeout(1500)
            if len(new_urls) >= count:
                return {"ok": True, "ids": new_urls[:count], "failed": 0}
            tiles = await read_tiles(page)
            errors = []
            for tile in tiles:
                if tile.get("id") and tile["id"] not in known:
                    ready.add(tile["id"])
                elif not tile.get("id") and re.search(r"失败|无法生成|failed|error|异常活动", tile.get("text", ""), re.I) \
                        and f"{tile.get('label', '')}\0{tile.get('text', '')}" not in known_errors:
                    errors.append(tile.get("text", ""))
            if len(ready) + len(errors) >= count:
                # give the response listener a moment, then prefer its exact URLs
                await page.wait_for_timeout(3000)
                if new_urls:
                    return {"ok": True, "ids": new_urls[:count], "failed": max(0, count - len(new_urls))}
                if len(ready) >= count:
                    log("warning: generation response had no image URLs; falling back to tile ids")
                    return {"ok": True, "ids": list(ready)[:count], "failed": count - min(len(ready), count)}
                break
        if new_urls:
            return {"ok": True, "ids": new_urls[:count], "failed": max(0, count - len(new_urls))}
        if ready:
            log("warning: generation response had no image URLs; falling back to tile ids")
            return {"ok": True, "ids": list(ready)[:count], "failed": count - min(len(ready), count)}
        return {"ok": False, "code": "FAILED" if errors else "TIMEOUT", "error": errors[0] if errors else "timeout waiting for Flow images"}
    finally:
        page.remove_listener("response", on_response)


def _needle(title: str) -> str:
    """The searchable asset name from an asset-item title block (the .png line, extension stripped)."""
    bits = [s.strip() for s in str(title).splitlines() if s.strip()]
    pick = next((b for b in bits if re.search(r"\.(png|jpe?g|webp)$", b, re.I)), None)
    if pick is None:
        pick = max(bits, key=len) if bits else str(title)
    return re.sub(r"\.(png|jpe?g|webp)$", "", pick, flags=re.I)


async def upload_reference(page: Page, image: str, account: str, project: str, navigate: bool,
                           image_job: bool, human: Human) -> str:
    buf = Path(image).read_bytes()
    ext = Path(image).suffix
    asset = f"{Path(image).stem}-{hashlib.sha1(buf).hexdigest()[:8]}{ext}"
    log(f"uploading {asset} → project {project}")
    if navigate:
        url = f"https://flow.google.com/{'' if image_job and str(account) == '0' else f'u/{account}/'}project/{project}"
        for attempt in range(1, 4):
            try:
                await page.goto(url, wait_until="domcontentloaded", timeout=60000)
                break
            except Exception as e:
                if attempt >= 3:
                    raise FlowError("NETWORK", f"could not load flow.google.com ({str(e).splitlines()[0]})")
                log(f"load failed, retrying: {str(e).splitlines()[0]}")
                await page.wait_for_timeout(2000 * attempt)
        try:
            await page.get_by_role("textbox", name="您希望创作什么？").wait_for(timeout=60000)
        except Exception:
            if re.search(r"accounts\.google\.com|signin", page.url):
                raise FlowError("LOGIN", "redirected to sign-in: " + page.url[:80])
            if await page.get_by_text(re.compile("找不到项目|Project not found")).count():
                raise FlowError("PROJECT", f"project not found: {project}")
            raise FlowError("NETWORK", "the project page did not show its prompt box: " + page.url[:80])
    await page.wait_for_timeout(1500)
    await open_media_list(page)
    search = page.get_by_role("textbox", name="搜索资源")
    await search.fill("")
    await page.wait_for_timeout(1000)
    before = await page.locator("button.asset-item").all_inner_texts()
    await search.fill(Path(asset).stem)
    await page.wait_for_timeout(750)
    existing = next((t for t in (await page.locator("button.asset-item").all_inner_texts()) if Path(asset).stem in t), None)
    if existing:
        return _needle(existing)
    await search.fill("")
    await page.wait_for_timeout(500)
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
    }""", {"b64": b64, "name": asset})
    for _ in range(40):
        await page.wait_for_timeout(1500)
        now = await page.locator("button.asset-item").all_inner_texts()
        fresh = [t for t in now if t not in before]
        if not fresh:
            continue
        if any("正在上传" in t for t in fresh):
            continue
        return _needle(fresh[0])
    raise FlowError("NOREF", "nothing new appeared in the media library")


async def pick_reference(page: Page, needle: str) -> None:
    chips = page.locator("flow-image-ingredient-chip:visible")
    before = await chips.count()
    await open_media_list(page)
    search = page.get_by_role("textbox", name="搜索资源")
    await search.fill(needle)
    item = page.locator("button.asset-item", has_text=needle).first
    try:
        await item.wait_for(state="visible", timeout=8000)
    except Exception:
        raise FlowError("NOREF", f"asset not found by search: {needle}")
    try:
        await item.click(timeout=10000)
    except Exception:
        await item.evaluate("b => b.click()")
    for _ in range(8):
        await page.wait_for_timeout(400)
        if await chips.count() > before:
            break
    else:
        raise FlowError("NOREF", f"asset clicked but no ingredient chip appeared: {needle}")
    log(f"reference attached: {needle} (chips={await chips.count()})")
    await page.keyboard.press("Escape")
    await page.wait_for_timeout(500)


def _image_output(out: str, index: int) -> str:
    ext = Path(out).suffix
    stem = out[: len(out) - len(ext)]
    return out if index == 1 else f"{re.sub(r'_1$', '', stem)}_{index}{ext}"


async def download_image(page: Page, image_id: str, out: str) -> str:
    if image_id.startswith("http"):
        src = image_id
    else:
        src = await page.locator("flow-image-tile img.image[src]").evaluate_all("""(els, id) => {
            const hit = els.map(e => e.src).find(s => new URL(s).pathname === id);
            return hit || null;
        }""", image_id)
    if not src:
        raise FlowError("DOWNLOAD", "result image is no longer in the grid")
    resp = await page.request.get(src, timeout=30000)
    if not resp.ok:
        raise FlowError("DOWNLOAD", "Flow did not return the image")
    body = await resp.body()
    ctype = (resp.headers.get("content-type", "") or "").split(";")[0]
    ext = {"image/png": ".png", "image/jpeg": ".jpg", "image/webp": ".webp"}.get(ctype)
    if not ext:
        raise FlowError("DOWNLOAD", f"unexpected Flow image format: {ctype}")
    out = str(Path(out).with_suffix(ext))
    Path(out).parent.mkdir(parents=True, exist_ok=True)
    Path(out).write_bytes(body)
    log(f"saved {out} ({len(body)} bytes)")
    return out


async def save_images(page: Page, ids: list[str], out: str) -> tuple[list[str], list[str]]:
    saved: list[str] = []
    errors: list[str] = []
    for i, image_id in enumerate(ids):
        try:
            saved.append(await download_image(page, image_id, _image_output(out, i + 1)))
        except Exception as e:
            errors.append(str(e))
            log(f"image {i + 1}: {e}")
    return saved, errors
