// node scripts/flow/realjob.mjs --image <png> --prompt <text> --out <mp4> [--project <id>] [--seconds 4]
//      [--resolution 360p] [--aspect 9:16] [--model "Omni 1.2 Flash"] [--account 1] [--dry]
// 生图：--image-job --image <动作参考.png> --image <角色参考.png> --prompt-file <txt> --out <raw_1.png> [--count 1–4]
// 全流程走用户真实浏览器（Playwright 官方扩展 + @playwright/cli，§435）：
//   上传 = 页面里造 File + DataTransfer 拖放（剪贴板粘贴兜底）；提交 = 同一标签页点「开始生成」；
//   下载 = 菜单 更多选项 → 下载 → 原始尺寸，Chrome 落到它自己的下载目录，再搬到 --out。
// 前置：Chrome 装了 Playwright 扩展；脚本会自动 attach（需要人在浏览器里点一下扩展图标时会明确报错）。
// 其它模式：--check 只看扩展连没连上；--new-project 在浏览器里新建一个 Flow 项目并写进配置。
// 失败一律以 stdout 最后一行 JSON 报告：{ok:false, code, error}，code 与 frontend/src/videoFail.ts 的码一致
// （FAILED LOGIN BUSY NETWORK PROJECT NOREF TIMEOUT DOWNLOAD SUBMIT SETTINGS）外加 EXTENSION（扩展没连上，没提交过、没花点数，可直接重试）。
// 项目 / 账号：--project / --account > FLOW_PROJECT / FLOW_U > flow-real.json > 默认。生图优先用配置里的 image_project / image_account。
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import crypto from 'node:crypto'
import { execFileSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { IMAGE_SETTINGS, prepareImage, waitForImages } from './realimage.mjs'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const arg = n => { const i = process.argv.indexOf('--' + n); return i < 0 ? undefined : process.argv[i + 1] }
const flag = n => process.argv.includes('--' + n)
const SESSION = process.env.FLOW_REAL_SESSION || 'chrome'
const log = m => console.error(`[real ${new Date().toISOString().slice(11, 19)}] ${m}`)
export class RealError extends Error { constructor(code, msg) { super(msg); this.code = code } }
const CONFIG = path.join(root, 'projects/echo/local/flow-real.json')
const DEFAULT_PROJECT = '8dd9dabf-96e8-429a-aa1f-b5715b1b6e20'
const readConfig = () => { try { return JSON.parse(fs.readFileSync(CONFIG, 'utf8')) } catch { return {} } }
const imageStatePath = out => path.join(path.dirname(path.resolve(out)), `${path.parse(out).name}.flow-state.json`)
function writeImageState(out, state) {
  const file = imageStatePath(out)
  fs.mkdirSync(path.dirname(file), { recursive: true })
  const temp = `${file}.${process.pid}.tmp`
  fs.writeFileSync(temp, JSON.stringify(state, null, 2))
  fs.renameSync(temp, file)
}
/** One browser, one driver: a lock file keeps two runs from taking the same tab (a dead pid's lock is ignored). */
const LOCK = path.join(root, 'projects/echo/local/flow-real.lock')
function takeLock() {
  try {
    const pid = Number(fs.readFileSync(LOCK, 'utf8'))
    if (pid && pid !== process.pid) { try { process.kill(pid, 0); throw new RealError('BUSY', `another real-browser job is running (pid ${pid})`) } catch (e) { if (e instanceof RealError) throw e } }
  } catch (e) { if (e instanceof RealError) throw e }
  fs.writeFileSync(LOCK, String(process.pid))
}
const dropLock = () => { try { if (Number(fs.readFileSync(LOCK, 'utf8')) === process.pid) fs.rmSync(LOCK, { force: true }) } catch { /* ignore */ } }

/** playwright-cli through cmd.exe (npx is a .cmd shim). */
function cli(args, timeoutMs = 120000) {
  const quoted = args.map(a => (/[ "&|<>^]/.test(a) ? `"${a}"` : a))
  return execFileSync('cmd.exe', ['/d', '/s', '/c', ['npx -y @playwright/cli@latest', ...quoted].join(' ')], { encoding: 'utf8', timeout: timeoutMs, windowsHide: true, maxBuffer: 32 * 1024 * 1024 })
}
const attached = () => { try { return /\(attached\)|status: open/.test(cli(['list'], 60000)) } catch { return false } }
const EXT_HINT = '去 Chrome 工具栏点一下 Playwright 扩展图标，允许连接，然后重试'
function ensureAttached() {
  if (attached()) return
  log('attaching to the Chrome extension…')
  try { cli(['attach', '--extension=chrome'], Number(process.env.FLOW_ATTACH_S ?? 90) * 1000) } catch (e) { throw new RealError('EXTENSION', `${EXT_HINT}（${String(e.message ?? e).split(String.fromCharCode(10))[0].slice(0, 120)}）`) }
  if (!attached()) throw new RealError('EXTENSION', EXT_HINT)
}

/** Runs a snippet (JS function taking `page`) and returns its JSON result. */
function runCode(code, timeoutMs = 600000) {
  const file = path.join(os.tmpdir(), `realjob-${Date.now()}-${Math.random().toString(36).slice(2, 8)}.mjs`)
  fs.writeFileSync(file, code)
  let out
  try {
    out = cli(['-s=' + SESSION, 'run-code', '--filename', file], timeoutMs)
  } catch (e) {
    const detail = String(e.stdout ?? '') + String(e.stderr ?? '')
    const i = detail.indexOf('### Error')
    const text = i >= 0 ? detail.slice(i, i + 800) : detail.slice(0, 800) || String(e.message)
    if (/modal state/i.test(text)) { try { cli(['-s=' + SESSION, 'detach'], 30000) } catch { /* ignore */ } throw new RealError('EXTENSION', `扩展会话卡在弹窗状态，已断开。${EXT_HINT}`) }
    if (/not attached|no session|session .*(closed|not found)|Target (page|closed)|browser has been closed/i.test(text)) throw new RealError('EXTENSION', `扩展会话断了。${EXT_HINT}`)
    if (e.code === 'ETIMEDOUT' || /timed? ?out/i.test(text)) throw new RealError('TIMEOUT', 'browser code timed out: ' + text.slice(0, 300))
    throw new RealError('SUBMIT', 'browser code failed: ' + text)
  } finally { fs.rmSync(file, { force: true }) }
  const i = out.indexOf('### Result')
  if (i < 0) throw new Error('no result from the browser:\n' + out.slice(0, 600))
  const start = out.indexOf('\n', i) + 1
  const end = out.indexOf('\n### ', start)
  const json = out.slice(start, end < 0 ? undefined : end).trim()
  try { return JSON.parse(json) } catch { return { raw: json } }
}

/** Puts an image on the Windows clipboard (fallback path). */
function setClipboardImage(file) {
  const ps = `Add-Type -AssemblyName System.Windows.Forms,System.Drawing; $img=[System.Drawing.Image]::FromFile('${path.resolve(file).replaceAll("'", "''")}'); [System.Windows.Forms.Clipboard]::SetImage($img); 'ok'`
  execFileSync('powershell.exe', ['-STA', '-NoProfile', '-Command', ps], { encoding: 'utf8', timeout: 60000 })
}

/** Where Chrome may put the file: flow-real.json "downloads" / FLOW_DOWNLOAD_DIR, the profiles' own setting, the Windows Downloads folder.
 *  Every one that exists is watched, because the setting is not always in Preferences (on this machine it is D:\下载). */
function downloadDirs() {
  const found = [process.env.FLOW_DOWNLOAD_DIR, readConfig().downloads]
  const data = path.join(process.env.LOCALAPPDATA ?? '', 'Google/Chrome/User Data')
  try {
    for (const prof of fs.readdirSync(data)) for (const f of ['Preferences', 'Secure Preferences']) {
      try { found.push(JSON.parse(fs.readFileSync(path.join(data, prof, f), 'utf8')).download?.default_directory) } catch { /* ignore */ }
    }
  } catch { /* ignore */ }
  try {
    found.push(execFileSync('powershell.exe', ['-NoProfile', '-Command', "(New-Object -ComObject Shell.Application).NameSpace('shell:Downloads').Self.Path"], { encoding: 'utf8', timeout: 30000 }).trim())
  } catch { /* ignore */ }
  found.push(path.join(os.homedir(), 'Downloads'))
  return [...new Set(found.filter(d => d && fs.existsSync(d)).map(d => path.resolve(d)))]
}

const PICK_TITLES = `const titles = () => page.locator('button.asset-item').allInnerTexts().catch(() => [])`
const OPEN_PANEL = `
  const openPanel = async () => {
    const search = page.getByRole('textbox', { name: '搜索资源' })
    for (let i = 0; i < 4; i++) {
      if (await search.count()) return true
      await page.evaluate(() => {
        const b = [...document.querySelectorAll('button,[role=button]')].find(e => (e.getAttribute('aria-label') || e.innerText || '').includes('在提示框中添加素材') && e.offsetParent !== null)
        b?.click()
      })
      await page.waitForTimeout(2500)
    }
    return (await search.count()) > 0
  }`

const settingsCode = c => `
  // 与 §435 里成功过的那次提交完全相同：pill.click() + getByText（这套在这个页面上是稳的）
  const pill = page.getByText(/Nano Banana|视频 · |图片 · /).first()
  await pill.click({ timeout: 20000, force: true })
  await page.waitForTimeout(400)
  await page.getByText('视频', { exact: true }).last().click({ timeout: 15000, force: true })
  await page.getByText('素材', { exact: true }).last().click({ timeout: 15000, force: true }).catch(() => {})
  ${c.aspect ? `await page.getByText(${JSON.stringify(c.aspect)}, { exact: true }).click({ timeout: 10000, force: true }).catch(() => {})` : ''}
  ${c.model ? `
  const shownModel = () => page.evaluate(() => [...document.querySelectorAll('button,[role=combobox]')].filter(e => e.offsetParent && /^(volume_up\\s*)?(Omni|Veo)/.test(e.innerText.trim())).map(e => e.innerText.replace(/arrow_drop_down|volume_up/g, '').trim())[0] ?? '')
  const WANT = ${JSON.stringify(c.model)}
  if ((await shownModel()) !== WANT) {
    await page.evaluate(() => [...document.querySelectorAll('button,[role=combobox]')].find(e => e.offsetParent && /^(Omni|Veo)/.test(e.innerText.trim()))?.click())
    await page.waitForTimeout(600)
    await page.evaluate(m => {
      const hit = [...document.querySelectorAll('[role=option],[role=menuitem],li,button,div,span')]
        .filter(e => e.offsetParent && e.innerText && e.innerText.replace(/volume_up|\\s+/g, ' ').trim().startsWith(m) && e.innerText.length < m.length + 40)
        .sort((a, b) => a.innerText.length - b.innerText.length)[0]
      hit?.click()
    }, WANT)
    await page.waitForTimeout(500)
  }` : ''}
  ${c.resolution ? `await page.getByText(${JSON.stringify(c.resolution)}, { exact: true }).click({ timeout: 10000, force: true }).catch(() => {})` : ''}
  ${c.seconds ? `
  const btn = await page.getByText(${JSON.stringify(c.seconds + ' 秒')}, { exact: true }).click({ timeout: 2500, force: true }).then(() => true, () => false)
  if (!btn) {
    const thumb = page.locator('input[type=range][aria-label="时长"]').first()
    if (await thumb.count()) {
      const shown = () => page.locator('.duration-slider-value').first().innerText().then(t => t.trim(), () => '')
      await thumb.click({ timeout: 3000, force: true }).catch(() => thumb.focus())
      await page.keyboard.press('Home')
      await page.waitForTimeout(200)
      for (let i = 0; i < 14 && (await shown()) !== ${JSON.stringify(c.seconds + ' 秒')}; i++) { await page.keyboard.press('ArrowRight'); await page.waitForTimeout(200) }
    }
  }` : ''}
  await page.getByText('x1', { exact: true }).click({ timeout: 10000, force: true }).catch(() => {})
  const costText = await page.getByText(/生成将消耗/).first().textContent({ timeout: 2000, force: true }).catch(() => null)
  const cost = Number(costText?.match(/(\\d+)/)?.[1]) || null
  await page.keyboard.press('Escape')
  await page.waitForTimeout(300)
  const pillText = ((await pill.textContent()) ?? '').replace(/\\s+/g, ' ').trim()`

async function main() {
  const cfg = readConfig()
  const imageJob = flag('image-job') || flag('image-recover')
  const account = String(arg('account') ?? process.env.FLOW_U ?? (imageJob ? cfg.image_account : null) ?? cfg.account ?? '1')
  const project = arg('project') ?? process.env.FLOW_PROJECT ?? (imageJob ? cfg.image_project : null) ?? cfg.project ?? DEFAULT_PROJECT
  if (flag('check')) {   // health only: is the extension connected? (no browser work)
    const ok = attached()
    return console.log(JSON.stringify(ok ? { ok: true, attached: true } : { ok: false, code: 'EXTENSION', error: EXT_HINT }))
  }
  takeLock()
  if (flag('new-project')) return newProject(account)
  const out = arg('out')
  if (flag('download-only')) {   // recovery: the video is already made (and paid), only fetch the newest tile
    ensureAttached()
    const bytes = await downloadTile(out)
    return console.log(JSON.stringify({ ok: true, out, bytes }))
  }
  if (flag('image-recover')) return recoverImage(out, { latest: flag('latest'), count: Number(arg('count') ?? 1), project, account })
  const images = process.argv.flatMap((a, i) => a === '--image' && process.argv[i + 1] ? [process.argv[i + 1]] : [])
  const prompt = arg('prompt') ?? (arg('prompt-file') ? fs.readFileSync(arg('prompt-file'), 'utf8') : '')
  if (images.length !== (imageJob ? 2 : 1) || !prompt.trim() || !out) throw new RealError('SUBMIT', 'provide the reference image(s), prompt and output path')
  for (const image of images) if (!fs.existsSync(image)) throw new RealError('NOREF', `image not found: ${image}`)
  const dry = flag('dry')
  const secs = Number(arg('seconds') ?? 4)
  const resolution = arg('resolution') ?? '360p'
  const aspect = arg('aspect') ?? '9:16'
  const model = arg('model') ?? 'Omni 1.2 Flash'
  const count = Number(arg('count') ?? IMAGE_SETTINGS.count)
  if (imageJob && (!Number.isInteger(count) || count < 1 || count > 4)) throw new RealError('SETTINGS', 'image count must be 1–4')

  if (!/^\d+$/.test(account) || !/^[0-9a-f-]{36}$/i.test(project)) throw new RealError('PROJECT', 'invalid Flow project or account')

  ensureAttached()
  const needles = []
  for (const [i, image] of images.entries()) needles.push(await uploadReference(image, account, project, i === 0, imageJob))
  const picks = `
    for (const needle of ${JSON.stringify(needles)}) {
      if (!(await openPanel())) return { ok: false, code: 'NOREF', error: 'media panel did not open' }
      const search = page.getByRole('textbox', { name: '搜索资源' })
      await search.fill(needle)
      const match = page.locator('button.asset-item').filter({ hasText: needle }).first()
      if (!(await match.waitFor({ timeout: 8000 }).then(() => true, () => false)))
        return { ok: false, code: 'NOREF', error: 'asset not found by search: ' + needle }
      await match.click({ timeout: 10000 }).catch(() => match.evaluate(b => b.click()))
      await page.keyboard.press('Escape')
      await page.waitForTimeout(500)
    }`
  if (imageJob) {
    log('preparing image request')
    const prepared = runCode(`async page => {
      ${OPEN_PANEL}
      page.setDefaultTimeout(15000)
      await page.bringToFront().catch(() => {})
      ${picks}
      const result = await (${prepareImage})(page, ${JSON.stringify({ ...IMAGE_SETTINGS, count })})
      if (!result.ok) return result
      const chips = page.locator('flow-image-ingredient-chip:visible')
      if (await chips.count() !== ${images.length}) return { ok: false, code: 'NOREF', error: '参考图数量不正确，请检查 Flow 提示框里的素材' }
      await page.getByRole('textbox', { name: '您希望创作什么？' }).fill(${JSON.stringify(prompt)})
      const before = await page.locator('flow-grid-tile-container').evaluateAll(tiles => tiles.map(tile => {
        const img = tile.querySelector('flow-image-tile img.image[src]')
        return { id: img ? new URL(img.src).pathname : null, label: tile.getAttribute('aria-label'), text: tile.innerText.trim() }
      }))
      return { ...result, before${dry ? ', dry: true' : ''} }
    }`)
    log('prepared: ' + JSON.stringify({ ok: prepared?.ok, settings: prepared?.settings, baseline: prepared?.before?.length, error: prepared?.error }))
    if (!prepared?.ok) throw new RealError(prepared?.code ?? 'SUBMIT', prepared?.error ?? 'image preparation failed')
    if (prepared.dry) return console.log(JSON.stringify(prepared))

    const checkpoint = { count: prepared.settings.count, baseline: prepared.before, settings: prepared.settings, cost: prepared.cost,
      project_url: `https://flow.google.com/${account === '0' ? '' : `u/${account}/`}project/${project}`,
      submit_started_at: new Date().toISOString(), ids: [] }
    writeImageState(out, checkpoint)
    log(`submitting images (count ${checkpoint.count}; baseline ${checkpoint.baseline.filter(t => t.id).length} images checkpointed)`)
    const generated = runCode(`async page => ({ ...await (${waitForImages})(page, ${checkpoint.count},
      () => page.getByRole('button', { name: '开始生成' }).click({ force: true }), ${JSON.stringify(checkpoint.baseline)}) })`)
    const result = { ...prepared, ...generated }
    log('submit: ' + JSON.stringify({ ok: result?.ok, ids: result?.ids, failed: result?.failed, code: result?.code, error: result?.error }))
    if (!result?.ok) throw new RealError(result?.code ?? 'SUBMIT', result?.error ?? 'submission failed')

    checkpoint.ids = result.ids
    writeImageState(out, checkpoint)
    const { saved, errors } = saveImages(result.ids, out)
    if (!saved.length) throw new RealError('DOWNLOAD', errors[0])
    if (!errors.length) fs.rmSync(imageStatePath(out), { force: true })
    return console.log(JSON.stringify({ ok: true, images: saved, settings: result.settings, cost: result.cost, failed: result.failed + errors.length }))
  }

  // ── 视频设置、提示词、提交和等待
  log('submitting')
  const res = runCode(`async (page) => {
    ${OPEN_PANEL}
    page.setDefaultTimeout(30000)
    await page.bringToFront().catch(() => {})
    ${picks}
    ${settingsCode({ model, resolution, aspect, seconds: secs })}
    const promptBox = page.locator('.ProseMirror').first()
    await promptBox.waitFor({ timeout: 30000 }).catch(async () => {
      await page.keyboard.press('Escape').catch(() => {})
      await page.waitForTimeout(800)
      await promptBox.waitFor({ timeout: 15000 })
    })
    await promptBox.click({ timeout: 10000 }).catch(() => {})
    await promptBox.fill(${JSON.stringify(prompt)})
    // 提交前核对：设置栏显示的和请求的一致，否则不提交（不花点数）
    const wrong = ${JSON.stringify([resolution, secs + ' 秒', aspect.replace(':', '_')])}.filter(w => !pillText.includes(w))
    if (wrong.length) return { ok: false, code: 'SETTINGS', error: 'settings differ from the request (' + wrong.join(', ') + '), shown: ' + pillText, settings: pillText }
    ${dry ? 'return { ok: true, dry: true, settings: pillText, cost }' : ''}
    const beforeCount = await page.locator('flow-video-tile').count()
    const clicked = await page.getByRole('button', { name: '开始生成' }).click({ timeout: 10000 }).then(() => true, () => false)
    if (!clicked) {
      await page.evaluate(() => {
        const b = [...document.querySelectorAll('button')].find(e => (((e.getAttribute('aria-label') || '') + ' ' + (e.innerText || '')).includes('开始生成')) && e.offsetParent !== null)
        b?.click()
      })
    }
    const end = Date.now() + 8 * 60000
    while (Date.now() < end) {
      await page.waitForTimeout(2000)
      const tile = page.locator('flow-video-tile').first()
      const txt = await tile.innerText().catch(() => '')
      const pct = txt.match(/(\\d+)%/)?.[1]
      if (/失败|无法生成|failed|error/i.test(txt) && !pct) return { ok: false, code: 'FAILED', error: txt.replace(/\\s+/g, ' ').slice(0, 160), settings: pillText }
      const count = await page.locator('flow-video-tile').count()
      const ready = !pct && await tile.evaluate(t => !!t.querySelector('img.thumbnail[src]')).catch(() => false)
      if (count > beforeCount && ready && txt.trim()) return { ok: true, tile: txt.replace(/\\s+/g, ' ').slice(0, 80), settings: pillText, cost }
    }
    return { ok: false, code: 'TIMEOUT', error: 'timeout waiting for the video', settings: pillText }
  }`, 900000)
  log('submit: ' + JSON.stringify(res).slice(0, 300))
  if (!res?.ok) throw new RealError(res?.code ?? 'SUBMIT', res?.error ?? 'submission failed')
  if (res.dry) return console.log(JSON.stringify({ ok: true, dry: true, settings: res.settings, cost: res.cost }))

  const bytes = await downloadTile(out)
  console.log(JSON.stringify({ ok: true, out, bytes, settings: res.settings, tile: res.tile, cost: res.cost }))
}

/** Upload a reference through the shared picker, using drag and drop with paste as fallback. */
async function uploadReference(image, account, project, navigate, imageJob) {
  const buf = fs.readFileSync(image)
  const ext = path.extname(image)
  const assetName = `${path.basename(image, ext)}-${crypto.createHash('sha1').update(buf).digest('hex').slice(0, 8)}${ext}`
  log(`uploading ${assetName} → project ${project}`)
  const upload = (b64Payload, open) => runCode(`async (page) => {
    ${PICK_TITLES}
    ${OPEN_PANEL}
    page.setDefaultTimeout(30000)
    await page.bringToFront().catch(() => {})
    ${open ? `const loaded = await page.goto('https://flow.google.com/${imageJob && account === '0' ? '' : `u/${account}/`}project/${project}', { waitUntil: 'domcontentloaded', timeout: 60000 }).then(() => true, () => false)
    if (!loaded) return { ok: false, code: 'NETWORK', error: 'could not load flow.google.com' }
    const ready = await page.getByRole('textbox', { name: '您希望创作什么？' }).waitFor({ timeout: 60000 }).then(() => true, () => false)
    if (!ready) {
      if (/accounts\\.google\\.com|signin/.test(page.url())) return { ok: false, code: 'LOGIN', error: 'redirected to sign-in: ' + page.url().slice(0, 80) }
      if (await page.getByText(/找不到项目|Project not found/).count()) return { ok: false, code: 'PROJECT', error: 'project not found: ${project}' }
      if (/flow\\.google\\.com\\/?(u\\/\\d+\\/?)?(\\?.*)?$/.test(page.url())) return { ok: false, code: 'LOGIN', error: 'landed on the Flow home page (wrong account or signed out): ' + page.url().slice(0, 80) }
      return { ok: false, code: 'NETWORK', error: 'the project page did not show its prompt box: ' + page.url().slice(0, 80) }
    }` : ''}
    await page.waitForTimeout(1500)
    if (!(await openPanel())) return { ok: false, code: 'NOREF', error: 'media panel did not open' }
    const search = page.getByRole('textbox', { name: '搜索资源' })
    await search.fill('').catch(() => {})
    await page.waitForTimeout(1000)
    const before = await titles()
    const NAME = ${JSON.stringify(assetName)}
    // 已经有了就直接复用
    await search.fill(NAME.replace(/\\.[^.]+$/, ''))
    await page.waitForTimeout(750)
    const existing = (await titles()).find(t => t.includes(NAME.replace(/\\.[^.]+$/, '')))
    if (existing) return { ok: true, title: existing, reused: true }
    await search.fill('')
    await page.waitForTimeout(500)
    ${b64Payload ? `await page.evaluate(async ({ b64, name }) => {
      const bytes = Uint8Array.from(atob(b64), c => c.charCodeAt(0))
      const file = new File([bytes], name, { type: 'image/png' })
      const dt = new DataTransfer(); dt.items.add(file)
      const panel = document.querySelector('.add-menu-popover-container')
      const biggest = panel ? [...panel.querySelectorAll('div')].sort((a, b) => b.clientWidth * b.clientHeight - a.clientWidth * a.clientHeight)[0] : null
      for (const t of [document.querySelector('.ProseMirror'), panel, biggest, document.body]) {
        if (!t) continue
        t.dispatchEvent(new DragEvent('dragenter', { dataTransfer: dt, bubbles: true, cancelable: true }))
        t.dispatchEvent(new DragEvent('dragover', { dataTransfer: dt, bubbles: true, cancelable: true }))
        t.dispatchEvent(new DragEvent('drop', { dataTransfer: dt, bubbles: true, cancelable: true }))
      }
    }, { b64: ${JSON.stringify(b64Payload)}, name: ${JSON.stringify(assetName)} })` : `await page.evaluate(() => document.querySelector('.ProseMirror')?.focus())
    await page.keyboard.press('Control+v')`}
    for (let i = 0; i < 40; i++) {
      await page.waitForTimeout(1500)
      const now = await titles()
      const fresh = now.filter(t => !before.includes(t))
      if (!fresh.length) continue
      // 等到不再显示「正在上传」，否则点它会卡住
      if (fresh.some(t => t.includes('正在上传'))) continue
      return { ok: true, title: fresh[0], before }
    }
    return { ok: false, code: 'NOREF', error: 'nothing new appeared in the media library', before }
  }`)

  let up = await upload(buf.toString('base64'), navigate)
  log('upload(drop): ' + JSON.stringify({ ok: up?.ok, title: up?.title, error: up?.error }))
  if (!up?.ok && up?.code === 'NOREF') {
    log('drag-drop did not take, trying the clipboard')
    setClipboardImage(image)
    up = await upload(null, false)
    log('upload(paste): ' + JSON.stringify({ ok: up?.ok, title: up?.title, error: up?.error }))
  }
  if (!up?.ok) throw new RealError(up?.code ?? 'NOREF', 'upload failed: ' + (up?.error ?? 'unknown'))
  const itemBits = String(up.title ?? '').split('\n').map(s => s.trim()).filter(Boolean)
  const needle = (itemBits.find(p => /\.(png|jpe?g|webp)$/i.test(p)) ?? itemBits.sort((a, b) => b.length - a.length)[0] ?? '').replace(/\.(png|jpe?g|webp)$/i, '')
  log(`asset in library: ${JSON.stringify(up.title)} → searching "${needle}"`)
  return needle
}

function imageOutput(out, index) {
  const ext = path.extname(out)
  const stem = out.slice(0, out.length - ext.length)
  return index === 1 ? out : `${stem.replace(/_1$/, '')}_${index}${ext}`
}

/** Save the bytes of the image Flow rendered for this result, identified by its media path. */
function downloadImage(id, out) {
  const r = runCode(`async page => {
    const img = page.locator('flow-image-tile img.image[src]')
    const src = (await img.evaluateAll(els => els.map(e => e.src))).find(s => new URL(s).pathname === ${JSON.stringify(id)})
    if (!src || new URL(src).hostname !== 'flow-content.google') return { error: 'result image is no longer in the grid' }
    const response = await page.request.get(src, { timeout: 30000 }).catch(() => null)
    if (!response?.ok() || !(response.headers()['content-type'] || '').startsWith('image/')) return { error: 'Flow did not return the image' }
    return { type: response.headers()['content-type'], data: (await response.body()).toString('base64') }
  }`, 90000)
  if (!r?.data) throw new RealError('DOWNLOAD', r?.error ?? 'could not read result image')
  const ext = { 'image/png': '.png', 'image/jpeg': '.jpg', 'image/webp': '.webp' }[r.type.split(';')[0]]
  if (!ext) throw new RealError('DOWNLOAD', `unexpected Flow image format: ${r.type}`)
  out = path.join(path.dirname(out), `${path.parse(out).name}${ext}`)
  fs.mkdirSync(path.dirname(path.resolve(out)), { recursive: true })
  const bytes = Buffer.from(r.data, 'base64')
  const temp = `${out}.tmp`
  fs.writeFileSync(temp, bytes)
  fs.renameSync(temp, out)
  log(`saved ${out} (${bytes.length} bytes)`)
  return out
}

function saveImages(ids, out) {
  const saved = []
  const errors = []
  for (const [i, id] of ids.entries()) {
    try { saved.push(downloadImage(id, imageOutput(out, i + 1))) }
    catch (e) { errors.push(e.message); log(`image ${i + 1}: ${e.message}`) }
  }
  return { saved, errors }
}

async function recoverImage(out, { latest = false, count = 1, project, account } = {}) {
  if (!out) throw new RealError('DOWNLOAD', 'image recovery needs an output path')
  const file = imageStatePath(out)
  let checkpoint
  ensureAttached()
  if (fs.existsSync(file)) {
    try { checkpoint = JSON.parse(fs.readFileSync(file, 'utf8')) }
    catch { throw new RealError('DOWNLOAD', 'the Flow image recovery checkpoint is unreadable') }
    if (!Number.isInteger(checkpoint.count) || !Array.isArray(checkpoint.baseline))
      throw new RealError('DOWNLOAD', 'the Flow image recovery checkpoint is incomplete')
  } else if (latest && Number.isInteger(count) && count > 0 && count <= 4) {
    const projectUrl = `https://flow.google.com/${account === '0' ? '' : `u/${account}/`}project/${project}`
    log(`no checkpoint; scanning the latest ${count} Flow images for manual recovery`)
    const tiles = runCode(`async page => {
      await page.bringToFront().catch(() => {})
      const projectUrl = ${JSON.stringify(projectUrl)}
      const projectId = ${JSON.stringify(project)}
      if (!page.url().includes('/project/' + projectId)) {
        await page.goto(projectUrl, { waitUntil: 'domcontentloaded', timeout: 60000 })
        await page.getByRole('textbox', { name: '您希望创作什么？' }).waitFor({ timeout: 60000 })
      }
      await page.waitForTimeout(1500)
      return page.locator('flow-grid-tile-container').evaluateAll(tiles => tiles.map(tile => {
        const img = tile.querySelector('flow-image-tile img.image[src]')
        return { id: img ? new URL(img.src).pathname : null, label: tile.getAttribute('aria-label'), text: tile.innerText.trim() }
      }))
    }`, 90000)
    const ids = [...new Set(tiles.map(tile => tile.id).filter(Boolean))].slice(0, count)
    if (!ids.length) throw new RealError('TIMEOUT', 'Flow has no visible result images to recover')
    checkpoint = { count, baseline: tiles, ids, project_url: projectUrl, settings: { ...IMAGE_SETTINGS, count }, cost: null, latest_fallback: true }
    writeImageState(out, checkpoint)
  } else {
    throw new RealError('DOWNLOAD', 'there is no saved Flow image checkpoint to recover')
  }

  const result = checkpoint.ids?.length ? { ok: true, ids: checkpoint.ids, failed: Math.max(0, checkpoint.count - checkpoint.ids.length) }
    : runCode(`async page => {
      await page.bringToFront().catch(() => {})
      const projectUrl = ${JSON.stringify(checkpoint.project_url ?? '')}
      const projectId = ${JSON.stringify((checkpoint.project_url ?? '').split('/project/').at(-1) ?? '')}
      if (projectUrl && !page.url().includes('/project/' + projectId)) {
        await page.goto(projectUrl, { waitUntil: 'domcontentloaded', timeout: 60000 })
        await page.getByRole('textbox', { name: '您希望创作什么？' }).waitFor({ timeout: 60000 })
      }
      return { ...await (${waitForImages})(page, ${checkpoint.count}, async () => {}, ${JSON.stringify(checkpoint.baseline)}) }
    }`, 9 * 60000)
  log('recovery scan: ' + JSON.stringify({ ok: result?.ok, ids: result?.ids, failed: result?.failed, code: result?.code, error: result?.error }))
  if (!result?.ok) {
    fs.rmSync(file, { force: true })
    throw new RealError(result?.code ?? 'TIMEOUT', result?.error ?? 'no new Flow images were found to recover')
  }

  checkpoint.ids = result.ids
  writeImageState(out, checkpoint)
  const { saved, errors } = saveImages(result.ids, out)
  if (!saved.length) throw new RealError('DOWNLOAD', errors[0] ?? 'could not download recovered Flow images')
  if (!errors.length) fs.rmSync(file, { force: true })
  return console.log(JSON.stringify({ ok: true, images: saved, settings: checkpoint.settings, cost: checkpoint.cost,
    failed: result.failed + errors.length, recovered: true }))
}

/** Tile menu → 下载 → 原始尺寸; Chrome writes the file to its own download folder, it is moved to `out`. Returns the size in bytes. */
async function downloadTile(out) {
  const dlDirs = downloadDirs()
  const t0 = Date.now() - 3000   // any video file written after this moment is ours (a before/after listing missed files in earlier runs)
  log('download folders: ' + dlDirs.join(' | '))
  const script = `async (page) => {
    page.setDefaultTimeout(15000)
    // 先刷新再下载（用户实测：刷新后下载才有文件）
    const tile = page.locator('flow-video-tile').first()
    await tile.waitFor({ state: 'visible', timeout: 40000 }).catch(() => {})
    await page.waitForTimeout(2000)
    // 进详情页下载（用户实测：详情页的下载按钮落地可靠，网格里的菜单时灵时不灵）。真实点击 = CDP 输入事件，算用户手势
    let why = []
    for (let attempt = 0; attempt < 3; attempt++) {
      if (!/\\/edit\\//.test(page.url())) {
        await page.keyboard.press('Escape').catch(() => {})
        await page.mouse.move(5, 5)
        await page.waitForTimeout(500)
        const box = await tile.boundingBox().catch(() => null)
        if (!box) { why.push('nobox'); await page.waitForTimeout(1500); continue }
        await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2)
        await page.waitForURL(/\\/edit\\//, { timeout: 10000 }).catch(() => {})
        await page.waitForTimeout(2500)
      }
      const dlBtn = page.getByRole('button', { name: '下载媒体内容' })
      if (!(await dlBtn.isVisible().catch(() => false))) { why.push('nobtn'); await page.waitForTimeout(1500); continue }
      await dlBtn.hover({ force: true }).catch(() => {})
      await page.waitForTimeout(500)
      await dlBtn.click({ force: true, timeout: 5000 }).catch(() => {})
      const item = page.getByRole('menuitem').filter({ hasText: '原始尺寸' }).first()
      if (!(await item.waitFor({ state: 'visible', timeout: 4000 }).then(() => true, () => false))) { why.push('noitem'); continue }
      // 必须像真人一样：鼠标移过去（悬停）、再按下抬起；force 点击不会真触发下载（用户指出，实测验证）
      const b = await item.boundingBox()
      await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2, { steps: 5 })
      await page.waitForTimeout(400)
      await page.mouse.down(); await page.waitForTimeout(80); await page.mouse.up()
      await page.waitForTimeout(1500)
      return { opened: '详情页下载', picked: '原始尺寸', attempt }
    }
    return { opened: null, picked: null, url: page.url(), why }
  }`
  let file = null
  for (let round = 1; round <= 5 && !file; round++) {
    const menu = runCode(script)
    log(`menu (round ${round}): ` + JSON.stringify(menu))
    if (!menu?.picked) continue
    // Flow shows "视频已下载" even when Chrome wrote nothing (seen on roughly every other click), so a round without a file is simply repeated
    const deadline = Date.now() + (round < 5 ? 12000 : 40000)
    while (Date.now() < deadline && !file) {
      await new Promise(r => setTimeout(r, 1000))
      const fresh = dlDirs.flatMap(d => fs.readdirSync(d).map(f => path.join(d, f))).filter(f => /\.(mp4|webm)$/i.test(f) && fs.statSync(f).mtimeMs >= t0)
      if (fresh.length) {
        const newest = fresh.sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)[0]
        if (fs.statSync(newest).size > 50_000) file = newest
      }
    }
  }
  if (!file) throw new RealError('DOWNLOAD', `no new video appeared in ${dlDirs.join(' | ')}`)
  fs.mkdirSync(path.dirname(path.resolve(out)), { recursive: true })
  fs.copyFileSync(file, out)
  const bytes = fs.statSync(out).size
  // 复制完就删下载文件夹里的原件，不让它越积越多（Chrome 的下载列表里会显示「已删除」，没关系）
  try { fs.unlinkSync(file) } catch (e) { log('could not remove the original download: ' + e.message) }
  log(`saved ${out} (${(bytes / 1e6).toFixed(1)} MB)`)
  return bytes
}

/** A new Flow project from the account's home page; its id (from the URL) goes into flow-real.json. */
async function newProject(account) {
  ensureAttached()
  const r = runCode(`async (page) => {
    page.setDefaultTimeout(30000)
    await page.bringToFront().catch(() => {})
    await page.goto('https://flow.google.com/u/${account}/', { waitUntil: 'domcontentloaded', timeout: 60000 })
    await page.getByRole('button', { name: /新建项目|New project/ }).first().click({ timeout: 30000, force: true })
    await page.waitForURL(/project\\/[0-9a-f-]{36}/, { timeout: 30000 })
    return { ok: true, url: page.url() }
  }`)
  const id = String(r?.url ?? '').match(/project\/([0-9a-f-]{36})/)?.[1]
  if (!id) throw new RealError('PROJECT', 'no project id after "new project": ' + JSON.stringify(r).slice(0, 200))
  fs.mkdirSync(path.dirname(CONFIG), { recursive: true })
  fs.writeFileSync(CONFIG, JSON.stringify({ ...readConfig(), project: id, account }, null, 2))
  log(`new project ${id} (account /u/${account}) written to ${path.relative(root, CONFIG)}`)
  console.log(JSON.stringify({ ok: true, project: id, account }))
}

main().then(dropLock, e => {
  const code = e.code && /^[A-Z]+$/.test(e.code) ? e.code : 'SUBMIT'
  console.error('FAILED ' + e.message)
  console.log(JSON.stringify({ ok: false, code, error: e.message }))
  dropLock()
  process.exit(1)
})
