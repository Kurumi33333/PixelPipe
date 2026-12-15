"""Google Flow image generation (Nano Banana) over patchright — port of realimage.mjs +
the image half of realjob.mjs (upload by drag/drop, submit, wait for tiles, save)."""
from __future__ import annotations

import base64
import hashlib
import io
import re
import time
from pathlib import Path

from patchright.async_api import Error as BrowserError
from patchright.async_api import Page
from PIL import Image
from pixelpipe.flow_image_options import CATALOG_PATH, load_catalog, save_catalog

from .human import Human
from .session import FlowError
from .video import log, open_media_list

IMAGE_ASPECT = "4:3"
DEFAULT_IMAGE_COUNT = 4
IMAGE_PROMPT = "您希望创作什么？"
AGENT_PROMPT = "描述目标"
SETTINGS_TIMEOUT = 8000


async def set_agent_mode(page: Page, enabled: bool, human: Human) -> None:
    switch = page.get_by_role("button", name="Flow 智能体", exact=True)
    if not enabled and not await switch.count():
        return   # older standard composer with no Agent control
    if (await switch.get_attribute("aria-pressed", timeout=5000) == "true") != enabled:
        await human.click(switch)
    await page.get_by_role("textbox", name=AGENT_PROMPT if enabled else IMAGE_PROMPT).wait_for(timeout=10000)


async def _choose(page: Page, name: str, human: Human) -> None:
    text = page.get_by_text(name, exact=True)
    checked = page.get_by_role("radio", checked=True).filter(has=text)
    if not await checked.is_visible():
        await human.click(page.get_by_role("radio").filter(has=text), timeout=SETTINGS_TIMEOUT, force=True)
    await checked.wait_for(timeout=SETTINGS_TIMEOUT)


async def _open_image_settings(page: Page, human: Human) -> None:
    image_option = page.get_by_role("radio").filter(has=page.get_by_text("图片", exact=True))
    if not await image_option.is_visible():
        await human.click(page.get_by_role("button", name="设置触发器"), timeout=SETTINGS_TIMEOUT, force=True)
    await _choose(page, "图片", human)


def _clean_model_name(label: str) -> str:
    return " ".join(re.sub(r"🍌|arrow_drop_down", "", label).split())


async def _read_visible_thinking(page: Page) -> bool:
    high_radio = page.get_by_role("radio").filter(has=page.get_by_text("高", exact=True)).first
    try:
        return bool(await high_radio.count() and await high_radio.is_visible())
    except BrowserError:
        return False


async def _read_visible_resolution(page: Page) -> bool:
    res_radio = page.get_by_role("radio").filter(has=page.get_by_text("1K", exact=True)).first
    try:
        return bool(await res_radio.count() and await res_radio.is_visible())
    except BrowserError:
        return False


async def _choose_aspect(page: Page, aspect: str, human: Human) -> None:
    aspect_btn = page.get_by_role("button", name=re.compile(r"^宽高比"))
    if await aspect_btn.count() and await aspect_btn.first.is_visible():
        btn = aspect_btn.first
        aria = await btn.get_attribute("aria-label") or ""
        text = await btn.inner_text(timeout=SETTINGS_TIMEOUT)
        pattern = re.compile(rf"(?<!\d){re.escape(aspect)}(?!\d)")
        if pattern.search(f"{aria} {text}"):
            return
        await human.click(btn, timeout=SETTINGS_TIMEOUT, force=True)
        option = page.get_by_role("menuitemradio").filter(has=page.get_by_text(aspect, exact=True)).first
        if not await option.count():
            option = page.get_by_role("menuitemradio", name=re.compile(rf"^{re.escape(aspect)}(?:\s|$)")).first
        await option.click(timeout=SETTINGS_TIMEOUT)
        await _open_image_settings(page, human)
        aria = await btn.get_attribute("aria-label") or ""
        text = await btn.inner_text(timeout=SETTINGS_TIMEOUT)
        if not pattern.search(f"{aria} {text}"):
            raise ValueError(f"实际比例是 {_clean_model_name(text) or aria}")
        return
    await _choose(page, aspect, human)


