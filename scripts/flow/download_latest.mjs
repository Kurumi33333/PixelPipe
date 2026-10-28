import { openFlow } from './session.mjs'
const ctx = await openFlow({ headless: true })
const page = ctx.pages()[0] ?? await ctx.newPage()
await page.setViewportSize({ width: 756, height: 801 })
await page.goto('https://flow.google.com/project/e0280f9c-0688-457a-b9cf-dcc020d8c62e', { waitUntil: 'domcontentloaded' })
await page.waitForTimeout(8000)
const tile = page.getByRole('button', { name: /Character walking in place pixel/ }).first()
await tile.hover()
await page.waitForTimeout(800)
await page.screenshot({ path: 'scripts/flow/d3b.png' })
await page.locator('button[aria-label="更多选项"]').nth(1).evaluate(b => b.click())
await page.waitForTimeout(1200)
await page.getByRole('menuitem', { name: /下载/ }).click()
await page.waitForTimeout(1200)
const [dl] = await Promise.all([
  page.waitForEvent('download', { timeout: 60000 }),
  page.getByRole('menuitem', { name: /720p/ }).click(),
])
await dl.saveAs('projects/echo/local/flow/walk_test.mp4')
console.log('saved', dl.suggestedFilename())
await ctx.close()
