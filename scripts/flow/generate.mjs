// Prepares one video generation up to (not including) the Generate click; screenshots each step.
import { openFlow } from './session.mjs'
import path from 'node:path'
const IMG = path.resolve('projects/echo/assets/approved/human_adventurer/view_e_ref.png')
const ctx = await openFlow({ headless: true })
const page = ctx.pages()[0] ?? await ctx.newPage()
await page.setViewportSize({ width: 756, height: 801 })
await page.goto('https://flow.google.com/project/e0280f9c-0688-457a-b9cf-dcc020d8c62e', { waitUntil: 'domcontentloaded' })
await page.waitForTimeout(7000)
const shot = n => page.screenshot({ path: `scripts/flow/g${n}.png` })
async function applySettings() {
await page.getByText(/Nano Banana|视频 · /).first().click()
await page.waitForTimeout(600)
await page.getByText('视频', { exact: true }).last().click()
await page.waitForTimeout(800)
await page.getByText('素材', { exact: true }).last().click().catch(() => {})
await page.getByText('720p', { exact: true }).click()
await page.getByText('4 秒', { exact: true }).click({ timeout: 3000 }).catch(() => {})   // fixed to the reference video's length once a video is attached
await page.getByText('x1', { exact: true }).click()
  await shot(1)
  await page.keyboard.press('Escape')
}
await applySettings()
// upload the first-frame image through the add-media dialog
await page.getByRole('button', { name: '在提示框中添加素材' }).click()
await page.waitForTimeout(1500)
if (await page.locator('button.asset-item', { hasText: 'view_e_ref.png' }).count() === 0) {
  const [chooser] = await Promise.all([
    page.waitForEvent('filechooser', { timeout: 15000 }),
    page.getByRole('button', { name: '上传媒体内容' }).click(),
  ])
  await chooser.setFiles(IMG)
  await page.waitForTimeout(8000)
}
await shot(2)
// add the first-frame image, then the motion reference video, from the project's media list
await page.locator('button.asset-item', { hasText: 'view_e_ref.png' }).first().click()
await page.waitForTimeout(1500)
await shot(3)
await page.getByRole('button', { name: '在提示框中添加素材' }).click().catch(() => {})
await page.waitForTimeout(1500)
await page.locator('button.asset-item', { hasText: 'Figure walking in place' }).first().click()
await page.waitForTimeout(1500)
const PROMPT = `A side-view walk cycle of the character in the first image. The character stays in the exact same place in the frame, walking in place facing right, in pure side profile (90 degrees), the whole time. Keep the character's design identical to the image: same face, hair, clothes, colors, proportions and the backpack. Follow the walking motion of the reference video: a natural, even, continuous loop of two full steps, the legs swinging alternately and crossing correctly, and both arms swinging alternately in opposition to the legs. The torso stays the same width and shape in every frame and never turns toward the camera. Fixed static camera, no zoom, no pan, no cut. The full body, head to feet, stays inside the frame with space around it. Flat solid magenta background, no ground, no shadow, no text. Pixel-art look: crisp, hard-edged, flat shaded, no motion blur.`
await page.getByRole('textbox', { name: '您希望创作什么？' }).fill(PROMPT)
await page.waitForTimeout(800)
await applySettings()
const pill = await page.getByText(/视频 · /).last().textContent()
console.log('settings:', pill)
await shot(4)
if (!pill.includes('720p') || !pill.includes('x1')) throw new Error('settings not applied: ' + pill)
if (process.argv.includes('--go')) {
  await page.getByRole('button', { name: '开始生成' }).click()
  console.log('submitted')
  for (let t = 1; t <= 6; t++) { await page.waitForTimeout(10000); await shot(5 + t) }
}
await ctx.close()
