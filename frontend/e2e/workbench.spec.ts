import { expect, test, type Locator, type Page } from '@playwright/test'
import { execFileSync } from 'node:child_process'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

async function downloadCharacter(page: Page, cid: string, clip: string) {
  await page.getByLabel('流程').getByRole('button', { name: /资产包/ }).click()
  const link = page.getByRole('link', { name: '下载当前角色' })
  await expect(link).toHaveAttribute('href', `/api/projects/e2e/export/pack?character=${cid}`)
  const [download] = await Promise.all([page.waitForEvent('download'), link.click()])
  const file = await download.path()
  const manifest = execFileSync('python', ['-c',
    'import sys,zipfile; sys.stdout.buffer.write(zipfile.ZipFile(sys.argv[1]).read(sys.argv[2]))',
    file, `${cid}/${clip}.pixelpipe.json`], { encoding: 'utf8' })
  return JSON.parse(manifest)
}

// Full review flow against the isolated e2e backend (no image generation, no quota).
const REPO = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const BENCH = path.join(REPO, 'backend/tests/fixtures/bench_walk_s_raw.png')
const FZ2 = path.join(REPO, 'backend/tests/fixtures/fz2_walk_s_raw.png')
const HUMAN = '1,3,6,4,8,5,2,7'

async function drag(page: Page, from: Locator, to: Locator) {
  const a = (await from.boundingBox())!
  const b = (await to.boundingBox())!
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2)
  await page.mouse.down()
  await page.mouse.move(a.x + a.width / 2 + 12, a.y + a.height / 2, { steps: 3 }) // pass the 4px activation distance
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2, { steps: 15 })
  await page.mouse.up()
  await page.waitForTimeout(350) // let the drop animation finish before the next drag
}

/** Drop a pool frame after the last slot (empty space in the order zone) = append. */
async function dragToEnd(page: Page, from: Locator, dialog: Locator) {
  const zone = (await dialog.getByTestId('order-zone').boundingBox())!
  const slots = dialog.getByTestId('order-slot')
  const n = await slots.count()
  const last = n ? (await slots.nth(n - 1).boundingBox())! : null
  const x = last ? Math.min(last.x + last.width + 30, zone.x + zone.width - 10) : zone.x + 40
  const y = last ? last.y + last.height / 2 : zone.y + zone.height / 2
  const a = (await from.boundingBox())!
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2)
  await page.mouse.down()
  await page.mouse.move(a.x + a.width / 2 + 12, a.y + a.height / 2, { steps: 3 })
  await page.mouse.move(x, y, { steps: 15 })
  await page.mouse.up()
  await page.waitForTimeout(350) // let the drop animation finish before the next drag
}

const orderOf = (page: Page) =>
  page.getByTestId('order-slot').evaluateAll(els => els.map(e => (e as HTMLElement).dataset.frame).join(','))

/** Assets only come out of the roster: reserve one there (fake Agent reads `名称（id/category）：idea`), approve, then build it as a draft. */
async function fromRoster(page: Page, line: string, name: string, template: string) {
  await page.goto('/p/e2e/roster')
  await page.getByRole('button', { name: /创建资产/ }).click()   // the roster is a step flow; adding lives in the last step
  await page.getByRole('button', { name: '追加资产' }).click()
  await page.getByRole('textbox', { name: '追加什么' }).fill(line)
  await page.getByRole('button', { name: '让 Agent 起草追加方案' }).click()
  const dialog = page.getByTestId('proposal-dialog')
  await dialog.getByRole('button', { name: '采用并落库' }).click()
  await expect(dialog.getByText('已落库', { exact: true })).toBeVisible()
  await dialog.getByRole('button', { name: '关闭' }).click()
  const pick = page.getByRole('checkbox', { name: `选择 ${name}` })
  const entry = page.getByTestId('roster-entry').filter({ has: pick })
  await entry.getByLabel('资产模板').selectOption({ label: template })
  await expect(entry.getByLabel('资产模板')).toHaveValue(/.+/)
  // the roster UI has one button (build + confirm + draw sheets); these flows start from a draft character, so build it through the API
  const rows: { id: string; name: string }[] = await (await page.request.get('/api/projects/e2e/roster')).json()
  await page.request.post('/api/projects/e2e/roster/build', { data: { ids: [rows.find(r => r.name === name)!.id], confirm: false } })
  await page.reload()
  // built: the name turns into a link to the asset (and the checkbox goes away)
  const built = page.getByTestId('roster-entry').filter({ has: page.getByRole('link', { name, exact: true }) })
  await expect(built).toHaveAttribute('data-stage', 'confirmed')
  await built.getByRole('link', { name, exact: true }).click()
}

