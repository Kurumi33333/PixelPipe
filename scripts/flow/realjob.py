"""Python/patchright replacement for scripts/flow/realjob.mjs.

Same CLI contract: same flags, stdout's last line is the JSON verdict
({"ok": true, ...} / {"ok": false, "code": ..., "error": ...}), stderr carries
`[real HH:MM:SS] ...` progress lines (backend videojob.real_stage parses them).
"""
from __future__ import annotations

import argparse
import asyncio
import json
import os
import re
import sys
from contextlib import suppress
from pathlib import Path

from pixelpipe.flow_image_options import FlowImageOptions

REPO = Path(__file__).resolve().parents[2]
CONFIG = REPO / "projects" / "echo" / "local" / "flow-real.json"

from flowpy.session import FlowError, PROFILE, launch  # noqa: E402
from flowpy.video import download_newest, generate, log, open_project, project_url, read_balance  # noqa: E402
from flowpy.image import (AGENT_PROMPT, DEFAULT_IMAGE_COUNT, IMAGE_ASPECT, IMAGE_PROMPT,  # noqa: E402
                          pick_reference, prepare_agent_image, prepare_image, read_tiles, save_images,
                          set_agent_mode, sync_image_models, upload_reference, wait_for_images)
from flowpy.human import Human  # noqa: E402


def read_config() -> dict:
    try:
        return json.loads(CONFIG.read_text(encoding="utf-8"))
    except Exception:
        return {}


def parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(add_help=False)
    p.add_argument("--image", action="append", default=[])
    p.add_argument("--prompt")
    p.add_argument("--prompt-file")
    p.add_argument("--out")
    p.add_argument("--project")
    p.add_argument("--account")
    p.add_argument("--seconds", type=int)
    p.add_argument("--resolution", default="360p")
    p.add_argument("--aspect", default="9:16")
    p.add_argument("--model", default="Omni 1.2 Flash")
    p.add_argument("--count", type=int)
    p.add_argument("--dry", action="store_true")
    p.add_argument("--check", action="store_true")
    p.add_argument("--new-project", action="store_true")
    p.add_argument("--download-only", action="store_true")
    p.add_argument("--square-image", action="store_true")
    p.add_argument("--image-job", action="store_true")
    p.add_argument("--image-options")
    p.add_argument("--image-recover", action="store_true")
    p.add_argument("--sync-image-models", action="store_true")
    p.add_argument("--latest", action="store_true")
    p.add_argument("--nth", type=int, default=0)
    p.add_argument("--login", action="store_true")
    return p


def prompt_text(args) -> str:
    if args.prompt is not None:
        return args.prompt
    if args.prompt_file:
        return Path(args.prompt_file).read_text(encoding="utf-8")
    return ""


async def run_check() -> dict:
    cfg = read_config()
    project = cfg.get("project")
    account = str(cfg.get("account", "1"))
    sess = await launch(offscreen=True)
    try:
        page = await sess.page()
        await open_project(page, project, account)
        return {"ok": True, "attached": True, "profile": str(PROFILE), "signedIn": True}
    finally:
        await sess.close()


async def run_new_project(account: str) -> dict:
    sess = await launch()
    try:
        page = await sess.page()
        await page.goto(f"https://flow.google.com/{'' if account == '0' else f'u/{account}/'}", wait_until="domcontentloaded", timeout=60000)
        await page.get_by_role("button", name=re.compile("新建项目|New project")).first.click(timeout=30000)
        await page.wait_for_url(re.compile(r"project/[0-9a-f-]{36}"), timeout=30000)
        m = re.search(r"project/([0-9a-f-]{36})", page.url)
        if not m:
            raise FlowError("PROJECT", "no project id after new project: " + page.url)
        return {"ok": True, "project": m.group(1), "account": account}
    finally:
        await sess.close()


