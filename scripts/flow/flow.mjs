// Google Flow automation: generate one video from a first-frame image + a motion reference video, download it.
// Every step logs one short line; any failure leaves a screenshot in projects/echo/local/flow-fail.png and throws FlowError(code).
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import crypto from 'node:crypto'
import { AsyncLocalStorage } from 'node:async_hooks'
import { openFlow, PROFILE } from './session.mjs'

export const PROJECT = process.env.FLOW_PROJECT || 'e0280f9c-0688-457a-b9cf-dcc020d8c62e'
// One job at a time across processes. In attach mode (§429) there is no profile of ours to put the lock next to: keep it beside the project.
const LOCK = (process.env.FLOW_CDP_URL ? path.join(PROFILE, 'flow-attach') : PROFILE) + '.lock'
// one log per job: server.mjs runs several jobs at once and gives each its own sink (runJob); the command line logs to stderr
const job = new AsyncLocalStorage()
const t0 = Date.now()
export const log = m => {
  const j = job.getStore()
  const line = `[flow ${((Date.now() - (j?.t0 ?? t0)) / 1000).toFixed(0).padStart(3)}s] ${m}`
  j ? j.sink(line) : console.error(line)
}
/** Runs fn with log lines going to sink (and the clock starting now). */
export const runJob = (sink, fn) => job.run({ sink, t0: Date.now() }, fn)

/** code: BUSY (profile in use) | NETWORK (flow.google.com did not load) | PROJECT (project id not found) | LOGIN (session expired) | NOREF (media not found) | SETTINGS | SUBMIT | FAILED (Flow rejected) | TIMEOUT | DOWNLOAD */
export class FlowError extends Error { constructor(code, msg) { super(msg); this.code = code } }

function lock() {
  fs.mkdirSync(path.dirname(LOCK), { recursive: true })
  try { fs.writeFileSync(LOCK, String(process.pid), { flag: 'wx' }) } catch {
    const pid = Number(fs.readFileSync(LOCK, 'utf8'))
    let alive = true
    try { process.kill(pid, 0) } catch { alive = false }
    if (alive) throw new FlowError('BUSY', `another flow job is running (pid ${pid})`)
    fs.writeFileSync(LOCK, String(process.pid))   // stale lock of a dead process
  }
}
const unlock = () => { try { fs.unlinkSync(LOCK) } catch { /* already gone */ } }

/** Runs fn(page) on the project page in a new window of ctx (a tab when ctx has no openPage); a failure leaves a screenshot (flow-fail[-tag].png). The tab is always closed. */
export async function inTab(ctx, fn, { project = PROJECT, tag = '' } = {}) {
  const page = ctx.openPage ? await ctx.openPage() : await ctx.newPage()
  page.setDefaultTimeout(15000)   // fail fast: the 30 s default made every failed step cost half a minute
  if (!ctx.openPage) await page.setViewportSize({ width: 756, height: 801 })   // a window of ours is already that size for real (session.mjs openPage)
  try {
    await openProject(page, project)
    return await fn(page)
  } catch (e) {
    const shot = path.join(path.dirname(PROFILE), `flow-fail${tag ? `-${tag}` : ''}.png`)
    await page.screenshot({ path: shot }).catch(() => {})
    // keep the failed page on screen for a few seconds, so whoever watches the window can read what Flow shows (FLOW_KEEP_ON_FAIL_S, 0 = close at once)
    await page.waitForTimeout(Number(process.env.FLOW_KEEP_ON_FAIL_S ?? 15) * 1000).catch(() => {})
    log(`FAILED ${e.code ?? ''} ${e.message.split('\n')[0]} (screenshot: ${shot})`)
    throw e
  } finally {
    await page.close().catch(() => {})
  }
}

/** Runs fn(page) in a Flow session of its own (the command line, with the server stopped); always closes the browser and releases the lock. */
export async function withFlow(fn, { headless = true, slowMo = 0, project = PROJECT } = {}) {
  lock()
  let ctx
  try {
    ctx = await openFlow({ headless, slowMo })
    return await inTab(ctx, fn, { project })
  } finally {
    await ctx?.close().catch(() => {})
    unlock()
  }
}