async def prepare_image(page: Page, settings: dict, human: Human) -> dict:
    model = page.get_by_role("button", name="选择模型系列")
    target = settings["model"]
    step = "打开图片设置"
    try:
        await _open_image_settings(page, human)

        async def shown() -> str:
            label = await model.inner_text(timeout=SETTINGS_TIMEOUT)
            return _clean_model_name(label)

        step = "读取当前图片模型"
        current = await shown()
        log(f"image model: current={current}, requested={target}")
        live_models: list[str] = []
        if current != target:
            step = f"切换图片模型到 {target}"
            await human.click(model, timeout=SETTINGS_TIMEOUT, force=True)
            await page.get_by_role("menuitem").first.wait_for(timeout=SETTINGS_TIMEOUT)
            live_models = [_clean_model_name(t) for t in await page.get_by_role("menuitem").all_inner_texts()]
            live_models = [m for m in live_models if m]
            if target not in live_models:
                if live_models:
                    save_catalog(live_models)
                await page.keyboard.press("Escape")
                raise ValueError(f"未找到模型 {target}，当前 Flow 可用：{', '.join(live_models)}")
            option = re.compile(rf"^(?:🍌\s*)?{re.escape(target)}$")
            await page.get_by_role("menuitem", name=option).click(timeout=SETTINGS_TIMEOUT)
            # Flow can close the settings popover after applying a model.
            await _open_image_settings(page, human)
            current = await shown()
            if current != target:
                raise ValueError(f"实际模型是 {current}")
        step = "设置图片比例、思考等级和数量"
        has_thinking = await _prepare_image_choices(page, settings, human)
        if live_models:
            save_catalog(
                [{"name": m, "thinking": has_thinking if m == current else None} for m in live_models],
                current_model=current,
            )
        else:
            existing = load_catalog()
            if not CATALOG_PATH.is_file() or current not in [m.name for m in existing.models]:
                merged = [m.model_dump() for m in existing.models]
                if all(m["name"] != current for m in merged):
                    merged.append({"name": current, "thinking": has_thinking})
                save_catalog(merged, current_model=current)
        try:
            cost_text = await page.get_by_text(re.compile("生成将消耗")).first.inner_text(timeout=3000)
        except BrowserError:
            cost_text = ""
        m = re.search(r"([\d,]+)\s*个点数", cost_text or "")
        cost = int(m.group(1).replace(",", "")) if m else None
        await page.keyboard.press("Escape")
        return {"ok": True, "settings": settings, "cost": cost}
    except (BrowserError, ValueError) as e:
        return {"ok": False, "code": "SETTINGS", "error": f"{step}：{str(e).splitlines()[0]}"}


async def _prepare_image_choices(page: Page, settings: dict, human: Human) -> bool:
    if settings.get("resolution") and await _read_visible_resolution(page):
        await _choose(page, settings["resolution"], human)
    has_thinking = await _read_visible_thinking(page)
    if has_thinking and settings.get("thinking"):
        if await page.get_by_text("付费方案专属", exact=True).is_visible():
            raise ValueError("当前 Flow 账号不支持设置思考等级")
        await _choose(page, settings["thinking"], human)
    await _choose_aspect(page, settings["aspect"], human)
    await _choose(page, f"x{settings['count']}", human)
    return has_thinking


