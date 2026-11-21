"""Human-like pointer and keyboard input (bezier mouse path, randomized typing cadence)."""
from __future__ import annotations

import asyncio
import random


class Human:
    def __init__(self, page):
        self.page = page
        self.x = random.randint(180, 560)
        self.y = random.randint(140, 420)

    async def move_to(self, x: float, y: float) -> None:
        sx, sy = self.x, self.y
        cx1 = sx + (x - sx) * 0.3 + random.randint(-70, 70)
        cy1 = sy + (y - sy) * 0.3 + random.randint(-70, 70)
        cx2 = sx + (x - sx) * 0.7 + random.randint(-70, 70)
        cy2 = sy + (y - sy) * 0.7 + random.randint(-70, 70)
        steps = random.randint(16, 32)
        for i in range(steps + 1):
            t = i / steps
            bx = (1 - t) ** 3 * sx + 3 * (1 - t) ** 2 * t * cx1 + 3 * (1 - t) * t * t * cx2 + t**3 * x
            by = (1 - t) ** 3 * sy + 3 * (1 - t) ** 2 * t * cy1 + 3 * (1 - t) * t * t * cy2 + t**3 * y
            await self.page.mouse.move(bx, by)
            await asyncio.sleep(random.uniform(0.004, 0.017))
        self.x, self.y = x, y

    async def click_xy(self, x: float, y: float) -> None:
        await self.move_to(x, y)
        await asyncio.sleep(random.uniform(0.06, 0.18))
        await self.page.mouse.down()
        await asyncio.sleep(random.uniform(0.06, 0.14))
        await self.page.mouse.up()

    async def click(self, locator, timeout: int = 15000, force: bool = False) -> None:
        """Clicks a locator like a person: waits, moves along a curve, presses and releases."""
        try:
            await locator.wait_for(state="visible", timeout=timeout)
            box = await locator.bounding_box()
        except Exception:
            box = None
        if not box:
            await locator.click(force=force, timeout=timeout)
            return
        x = box["x"] + box["width"] * random.uniform(0.3, 0.7)
        y = box["y"] + box["height"] * random.uniform(0.3, 0.7)
        await self.click_xy(x, y)

    async def type_text(self, text: str) -> None:
        # A newline must never be a bare Enter: Flow's prompt box submits on Enter.
        # Shift+Enter inserts a line break only.
        lines = text.split("\n")
        for i, line in enumerate(lines):
            for ch in line:
                await self.page.keyboard.type(ch)
                await asyncio.sleep(random.uniform(0.03, 0.12))
                if random.random() < 0.04:
                    await asyncio.sleep(random.uniform(0.15, 0.4))
            if i < len(lines) - 1:
                await self.page.keyboard.press("Shift+Enter")
                await asyncio.sleep(random.uniform(0.12, 0.28))

    async def fill(self, locator, text: str) -> None:
        await self.click(locator)
        await asyncio.sleep(random.uniform(0.2, 0.5))
        await self.page.keyboard.press("Control+A")
        await self.page.keyboard.press("Delete")
        await asyncio.sleep(0.2)
        await self.type_text(text)


async def jitter(a: float = 0.2, b: float = 0.7) -> None:
    await asyncio.sleep(random.uniform(a, b))