/** The profile lock, for server.mjs: it holds the browser open the whole time. */
export { lock, unlock }

async function openProject(page, project = PROJECT) {
  log('opening project')
  // a normal load takes ~3 s; the connection is sometimes dropped (ERR_CONNECTION_CLOSED): three tries with a growing pause
  for (let attempt = 1; ; attempt++) {
    try { await page.goto(`https://flow.google.com/project/${project}`, { waitUntil: 'domcontentloaded', timeout: 40000 }); break } catch (e) {
      if (attempt >= 3) throw new FlowError('NETWORK', `could not load flow.google.com (${e.message.split('\n')[0]})`)
      log(`load failed, retrying: ${e.message.split('\n')[0]}`)
      await page.waitForTimeout(2000 * attempt)
    }
  }
  // signed in = the prompt box is there; a redirect to Google or the landing page means the session expired
  // 60 s: with several tabs loading at once a big project takes longer than the ~3 s of a lone one
  // Flow sometimes shows a "what's new" dialog on a project's first visit; it covers the prompt box, so close it ("开始使用" / "Get started")
  const dismissing = (async () => {
    const btn = page.getByRole('dialog').getByRole('button', { name: /开始使用|Get started|Got it|知道了/ }).first()
    if (await btn.waitFor({ timeout: 6000 }).then(() => true, () => false)) { log('closing the what\'s-new dialog'); await btn.click({ timeout: 5000 }).catch(() => {}) }
  })()
  const ok = await page.getByRole('textbox', { name: '您希望创作什么？' }).waitFor({ timeout: 60000 }).then(() => true, () => false)
  await dismissing
  if (!ok) {
    if (await page.getByText(/找不到项目|Project not found/).count()) throw new FlowError('PROJECT', `project ${project} not found`)
    throw new FlowError('LOGIN', 'not signed in or project not reachable: run `node scripts/flow/login.mjs`')
  }
  log('project open')
}

/** The Flow points left, read from the account popup (the PRO badge); null when the popup does not show them. */
export async function readBalance(page) {
  await page.getByText('PRO', { exact: true }).first().click({ timeout: 5000 }).catch(() => {})
  const txt = await page.getByText(/个 Google Flow 点数/).first().textContent({ timeout: 4000 }).catch(() => '')
  await page.keyboard.press('Escape')
  const n = txt?.match(/([\d,]+)\s*个/)?.[1]
  return n ? Number(n.replace(/,/g, '')) : null
}

/** What the open settings popup says the next generation costs ("生成将消耗 7 个点数"), or null. */
const readCost = async page => Number((await page.getByText(/生成将消耗/).first().textContent({ timeout: 1500 }).catch(() => ''))?.match(/(\d+)\s*个点数/)?.[1]) || null

const settingsPill = page => page.getByText(/Nano Banana|视频 · |图片 · /).first()

/** The 时长 slider of Omni 1.2 (an <input type=range> whose label reads "N 秒"): Home, then arrow steps until the label shows the wanted seconds. */
async function setSlider(page, seconds) {
  const thumb = page.locator('input[type=range][aria-label="时长"]').first()
  if (!(await thumb.count())) { log(`duration ${seconds} s: no button and no slider found`); return }
  const shown = () => page.locator('.duration-slider-value').first().innerText().then(t => t.trim(), () => '')
  // The arrow keys sometimes did not reach the slider (the label stayed at its minimum, a 3 s clip came out): take the focus with a real click
  // on the thumb on each try, and when the label is still wrong give up before anything is submitted (SETTINGS) instead of drawing a wrong-length clip.
  for (let attempt = 1; attempt <= 3; attempt++) {
    await thumb.click({ timeout: 3000 }).catch(() => thumb.focus())
    await page.keyboard.press('Home')
    await page.waitForTimeout(200)
    for (let i = 0; i < 14 && (await shown()) !== `${seconds} 秒`; i++) { await page.keyboard.press('ArrowRight'); await page.waitForTimeout(200) }
    if ((await shown()) === `${seconds} 秒`) return
    log(`duration ${seconds} s: try ${attempt}/3 left the label at "${await shown()}"`)
  }
  throw new FlowError('SETTINGS', `duration ${seconds} s could not be set (the slider shows "${await shown()}")`)
}