async def run_video(args) -> dict:
    cfg = read_config()
    account = str(args.account or os.environ.get("FLOW_U") or cfg.get("account") or "1")
    project = args.project or os.environ.get("FLOW_PROJECT") or cfg.get("project")
    if not project:
        raise FlowError("PROJECT", "no Flow project configured")
    if not args.image or not args.out:
        raise FlowError("SUBMIT", "video needs --image and --out")
    prompt = prompt_text(args).strip()
    if not prompt:
        raise FlowError("SUBMIT", "empty prompt")
    if not Path(args.image[0]).exists():
        raise FlowError("NOREF", f"image not found: {args.image[0]}")

    sess = await launch(offscreen=os.environ.get("FLOW_OFFSCREEN") == "1")
    try:
        page = await sess.page()
        await open_project(page, project, account)
        human = Human(page)
        result = await generate(page, image=args.image[0], prompt=prompt, seconds=args.seconds,
                                model=args.model, aspect=args.aspect, resolution=args.resolution,
                                dry=args.dry, human=human)
        if result.get("dry"):
            return {"ok": True, **result}
        await download_newest(page, args.out)
        return {"ok": True, "out": args.out, **result, "balance": await read_balance(page)}
    finally:
        await sess.close()


async def run_download_only(args) -> dict:
    cfg = read_config()
    account = str(args.account or cfg.get("account") or "1")
    project = args.project or cfg.get("project")
    if not args.out:
        raise FlowError("DOWNLOAD", "download-only needs --out")
    sess = await launch(offscreen=True)
    try:
        page = await sess.page()
        await open_project(page, project, account)
        await download_newest(page, args.out, args.nth)
        return {"ok": True, "out": args.out, "bytes": Path(args.out).stat().st_size}
    finally:
        await sess.close()


async def run_images(args) -> dict:
    cfg = read_config()
    account = str(args.account or os.environ.get("FLOW_U") or cfg.get("image_account") or cfg.get("account") or "1")
    project = args.project or cfg.get("image_project") or cfg.get("project")
    if not project:
        raise FlowError("PROJECT", "no image project configured")
    prompt = prompt_text(args).strip()
    if not prompt:
        raise FlowError("SUBMIT", "empty prompt")
    try:
        options = FlowImageOptions.model_validate_json(args.image_options) if args.image_options else FlowImageOptions()
    except ValueError as exc:
        raise FlowError("SETTINGS", "无效的 Flow 生图选项") from exc
    count = args.count or DEFAULT_IMAGE_COUNT
    if not 1 <= count <= 4:
        raise FlowError("SETTINGS", "image count must be 1-4")
    refs = args.image
    if not refs:
        raise FlowError("SUBMIT", "image job needs at least one --image reference")
    if not args.out:
        raise FlowError("DOWNLOAD", "image job needs --out")

    sess = await launch(offscreen=not options.agent and os.environ.get("FLOW_OFFSCREEN") == "1")
    page = None
    try:
        page = await sess.page()
        human = Human(page)
        needles = []
        for i, ref in enumerate(refs):
            needles.append(await upload_reference(page, ref, account, project, i == 0, True, human, agent=options.agent))
        await page.keyboard.press("Escape")
        settings = {**options.model_dump(), "aspect": "1:1" if args.square_image else IMAGE_ASPECT, "count": count}
        prepare = prepare_agent_image if options.agent else prepare_image
        prep = await prepare(page, settings, human)
        if not prep.get("ok"):
            raise FlowError(prep.get("code", "SETTINGS"), prep.get("error", "image preparation failed"))
        for needle in needles:
            await pick_reference(page, needle, agent=options.agent)
        attached = await page.locator("flow-image-ingredient-chip:visible").count()
        if attached < len(refs):
            raise FlowError("NOREF", f"only {attached} of {len(refs)} reference images are attached to the prompt")
        log(f"references attached: {attached}")
        baseline = await read_tiles(page)
        box = page.get_by_role("textbox", name=AGENT_PROMPT if options.agent else IMAGE_PROMPT).first
        if options.agent:
            prompt = f"请生成 {count} 张图片。每张都必须是一整张动作帧图。\n\n{prompt}"
        await human.fill(box, prompt)

        async def submit():
            log("submitting image with agent" if options.agent else "submitting image")
            await human.click(page.get_by_role("button", name="开始生成").first)

        res = await wait_for_images(page, count, submit, baseline, agent=options.agent)
        if not res.get("ok"):
            raise FlowError(res.get("code", "SUBMIT"), res.get("error", "submission failed"))
        saved, errors = await save_images(page, res["ids"], args.out)
        if not saved:
            raise FlowError("DOWNLOAD", errors[0] if errors else "could not download recovered Flow images")
        return {"ok": True, "images": saved, "settings": prep.get("settings"), "cost": prep.get("cost"), "sent_prompt": prompt,
                "failed": res.get("failed", 0) + len(errors)}
    finally:
        if options.agent and page is not None:
            with suppress(Exception):
                if await page.get_by_role("textbox", name=AGENT_PROMPT).is_visible():
                    await set_agent_mode(page, False, human)
        await sess.close()