const card = (page: Page, id: number) => page.getByTestId('candidate-tile').filter({ has: page.getByText(`#${id}`, { exact: true }) })
async function editOrder(page: Page, id: number) {
  await card(page, id).getByRole('button', { name: '调整' }).click()
  await page.getByRole('menuitem', { name: '帧序' }).click()
}

test('character flow: template → bible → matrix cell → import → order editor (dnd) → review inbox → export', async ({ page, request }) => {
  await page.goto('/')
  await expect(page).toHaveURL(/\/p\/e2e$/)
  await expect(page.getByRole('heading', { name: 'E2E 测试项目' })).toBeVisible()

  // no direct creation: the sidebar only points at the roster
  await expect(page.getByRole('button', { name: '新建资产' })).toHaveCount(0)
  await expect(page.getByTestId('sidebar-roster-link')).toBeVisible()
  // a new character reserved in the roster from the "主要角色" template expands into a 32-cell matrix
  await fromRoster(page, '法师（mage）：young academy mage in a blue robe', '法师', '主要角色')
  await expect(page).toHaveURL(/\/p\/e2e\/c\/mage$/)
  await expect(page.getByRole('heading', { name: /法师/ })).toBeVisible()
  // step ① shows only the design sheets; the step bar opens the four views (4) and the motion matrix (28)
  await expect(page.getByText(/还没有设计稿/)).toBeVisible()
  await expect(page.getByTestId('matrix-cell')).toHaveCount(0)
  const steps = page.getByLabel('流程')
  await steps.getByRole('button', { name: /四面/ }).click()
  await expect(page.locator('[data-testid=matrix-cell][data-status=empty]')).toHaveCount(4)
  await steps.getByRole('button', { name: /动作/ }).click()
  await expect(page.locator('[data-testid=matrix-cell][data-status=empty]')).toHaveCount(28)
  await expect(page.getByText('已采用 0/28')).toBeVisible()

  // ① text setting: the world text is the preset prompt; sheets can be drawn straight away
  await steps.getByRole('button', { name: /设计稿/ }).click()
  await expect(page.getByText('young academy mage in a blue robe').first()).toBeVisible()
  await expect(page.getByRole('button', { name: /^生成 \d+ 张/ })).toBeEnabled()
  await steps.getByRole('button', { name: /动作/ }).click()

  // ② open a cell (walk · 正面) and import two existing sheets (no quota)
  // a cell is picked in place (active, 候选 tab); the full candidate wall is one link away
  const walkCell = page.getByRole('button', { name: '行走 · 正面：未开始' })
  await walkCell.click()
  await expect(walkCell).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByTestId('active-cell')).toHaveText('行走 · 正面')
  await page.getByRole('link', { name: '完整候选墙' }).click()
  await expect(page).toHaveURL(/\/p\/e2e\/spec\/\d+$/)
  const sid = Number(page.url().split('/').pop())
  await expect(page.getByRole('heading', { name: /行走 · 南/ })).toBeVisible()

  // the UI has no import entry any more: seed two existing sheets through the API (no quota)
  for (const [i, p] of [BENCH, FZ2].entries()) {
    await request.post(`http://127.0.0.1:8010/api/projects/e2e/specs/${sid}/import`, { data: { path: p } })
    await page.reload()
    await expect(card(page, i + 1)).toBeVisible()
  }
  await expect(card(page, 1).getByText('通过', { exact: true }).first()).toBeVisible()
  // fz2 is the weaker sheet: with today's gates it is flagged 需看 (it was 不通过 before the grid gate was calibrated) - either way not a pass
  await expect(card(page, 2).getByText(/^(需看|不通过)$/).first()).toBeVisible()
  await expect(card(page, 2).getByText('通过', { exact: true })).toHaveCount(0)
  await expect(card(page, 1).getByTestId('pixel-player')).toBeVisible()
  // anchor cell with no anchor yet: approving on the wall means picking the identity anchor
  await expect(card(page, 1).getByRole('button', { name: '设为身份锚' })).toBeVisible()

  // order editor: deep link, clear, drag pool frames in, reorder, remove, save
  await editOrder(page, 1)
  await expect(page).toHaveURL(/edit=1/)
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText('候选 #1 · 动画编辑')).toBeVisible()
  await dialog.getByRole('button', { name: '清空' }).click()
  expect(await orderOf(page)).toBe('')

  const pool = (f: number) => dialog.locator(`[data-testid=pool-frame][data-frame="${f}"]`)
  for (const f of HUMAN.split(',').map(Number)) await dragToEnd(page, pool(f), dialog)
  expect(await orderOf(page)).toBe(HUMAN)

  // reorder with the toolbar buttons (keyboard path: Tab to the button, Enter)
  const slots = dialog.getByTestId('order-slot')
  const btn = dialog.getByRole('button', { name: '左移第 8 位（帧 7）', exact: true })
  await btn.focus()
  await page.keyboard.press('Enter')
  expect(await orderOf(page)).toBe('1,3,6,4,8,5,7,2')
  for (let pos = 7; pos >= 2; pos--) await dialog.getByRole('button', { name: `左移第 ${pos} 位（帧 7）`, exact: true }).click()
  expect(await orderOf(page)).toBe('7,1,3,6,4,8,5,2')
  for (let pos = 1; pos <= 7; pos++) await dialog.getByRole('button', { name: `右移第 ${pos} 位（帧 7）`, exact: true }).click()
  expect(await orderOf(page)).toBe(HUMAN)

  // mouse drag within the order: first slot onto the third (sortable)
  await drag(page, slots.nth(0), slots.nth(2))
  expect(await orderOf(page)).toBe('3,6,1,4,8,5,2,7')
  await drag(page, slots.nth(2), slots.nth(0))
  expect(await orderOf(page)).toBe(HUMAN)

  // click appends; dragging a slot back to the pool removes it; the x button removes too
  await pool(5).click()
  expect(await orderOf(page)).toBe(`${HUMAN},5`)
  await drag(page, slots.last(), dialog.getByTestId('pool-zone'))
  expect(await orderOf(page)).toBe(HUMAN)
  await pool(5).click()
  await slots.last().hover()
  await dialog.getByRole('button', { name: '删除第 5 帧', exact: true }).last().click()
  expect(await orderOf(page)).toBe(HUMAN)

  await dialog.getByRole('button', { name: /保存 8 帧/ }).click()
  await expect(dialog).toBeHidden()
  await expect(page).not.toHaveURL(/edit=/)
  const saved = await (await request.get(`http://127.0.0.1:8010/api/projects/e2e/specs/${sid}/candidates`)).json()
  expect(saved.find((c: { id: number }) => c.id === 1).play_order.join(',')).toBe(HUMAN)

  // animation editor, round two: per-frame duration + undo, pixel retouch, reload shows it on the originals
  await editOrder(page, 1)
  const slotMs = dialog.getByLabel('第 1 位（帧 1）时长 ms')
  await slotMs.fill('240')
  await dialog.getByRole('button', { name: '撤销', exact: true }).click()
  await expect(slotMs).toHaveValue('120')
  await slotMs.fill('240')
  await dialog.getByRole('button', { name: '播放', exact: true }).or(dialog.getByRole('button', { name: '暂停', exact: true })).first().click()
  await dialog.getByRole('tab', { name: /像素修正/ }).click()
  await dialog.getByRole('button', { name: '右移 1 像素' }).click()
  await dialog.getByTestId('retouch-canvas').click({ position: { x: 63, y: 63 } }) // pixel (10, 10)
  await dialog.getByRole('button', { name: /保存 8 帧/ }).click()
  await expect(dialog).toBeHidden()
  const edited = (await (await request.get(`http://127.0.0.1:8010/api/projects/e2e/specs/${sid}/candidates`)).json()).find((c: { id: number }) => c.id === 1)
  expect(edited.play_ms[0]).toBe(240)
  expect(edited.edits['1']).toMatchObject({ dx: 1, dy: 0, erase: [[10, 10]] })
  await editOrder(page, 1)
  await expect(dialog.getByRole('tab', { name: /像素修正 ●/ })).toBeVisible()
  await expect(dialog.getByLabel('第 1 位（帧 1）时长 ms')).toHaveValue('240')
  await dialog.getByRole('tab', { name: /像素修正/ }).click()
  await dialog.getByRole('button', { name: '复原此帧' }).click()
  await dialog.getByRole('button', { name: /保存 8 帧/ }).click()
  await expect(dialog).toBeHidden()
  const restored = (await (await request.get(`http://127.0.0.1:8010/api/projects/e2e/specs/${sid}/candidates`)).json()).find((c: { id: number }) => c.id === 1)
  expect(restored.edits).toBeNull()

  // ④ review inbox: best first; approve #1, reject #2 with a reason
  await page.getByRole('link', { name: '审核收件箱' }).click()
  await expect(page).toHaveURL(/\/p\/e2e\/review$/)
  const rc = page.getByTestId('review-card')
  await expect(rc.getByText('候选 #1 · 第 1 / 2 张')).toBeVisible()
  // an approved pick retires its cell from the inbox, so reject the spare (#2) first, then adopt #1
  await page.keyboard.press('j')
  await expect(rc.getByText('候选 #2 · 第 2 / 2 张')).toBeVisible()
  await page.keyboard.press('r')
  await rc.getByRole('button', { name: '比例不对' }).click()
  await rc.getByRole('button', { name: '确认淘汰' }).click()
  await expect(rc.getByText('候选 #1 · 第 1 / 1 张')).toBeVisible()
  await rc.getByRole('button', { name: /^采用 A/ }).click()
  await expect(page.getByText('收件箱是空的')).toBeVisible()

  // back on the character: 1/28, walk cell approved; rejection reasons became rework hints
  await page.getByRole('link', { name: '法师' }).first().click()
  await expect(page).toHaveURL(/\/p\/e2e\/c\/mage$/)
  await page.getByLabel('流程').getByRole('button', { name: /动作/ }).click()
  await expect(page.getByText('已采用 1/28')).toBeVisible()
  const anchorCell = page.getByRole('button', { name: '行走 · 正面：已采用' })
  await expect(anchorCell).toHaveAttribute('data-status', 'approved')
  await expect(anchorCell.getByTestId('pixel-player')).toBeVisible()
  const spec = await (await request.get(`http://127.0.0.1:8010/api/projects/e2e/specs/${sid}`)).json()
  expect(spec.prompt).toContain('Fix from the last review')

  const manifest = await downloadCharacter(page, 'mage', 'walk_s')
  await page.getByRole('link', { name: '全项目下载与导出详情' }).click()
  await expect(page.getByRole('link', { name: '下载整个资产包' })).toHaveAttribute('href', '/api/projects/e2e/export/pack')
  expect(manifest.cell).toEqual([64, 96])
  expect(manifest.frames).toHaveLength(8)
})