/** Video, ingredients mode, the given aspect and resolution, x1 (duration follows the reference video once one is attached). Verified from the button text. */
async function applySettings(page, { seconds, model, aspect = '16:9', resolution = '720p' }) {
  for (let attempt = 1; attempt <= 2; attempt++) {
    await settingsPill(page).click()
    await page.waitForTimeout(300)
    await page.getByText('视频', { exact: true }).last().click()
    await page.getByText('素材', { exact: true }).last().click().catch(() => {})
    await page.getByText(aspect, { exact: true }).click().catch(() => {})
    if (model) {   // the dropdown shows the current model; it is opened (and another one picked) only when it differs
      const shown = () => page.evaluate(() => [...document.querySelectorAll('button,[role=combobox]')].filter(e => e.offsetParent && /^(volume_up\s*)?(Omni|Veo)/.test(e.innerText.trim())).map(e => e.innerText.replace(/arrow_drop_down|volume_up/g, '').trim())[0] ?? '')
      if ((await shown()) !== model) {
        await page.evaluate(() => [...document.querySelectorAll('button,[role=combobox]')].find(e => e.offsetParent && /^(Omni|Veo)/.test(e.innerText.trim()))?.click())
        await page.waitForTimeout(300)
        // the menu rows are not always role=option: click the smallest visible element whose text starts with the model's name
        const picked = await page.evaluate(m => {
          const hit = [...document.querySelectorAll('[role=option],[role=menuitem],[role=menuitemradio],li,button,div,span')]
            .filter(e => e.offsetParent && e.innerText && e.innerText.replace(/volume_up|\s+/g, ' ').trim().startsWith(m) && e.innerText.length < m.length + 40)
            .sort((a, b) => a.innerText.length - b.innerText.length)[0]
          hit?.click()
          return !!hit
        }, model)
        if (!picked) throw new FlowError('SETTINGS', `model ${model} is not in the list`)
        await page.waitForTimeout(300)
        if ((await shown()) !== model) throw new FlowError('SETTINGS', `could not select model ${model} (shows "${await shown()}")`)
      }
      log(`model: ${model}`)
    }
    await page.getByText(resolution, { exact: true }).click()
    if (seconds) {
      const ok = await page.getByText(`${seconds} 秒`, { exact: true }).click({ timeout: 2000 }).then(() => true, () => false)
      if (!ok) await setSlider(page, seconds)   // Omni 1.2 has a 时长 slider instead of the 4 / 6 / 8 / 10 s buttons
    }
    await page.getByText('x1', { exact: true }).click()
    const cost = await readCost(page)   // shown while the popup is open
    await page.keyboard.press('Escape')
    await page.waitForTimeout(250)
    const pill = ((await settingsPill(page).textContent()) ?? '').replace(/\s+/g, ' ').trim()
    if (pill.includes(`视频 · ${resolution}`) && /x1/.test(pill) && pill.includes(aspect.replace(':', '_'))) { log(`settings: ${pill}${cost ? ` · cost ${cost} points` : ''}`); return { pill, cost } }
    log(`settings not applied (try ${attempt}): ${pill}`)
  }
  throw new FlowError('SETTINGS', `could not set video / ${resolution} / x1 / ${aspect}`)
}

async function openMediaList(page) {
  await page.getByRole('button', { name: '在提示框中添加素材' }).click()
  await page.getByRole('textbox', { name: '搜索资源' }).waitFor({ timeout: 10000 })
}