async def run_image_recover(args) -> dict:
    cfg = read_config()
    account = str(args.account or cfg.get("image_account") or cfg.get("account") or "1")
    project = args.project or cfg.get("image_project") or cfg.get("project")
    if not args.out:
        raise FlowError("DOWNLOAD", "image recovery needs --out")
    sess = await launch(offscreen=True)
    try:
        page = await sess.page()
        human = Human(page)
        await open_project(page, project, account)
        tiles = await read_tiles(page)
        ids = [t["id"] for t in tiles if t.get("id")][: (args.count or 1)]
        if not ids:
            raise FlowError("TIMEOUT", "Flow has no visible result images to recover")
        saved, errors = await save_images(page, ids, args.out)
        return {"ok": True, "images": saved, "recovered": True, "failed": len(errors)}
    finally:
        await sess.close()


async def run_sync_image_models(args) -> dict:
    cfg = read_config()
    account = str(args.account or os.environ.get("FLOW_U") or cfg.get("image_account") or cfg.get("account") or "1")
    project = args.project or cfg.get("image_project") or cfg.get("project")
    if not project:
        raise FlowError("PROJECT", "no image project configured")
    sess = await launch(offscreen=True)
    try:
        page = await sess.page()
        human = Human(page)
        await open_project(page, project, account)
        return await sync_image_models(page, human)
    finally:
        await sess.close()


async def amain(args) -> dict:
    if args.login:
        raise FlowError("USAGE", "run scripts/flow/login.py for the one-time sign-in")
    if args.check:
        return await run_check()
    cfg = read_config()
    if args.new_project:
        return await run_new_project(str(args.account or cfg.get("account") or "1"))
    if args.download_only:
        return await run_download_only(args)
    if args.sync_image_models:
        return await run_sync_image_models(args)
    if args.image_recover:
        return await run_image_recover(args)
    if args.image_job:
        return await run_images(args)
    return await run_video(args)


def main() -> None:
    args = parser().parse_args()
    try:
        result = asyncio.run(amain(args))
        print(json.dumps(result, ensure_ascii=False))
        raise SystemExit(0)
    except FlowError as e:
        log(f"FAILED {e.code} {str(e).splitlines()[0]}")
        print(json.dumps({"ok": False, "code": e.code, "error": str(e)}, ensure_ascii=False))
        raise SystemExit(1)
    except Exception as e:  # noqa: BLE001
        log(f"FAILED ERROR {str(e).splitlines()[0]}")
        print(json.dumps({"ok": False, "code": "ERROR", "error": str(e)[:400]}, ensure_ascii=False))
        raise SystemExit(1)


if __name__ == "__main__":
    main()