async def sync_image_models(page: Page, human: Human) -> dict:
    await _open_image_settings(page, human)
    model_btn = page.get_by_role("button", name="选择模型系列")

    async def shown() -> str:
        return _clean_model_name(await model_btn.inner_text(timeout=SETTINGS_TIMEOUT))

    original = await shown()
    await human.click(model_btn, timeout=SETTINGS_TIMEOUT, force=True)
    await page.get_by_role("menuitem").first.wait_for(timeout=SETTINGS_TIMEOUT)
    raw_items = await page.get_by_role("menuitem").all_inner_texts()
    live_models: list[str] = []
    for raw in raw_items:
        cleaned = _clean_model_name(raw)
        if cleaned and cleaned not in live_models:
            live_models.append(cleaned)
    await page.keyboard.press("Escape")
    if not live_models:
        raise FlowError("SETTINGS", "未读取到任何 Flow 图片模型")

    probed: list[dict] = []
    try:
        await _open_image_settings(page, human)
        for name in live_models:
            if await shown() != name:
                await human.click(model_btn, timeout=SETTINGS_TIMEOUT, force=True)
                option = re.compile(rf"^(?:🍌\s*)?{re.escape(name)}$")
                await page.get_by_role("menuitem", name=option).click(timeout=SETTINGS_TIMEOUT)
                await _open_image_settings(page, human)
            probed.append({"name": name, "thinking": await _read_visible_thinking(page)})
    finally:
        try:
            await _open_image_settings(page, human)
            if original and original in live_models and await shown() != original:
                await human.click(model_btn, timeout=SETTINGS_TIMEOUT, force=True)
                option = re.compile(rf"^(?:🍌\s*)?{re.escape(original)}$")
                await page.get_by_role("menuitem", name=option).click(timeout=SETTINGS_TIMEOUT)
            await page.keyboard.press("Escape")
        except Exception:
            pass

    catalog = save_catalog(probed, current_model=original)
    return {"ok": True, "catalog": catalog.model_dump()}


async def prepare_agent_image(page: Page, settings: dict, human: Human) -> dict:
    try:
        await human.click(page.get_by_role("button", name="智能体设置", exact=True))
        await human.click(page.get_by_role("button", name=re.compile(r"^图片默认设置")))
        name = re.compile(rf"(?:🍌\s*)?{re.escape(settings['model'])}$")
        radio = page.get_by_role("radio", name=name)
        if not await radio.is_checked():
            await human.click(radio)
        await page.get_by_role("radio", name=name, checked=True).wait_for(timeout=5000)
        await _prepare_image_choices(page, settings, human)
        back = page.get_by_role("button", name="返回", exact=True)
        await human.click(back)
        await page.get_by_role("heading", name="智能体设置", exact=True).wait_for(timeout=5000)
        await human.click(back)
        await page.get_by_role("textbox", name=AGENT_PROMPT).wait_for(timeout=5000)
        return {"ok": True, "settings": settings, "cost": None}
    except Exception as e:
        return {"ok": False, "code": "SETTINGS", "error": str(e).splitlines()[0]}


async def read_tiles(page: Page) -> list[dict]:
    return await page.locator("flow-grid-tile-container").evaluate_all("""tiles => tiles.map(tile => {
        const img = tile.querySelector('flow-image-tile img.image[src]');
        return { id: img ? new URL(img.src).pathname : null, label: tile.getAttribute('aria-label'), text: tile.innerText.trim() };
    })""")


async def wait_for_images(page: Page, count: int, submit, baseline, timeout_ms: int = 8 * 60 * 1000, *, agent: bool = False) -> dict:
    """Waits for the image generation result.

    Flow prepends a finished generation to the top of the grid, so the result is
    "the first `count` tiles with an image once the top tile id has changed".  Tile
    diffing against a baseline is not reliable (the grid lazy-loads older tiles);
    the generation RPC's signed URLs are not reliable either (they expire / are
    escaped differently).  The top-of-grid rule matches what the UI shows.
    """
    before = baseline if baseline is not None else await read_tiles(page)
    before_top = before[0].get("id") if before else None
    before_ids = {t["id"] for t in before if t.get("id")}
    known_errors = {f"{t.get('label', '')}\0{t.get('text', '')}" for t in before
                    if not t.get("id") and re.search(r"失败|无法生成|failed|error|异常活动", t.get("text", ""), re.I)}
    await submit()
    end = time.time() + timeout_ms / 1000
    errors: list[str] = []
    while time.time() < end:
        await page.wait_for_timeout(1500)
        tiles = await read_tiles(page)
        top = tiles[0] if tiles else None
        ids = [t["id"] for t in tiles if t.get("id")]
        first_old = next((i for i, image_id in enumerate(ids) if image_id in before_ids), len(ids))
        new_ids = ids[:first_old]
        if top and top.get("id") and top.get("id") != before_top and len(new_ids) >= count:
            return {"ok": True, "ids": new_ids[:count], "failed": 0}
        errors = []
        for tile in tiles:
            if not tile.get("id") and re.search(r"失败|无法生成|failed|error|异常活动", tile.get("text", ""), re.I) \
                    and f"{tile.get('label', '')}\0{tile.get('text', '')}" not in known_errors:
                errors.append(tile.get("text", ""))
        if errors:
            break
    if errors:
        return {"ok": False, "code": "FAILED", "error": errors[0]}
    return {"ok": False, "code": "TIMEOUT", "error": "等待 Flow Agent 返图超时，请检查 Flow 窗口是否还在等待生成确认" if agent else "timeout waiting for Flow images"}