/** Uploads a local image under a content-hashed name, so unchanged files are reused and changed ones never hit a stale copy. Returns the asset name. */
async function ensureImage(page, file) {
  const buf = fs.readFileSync(file)
  const hash = crypto.createHash('sha1').update(buf).digest('hex').slice(0, 8)
  const ext = path.extname(file)
  await openMediaList(page)
  const search = page.getByRole('textbox', { name: '搜索资源' })
  const count = async (name) => { await search.fill(name); await page.waitForTimeout(700); return page.locator('button.asset-item', { hasText: name }).count() }
  // the item first shows as "正在上传…" and is re-rendered when done: clicking it meanwhile hangs. A copy whose upload never finishes
  // (seen on Flow's side) stays stuck under its name for good, so after one patient wait the file goes up again under a new name.
  const settled = async (name, secs) => {
    const busy = page.locator('button.asset-item', { hasText: name }).filter({ has: page.locator('[role=progressbar], .spinner, svg circle') })
    const isBusy = async () => (await page.locator('button.asset-item', { hasText: '正在上传' }).count()) > 0 || (await busy.count()) > 0
    for (let i = 0; i < secs && await isBusy(); i++) await page.waitForTimeout(1000)
    return !(await isBusy())
  }
  for (let attempt = 0; attempt < 3; attempt++) {
    const name = `${path.basename(file, ext)}-${hash}${attempt ? `-r${attempt}` : ''}${ext}`
    if (await count(name)) {
      if (await settled(name, 20)) { log(`image reused: ${name}`); await search.fill(''); return name }
      log(`image ${name} is stuck uploading, trying again under a new name`)
      continue
    }
    await search.fill('')
    const tmp = path.join(os.tmpdir(), name)
    fs.writeFileSync(tmp, buf)
    const [chooser] = await Promise.all([page.waitForEvent('filechooser', { timeout: 15000 }), page.getByRole('button', { name: '上传媒体内容' }).click()])
    await chooser.setFiles(tmp)
    let seen = false
    for (let i = 0; i < 30 && !seen; i++) { seen = (await count(name)) > 0; if (!seen) await page.waitForTimeout(1000) }
    if (!seen) throw new FlowError('SUBMIT', `upload of ${name} did not appear in the media list`)
    if (await settled(name, 60)) { log(`image uploaded: ${name}`); await search.fill(''); return name }
    log(`upload of ${name} still in progress after 60s, trying again under a new name`)
  }
  throw new FlowError('SUBMIT', `upload of ${path.basename(file)} never finished (3 tries)`)
}

/** Picks a media item by title from the open list (searching first: the list is virtual-scrolled). */
async function pickMedia(page, title) {
  const search = page.getByRole('textbox', { name: '搜索资源' })
  await search.fill(title)
  await page.waitForTimeout(700)
  const item = page.locator('button.asset-item').filter({ hasText: title }).first()
  if (!(await item.count())) throw new FlowError('NOREF', `media "${title}" not found in the project`)
  await item.click({ timeout: 10000 }).catch(async () => { log('item click retry'); await page.waitForTimeout(1500); await item.evaluate(b => b.click()) })
  await page.waitForTimeout(300)
}

const firstTileText = page => page.locator('flow-video-tile').first().innerText().catch(() => '')
const tileReady = page => page.locator('flow-video-tile').first().evaluate(t => !!t.querySelector('img.thumbnail[src]')).catch(() => false)

/**
 * Generates one video; resolves once Flow shows it finished (the newest video tile).
 * opts: { image, refVideo, prompt, seconds (only without a reference video), model (e.g. "Omni 1.1 Flash", "Veo 3.1 - Fast"), dry (stop before submitting), timeoutMs }
 *   manual: do not click 开始生成 — a human clicks it in the visible window (diagnostics, §422), waiting up to manualMs.
 * Resolves { tile, cost }: cost = the points the settings popup announced.
 */