test('closed loop with simulated generation: draw → queue → review inbox → approve all → export', async ({ page, request }) => {
  await page.goto('/p/e2e')
  await expect(page.getByTestId('generation-mode')).toContainText('模拟生图')

  await fromRoster(page, '芽芽（sprout/creature）：a tiny sprout creature with two leaves', '芽芽', '小型生物')
  await expect(page).toHaveURL(/\/p\/e2e\/c\/sprout$/)
  await expect(page.getByTestId('matrix-cell')).toHaveCount(0) // step ①: design sheets only

  // ② design sheet (§23): draw two offline, pick one; animation prompts then carry the sheet as reference
  await page.getByRole('button', { name: /^生成 2 张/ }).click()
  // the sheets are reviewed in the roster overview; approve the first one through the API here
  const sheetApi = 'http://127.0.0.1:8010/api/projects/e2e/characters/sprout'
  await expect.poll(async () => ((await (await request.get(sheetApi)).json()).sheets as { status: string }[]).filter(s => s.status === 'done').length, { timeout: 60_000 }).toBe(2)
  // a sheet opens in the built-in preview, not a new tab
  await page.getByTestId('sheet-focus').getByRole('button', { name: /^设计稿 #/ }).first().click()
  await expect(page.getByRole('dialog').getByRole('img')).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  // each sheet explains where it came from: engine, time taken, the prompt
  await page.getByRole('button', { name: /^来历 设计稿 #/ }).first().click()
  await expect(page.getByTestId('origin')).toContainText('耗时')
  await expect(page.getByTestId('origin')).toContainText('我们编的提示词')
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  const first = ((await (await request.get(sheetApi)).json()).sheets as { id: number }[])[0]
  await request.post(`${sheetApi}/sheets/${first.id}/approve`)
  await page.reload() // the API approval is invisible to a page that has stopped polling (all draws are done)

  // ③ the sheet is approved: the page moves on to the motion matrix (a creature has no four views) and 填满
  await expect(page.getByTestId('matrix-cell')).toHaveCount(2)

  // ③ draw both open cells (4 each, one spec at a time): queue runs offline, cells move to 待审
  const cells = ((await (await request.get(sheetApi)).json()).cells as { spec_id: number }[])
  for (const c of cells) await request.post(`http://127.0.0.1:8010/api/projects/e2e/specs/${c.spec_id}/draw`, { data: { n: 4 } })
  await page.reload() // draws queued through the API: the page was not polling
  await expect(page.locator('[data-testid=matrix-cell][data-status=review]')).toHaveCount(2, { timeout: 180_000 })

  // ④ review inbox: Shift+A approves the best card of a cell and drops that cell's spares in one go
  await page.getByRole('link', { name: '审核收件箱' }).click()
  const rc = page.getByTestId('review-card')
  await expect(rc).toBeVisible()
  await expect(page.getByText('8 张待审')).toBeVisible()
  // short screen: the shell never scrolls, the action bar stays in view, the queue scrolls on its own
  await page.setViewportSize({ width: 1280, height: 640 })
  expect(await page.evaluate(() => document.documentElement.scrollHeight <= innerHeight)).toBe(true)
  await expect(rc.getByRole('button', { name: /^采用/ }).first()).toBeInViewport()
  await page.setViewportSize({ width: 1440, height: 960 })
  // E opens the frame editor right here; closing it keeps the inbox position
  await page.keyboard.press('e')
  const editorTitle = page.getByText(/^候选 #\d+ · 动画编辑/)
  await expect(editorTitle).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(editorTitle).toBeHidden()
  await expect(page).toHaveURL(/\/p\/e2e\/review$/)
  // the card / queue split is a draggable separator whose position is remembered
  const handle = page.locator('[data-slot=resizable-handle]')
  await expect(handle).toBeVisible()
  const before = await handle.getAttribute('aria-valuenow')
  const hb = (await handle.boundingBox())!
  await page.mouse.move(hb.x + hb.width / 2, hb.y + hb.height / 2)
  await page.mouse.down()
  await page.mouse.move(hb.x - 150, hb.y + hb.height / 2, { steps: 8 })
  await page.mouse.up()
  await expect(handle).not.toHaveAttribute('aria-valuenow', before!)
  const dragged = await handle.getAttribute('aria-valuenow')
  await page.reload()
  await expect(page.locator('[data-slot=resizable-handle]')).toHaveAttribute('aria-valuenow', dragged!) // remembered
  // filters narrow the queue; U undoes the last approval and brings the card back
  await page.getByTestId('review-filters').getByRole('button', { name: '不通过' }).click()
  // the simulated candidates may or may not include failing ones: either the queue narrows (n / 8) or every card fails (8 张待审 unchanged) or the empty state shows
  await expect(page.getByText(/张待审|没有符合筛选的候选/).first()).toBeVisible()
  await page.getByRole('button', { name: '清除筛选' }).click()
  await expect(page.getByText('8 张待审')).toBeVisible()
  await expect(rc).toBeVisible()
  await page.keyboard.press('a')
  await expect(page.getByText('4 张待审')).toBeVisible()
  await page.keyboard.press('u')
  await expect(page.getByText('8 张待审')).toBeVisible()
  for (let i = 0; i < 2; i++) {
    await expect(rc.getByText(/^(通过|需看|不通过)$/).first()).toBeVisible()
    await expect(rc.getByRole('button', { name: /采用并淘汰同格其余 3 张/ })).toBeVisible()
    await page.keyboard.press('Shift+A')
    await page.waitForTimeout(800)
  }
  await expect(page.getByText('收件箱是空的')).toBeVisible()
  await page.getByRole('button', { name: /^生物/ }).click() // sidebar groups assets by category; the creature group starts collapsed
  await page.getByRole('link', { name: '芽芽' }).first().click()
  await page.getByLabel('流程').getByRole('button', { name: /动作/ }).click()
  await expect(page.getByText('已采用 2/2')).toBeVisible()

  // candidate wall: select two, compare side by side
  await page.getByTestId('matrix-cell').first().click()
  await expect(page.getByTestId('cell-candidates').getByTestId('pixel-player').first()).toBeVisible()
  await page.getByRole('link', { name: '完整候选墙' }).click()
  await page.getByRole('checkbox', { name: /选择 #/ }).nth(0).click()
  await page.getByRole('checkbox', { name: /选择 #/ }).nth(1).click()
  await page.getByRole('button', { name: '并排对比' }).click()
  await expect(page.getByTestId('compare-cell')).toHaveCount(2)
  await page.keyboard.press('Escape')
  await page.goBack()

  const manifest = await downloadCharacter(page, 'sprout', 'move_e')
  expect(manifest.cell).toEqual([64, 64])
  expect(manifest.frames).toHaveLength(6)
})

test('command palette navigates and switches theme', async ({ page }) => {
  await page.goto('/p/e2e')
  await page.keyboard.press('Control+k')
  const palette = page.getByRole('dialog')
  await palette.getByRole('combobox').fill('法师')
  await palette.getByRole('option', { name: /^法师/ }).first().click()
  await expect(page).toHaveURL(/\/p\/e2e\/c\/mage$/)

  await page.keyboard.press('Control+k')
  await palette.getByRole('combobox').fill('法师 四面 正面')
  await palette.getByRole('option', { name: /法师.*正面/ }).first().click()
  await expect(page).toHaveURL(/\/p\/e2e\/c\/mage$/)

  await page.keyboard.press('Control+k')
  await palette.getByRole('combobox').fill('生成贴图')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('dialog', { name: '生成地表贴图' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)

  await page.keyboard.press('Control+k')
  await page.getByRole('dialog').getByRole('combobox').fill('暗色')
  await page.getByRole('option', { name: '暗色' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await page.reload()
  await expect(page.locator('html')).toHaveClass(/dark/) // remembered
})

test('world + roster: write the world → paste a setting document → entries persist → build one with its full spec', async ({ page }) => {
  // ② world
  await page.goto('/p/e2e/world')
  await page.getByLabel('上传世界观文档').setInputFiles({ name: 'world.md', mimeType: 'text/markdown', buffer: Buffer.from('# 异界\n\n回响之地，**色调偏冷**') })
  await expect(page.getByTestId('world-doc')).toHaveCount(1)
  await expect(page.getByTestId('doc-md').getByRole('heading', { name: '异界' })).toBeVisible()
  await expect(page.getByTestId('doc-md').locator('strong')).toHaveText('色调偏冷')
  // pdf is refused (roster changes are written back into the documents, so only editable formats); txt is cut into pages
  await page.getByLabel('上传世界观文档').setInputFiles('e2e/fixtures/world3.pdf')
  await expect(page.getByText('没有上传 world3.pdf')).toBeVisible()
  await expect(page.getByTestId('world-doc')).toHaveCount(1)
  await page.getByLabel('上传世界观文档').setInputFiles({ name: 'long.txt', mimeType: 'text/plain', buffer: Buffer.from(Array.from({ length: 40 }, (_, i) => `第${i}段：${'回响'.repeat(60)}`).join('\n\n')) })
  await expect(page.getByTestId('doc-page')).toHaveText(/第 1 \/ [2-9] 页/)
  await page.getByRole('button', { name: '下一页' }).click()
  await expect(page.getByTestId('doc-page')).toHaveText(/第 2 \/ [2-9] 页/)
  // ③ roster: the Agent drafts an add proposal; nothing is stored until the diff is approved
  await page.goto('/p/e2e/roster')
  await page.getByRole('button', { name: /创建资产/ }).click()   // the roster is a step flow; adding lives in the last step
  await page.getByRole('button', { name: '追加资产' }).click()
  await page.getByRole('textbox', { name: '追加什么' }).fill('# 阿澈：戴护目镜的年轻机械师\n\n小团子：一只会发光的云朵生物')
  await page.getByRole('button', { name: '让 Agent 起草追加方案' }).click()
  const dialog = page.getByTestId('proposal-dialog')
  await expect(dialog.getByText('待审核')).toBeVisible()
  // left the roster changes, right the world document they rewrite (the biggest one carries the catalogue)
  await expect(dialog.getByTestId('stat-add')).toContainText('2')
  const file = dialog.getByTestId('proposal-diff-file')
  await expect(file).toHaveCount(1)
  await expect(file).toContainText('long.txt')
  await expect(file.locator('tr[data-sign=add]', { hasText: '阿澈：戴护目镜的年轻机械师' })).toBeVisible()
  // picking an asset finds it in the diff
  await dialog.getByTestId('proposal-item').filter({ hasText: '小团子' }).getByRole('button').click()
  await expect(dialog.getByTestId('diff-focus')).toContainText('1 / 2 处')
  // the preview renders the document after the change, marks what is new, and finds the picked asset there too
  await dialog.getByTestId('pane-preview').click()
  const preview = dialog.getByTestId('preview-body')
  await expect(preview.locator('.pp-chg', { hasText: '戴护目镜的年轻机械师' }).first()).toBeVisible()
  await expect(preview.locator('mark.pp-hit', { hasText: '小团子' }).first()).toBeVisible()
  await expect(dialog.getByTestId('preview-nav')).toContainText('「小团子」')
  await dialog.getByTestId('pane-diff').click()
  // earlier tests reserved their own assets here; look only at this test's two
  const entries = page.getByTestId('roster-entry').filter({
    has: page.getByRole('checkbox', { name: /^选择 (阿澈|小团子)$/ }).or(page.getByRole('link', { name: /^(阿澈|小团子)$/ })),
  })
  await expect(entries).toHaveCount(0)
  await dialog.getByRole('button', { name: '采用并落库' }).click()
  await expect(dialog.getByText('已落库', { exact: true })).toBeVisible()
  await dialog.getByRole('button', { name: '关闭' }).click()
  await expect(entries).toHaveCount(2)
  await expect(entries.first().getByLabel('名称')).toHaveValue('阿澈')
  await expect(entries.first().getByText('人物', { exact: true })).toBeVisible()
  await entries.first().getByText('设定原文').click()
  await expect(entries.first().getByText('戴护目镜的年轻机械师').last()).toBeVisible()

  // deleting also goes through the Agent: the proposal can be rolled back from the history
  await entries.nth(1).getByRole('button', { name: /^删除/ }).click()
  await expect(dialog.getByTestId('stat-remove')).toContainText('1')
  await dialog.getByRole('button', { name: '采用并落库' }).click()
  await dialog.getByRole('button', { name: '关闭' }).click()
  await expect(entries).toHaveCount(1)
  await page.getByRole('button', { name: /分析并审核世界观/ }).click()
  await page.getByRole('button', { name: /修改记录/ }).click()
  await page.getByTestId('proposal-history').getByRole('button', { name: '回滚' }).click()
  await page.getByRole('button', { name: /创建资产/ }).click()
  await expect(entries).toHaveCount(2)
  await page.getByRole('button', { name: '资产档案' }).click()
  await expect(page.getByTestId('catalog-md')).toContainText('小团子')
  await page.keyboard.press('Escape')
  // the document on the world page now carries the new passage (its preview reloads after the change)
  await page.goto('/p/e2e/world')
  await page.getByTestId('world-doc').filter({ hasText: 'long.txt' }).getByRole('button').first().click()
  await expect(page.getByTestId('doc-page')).toHaveText(/第 1 \//)
  while (await page.getByRole('button', { name: '下一页' }).isEnabled()) await page.getByRole('button', { name: '下一页' }).click()
  await expect(page.getByTestId('doc-preview')).toContainText('阿澈：戴护目镜的年轻机械师')
  await expect(page.getByTestId('doc-preview')).toContainText('- 小团子（')
  await page.goto('/p/e2e/roster')

  // entries survive a reload (persisted), then one is built straight into a confirmed character
  await page.reload()
  await expect(entries).toHaveCount(2)
  await entries.first().getByRole('checkbox').click()
  await page.locator('aside').getByRole('button', { name: '创建所选', exact: true }).click()
  await expect(entries.first()).toHaveAttribute('data-stage', 'confirmed')
  await expect(entries.nth(1)).toHaveAttribute('data-stage', 'new')

  // ④ the entry links to its character, whose page still shows the roster source
  await entries.first().getByRole('link', { name: '阿澈' }).click()
  await expect(page).toHaveURL(/\/p\/e2e\/c\/[a-z0-9_]+$/)
  await expect(page.getByRole('heading', { name: /阿澈/ })).toBeVisible()
  await expect(page.getByText('资产原文（预置提示词）')).toBeAttached()
})

test('workflow overview: nodes render with state, and clicking one opens its page', async ({ page }) => {
  await page.goto('/p/e2e')
  await page.getByRole('link', { name: '流程总览' }).click()
  await expect(page).toHaveURL(/\/p\/e2e\/workflow$/)
  // the real endpoint: one node per production stage, in order
  await expect(page.getByTestId('workflow-node')).toHaveCount(7)
  await expect(page.locator('[data-node=world]')).toBeVisible()
  await expect(page.locator('[data-node=review]')).toBeVisible()
  if (process.env.WF_SHOTS) await page.screenshot({ path: path.join(process.env.WF_SHOTS, `wf-${page.viewportSize()!.width}-${await page.evaluate(() => document.documentElement.classList.contains('dark') ? 'dark' : 'light')}.png`) })
  await page.locator('[data-node=review]').click()
  await expect(page).toHaveURL(/\/p\/e2e\/review$/)
})