def _needle(title: str) -> str:
    """The searchable asset name from an asset-item title block (the .png line, extension stripped)."""
    bits = [s.strip() for s in str(title).splitlines() if s.strip()]
    pick = next((b for b in bits if re.search(r"\.(png|jpe?g|webp)$", b, re.I)), None)
    if pick is None:
        pick = max(bits, key=len) if bits else str(title)
    return re.sub(r"\.(png|jpe?g|webp)$", "", pick, flags=re.I)


async def upload_reference(page: Page, image: str, account: str, project: str, navigate: bool,
                           image_job: bool, human: Human, *, agent: bool = False) -> str:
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
            await page.get_by_role("textbox", name=re.compile(f"{IMAGE_PROMPT[:-1]}|{AGENT_PROMPT}")).wait_for(timeout=60000)
        except Exception:
            if re.search(r"accounts\.google\.com|signin", page.url):
                raise FlowError("LOGIN", "redirected to sign-in: " + page.url[:80])
            if await page.get_by_text(re.compile("找不到项目|Project not found")).count():
                raise FlowError("PROJECT", f"project not found: {project}")
            raise FlowError("NETWORK", "the project page did not show its prompt box: " + page.url[:80])
        if image_job:
            await set_agent_mode(page, agent, human)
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


async def pick_reference(page: Page, needle: str, *, agent: bool = False) -> None:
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
    if agent:
        await page.get_by_role("button", name="添加到提示", exact=True).click(timeout=8000)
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


def _full_res_image_candidates(src: str) -> list[str]:
    """Return Flow ASB URL candidates in preference order: 2K lossless PNG (=s0-rp), full-res (=s0), then raw src."""
    if not re.search(r"=[^/?]+(?=$|\?)", src):
        return [src]
    png_2k = re.sub(r"=[^/?]+(?=$|\?)", "=s0-rp", src, count=1)
    full_raw = re.sub(r"=[^/?]+(?=$|\?)", "=s0", src, count=1)
    return list(dict.fromkeys([png_2k, full_raw, src]))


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
    body: bytes | None = None
    ext: str | None = None
    last_ctype = ""
    for candidate in _full_res_image_candidates(src):
        resp = await page.request.get(candidate, timeout=60000)
        if not resp.ok:
            continue
        ctype = (resp.headers.get("content-type", "") or "").split(";")[0]
        cand_ext = {"image/png": ".png", "image/jpeg": ".jpg", "image/webp": ".webp"}.get(ctype)
        if not cand_ext:
            last_ctype = ctype
            continue
        body = await resp.body()
        ext = cand_ext
        break
    if body is None or ext is None:
        if last_ctype:
            raise FlowError("DOWNLOAD", f"unexpected Flow image format: {last_ctype}")
        raise FlowError("DOWNLOAD", "Flow did not return the image")
    with Image.open(io.BytesIO(body)) as im:
        w, h = im.size
    out = str(Path(out).with_suffix(ext))
    Path(out).parent.mkdir(parents=True, exist_ok=True)
    Path(out).write_bytes(body)
    log(f"saved {out} ({w}x{h}, {len(body)} bytes)")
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