export async function generate(page, { image, refVideo, prompt, seconds, model, aspect, resolution, beforeSubmit, dry = false, manual = false, manualMs = 15 * 60 * 1000, timeoutMs = 8 * 60 * 1000 }) {
  if (!fs.existsSync(image)) throw new FlowError('NOREF', `image not found: ${image}`)
  if (!prompt?.trim()) throw new FlowError('SUBMIT', 'empty prompt')
  const imgName = await ensureImage(page, image)
  await pickMedia(page, imgName)
  if (refVideo) { await openMediaList(page); await pickMedia(page, refVideo) }
  await page.keyboard.press('Escape')
  const { cost } = await applySettings(page, { seconds: refVideo ? 0 : seconds, model, aspect, resolution })   // last: attaching media resets the settings
  await page.getByRole('textbox', { name: '您希望创作什么？' }).fill(prompt)
  if (dry) { log('dry run: stopped before submitting'); return { dry: true, cost } }
  const before = await firstTileText(page)
  // the server lets one tab submit at a time: the next click waits until this generation has really started (or failed) plus a gap
  const release = beforeSubmit ? await beforeSubmit() : () => {}
  try {
  if (manual) log(`MANUAL: click 开始生成 in the window yourself (waiting ${Math.round(manualMs / 1000)} s)`)
  else { await page.getByRole('button', { name: '开始生成' }).click(); log('submitted') }   // a plain click: no simulated pointer path (§409)
  // the new tile is the first video tile: wait for it to appear, then for its progress to finish
  let seen = false
  let lastPct = ''
  const end = Date.now() + (manual ? manualMs : timeoutMs)
  while (Date.now() < end) {
    await page.waitForTimeout(1000)
    const txt = await firstTileText(page)
    if (!seen && txt !== before) { seen = true; log('generating'); release() }
    if (!seen) continue
    const pct = txt.match(/(\d+)%/)?.[1]
    if (/失败|无法生成|failed|error/i.test(txt) && !pct) throw new FlowError('FAILED', `Flow rejected the generation: ${txt.replace(/\s+/g, ' ').slice(0, 120)}`)
    if (pct && (lastPct === '' || Number(pct) - Number(lastPct) >= 5 || pct === '100')) { lastPct = pct; log(`progress ${pct}%`) }
    // finished = no percentage AND the tile has its playable video (a queued tile also shows no percentage, only a shimmer)
    if (!pct && txt.trim() && await tileReady(page)) { log('done'); return { tile: txt.replace(/\s+/g, ' ').trim().slice(0, 60), cost } }
  }
  throw new FlowError('TIMEOUT', `generation not finished after ${Math.round((manual ? manualMs : timeoutMs) / 1000)}s`)
  } finally { release() }
}

/** Downloads a video tile (0 = the newest) at its original size (whatever resolution it was made in) to outFile. Flow sometimes never starts the download after the 720p
 *  click (§146): the menu is closed and the whole step tried again, three times in all. */
export async function downloadNewest(page, outFile, nth = 0) {
  const tile = page.locator('flow-video-tile').nth(nth)
  let dl = null
  for (let attempt = 1; attempt <= 3 && !dl; attempt++) {
    if (attempt > 1) { log(`download did not start, retry ${attempt}/3`); await page.keyboard.press('Escape'); await page.waitForTimeout(5000) }
    try {
      await tile.hover()
      await tile.locator('button[aria-label="更多选项"]').evaluate(b => b.click())
      await page.getByRole('menuitem', { name: /下载/ }).click({ timeout: 15000 })
      ;[dl] = await Promise.all([page.waitForEvent('download', { timeout: 60000 }), page.getByRole('menuitem', { name: /原始尺寸/ }).click({ timeout: 15000 })])
    } catch (e) { log(`download attempt ${attempt}: ${e.message.split('\n')[0]}`) }
  }
  if (!dl) throw new FlowError('DOWNLOAD', 'no download started after 3 tries')
  fs.mkdirSync(path.dirname(outFile), { recursive: true })
  await dl.saveAs(outFile)
  const size = fs.statSync(outFile).size
  if (size < 50_000) throw new FlowError('DOWNLOAD', `downloaded file too small (${size} bytes)`)
  log(`saved ${outFile} (${(size / 1e6).toFixed(1)} MB)`)
  return outFile
}
