// Shared browser session for Google Flow.
//
// Two modes:
//  1. own browser (default): a persistent profile of our own, Chrome started by us, driven over the DevTools port.
//  2. real browser (FLOW_CDP_URL=http://127.0.0.1:9222): attach to the Chrome the user is already browsing in — no separate profile,
//     no second browser, the windows we open are extra windows of that browser and are closed again. Nothing of the user's is touched:
//     we never close that browser, never change its profile, and only close the windows we opened ourselves (§429).
//
// Google's risk checks (§169, §423): the browser is a normal, installed Chrome — no Playwright launch flags, never headless. Playwright only
// attaches over the DevTools port. "Headless" here means the normal window placed off-screen.
// navigator.webdriver (§421): Chrome 156 sets it to true when the port is asked for as 0 (`--remote-debugging-port=0`); a fixed port leaves it
// false, and attaching a client over that port does not turn it back on. So the port is picked here (a free one, or FLOW_DEBUG_PORT).
// Anti-detection patches (§428, pointless in practice): FLOW_STEALTH=0 turns them off.
import { chromium } from '../../frontend/node_modules/@playwright/test/index.mjs'
import { spawn } from 'node:child_process'
import fs from 'node:fs'
import net from 'node:net'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { STEALTH_INIT } from './stealth.mjs'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const MAIN = process.env.FLOW_PROFILE || path.join(root, 'projects/echo/local/flow-profile')   // projects/*/local/ is git-ignored
export const PROFILE = MAIN
export const CHROME = process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe'
/** Attach to an already running Chrome instead of starting one (the user's real browser, §429). */
export const CDP_URL = process.env.FLOW_CDP_URL || ''

/** A free local port for the DevTools endpoint (never 0: see the note at the top of this file). */
const debugPort = () => {
  if (process.env.FLOW_DEBUG_PORT) return Promise.resolve(Number(process.env.FLOW_DEBUG_PORT))
  return new Promise((ok, bad) => {
    const s = net.createServer()
    s.once('error', bad)
    s.listen(0, '127.0.0.1', () => { const { port } = s.address(); s.close(() => ok(port)) })
  })
}

/** The page size the selectors were written for (wide windows move the prompt into a side chat). */
export const VIEW = { width: 756, height: 801 }

/** Everything around the browser connection that both modes share. */
async function wire(ctx, browser, { killOnClose, headless }) {
  // 反检测补丁：默认**不注入**（§431：实测无用，而且真 Chrome 页面本来没有 chrome.runtime，注入反而多一个偏差）；FLOW_STEALTH=1 才开
  if (process.env.FLOW_STEALTH === '1') await ctx.addInitScript({ content: STEALTH_INIT }).catch(e => console.error('stealth init failed:', e.message))
  // a job gets a window of its own, not a tab: a background tab gets no animation frames, so Flow's menus never finish opening (§169)
  // Windows are opened one at a time: a page is claimed by "the next page event", so two openings at once could take each other's page.
  let opening = Promise.resolve()
  ctx.openPage = () => (opening = opening.then(openOne, openOne))
  const openOne = async () => {
    const cdp = await browser.newBrowserCDPSession()
    const opened = ctx.waitForEvent('page')
    const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank', newWindow: true })
    const { windowId } = await cdp.send('Browser.getWindowForTarget', { targetId })
    const page = await opened
    // The page size is the window's real size, not Playwright's viewport emulation (setViewportSize overrides the device metrics, so the page
    // sees a viewport that does not match its window: one of the things a risk check can read). The window frame is measured and corrected.
    let w = VIEW.width + 16, h = VIEW.height + 90
    const at = headless ? { left: -2400, top: -2400 } : {}
    for (let i = 0; i < 2; i++) {
      await cdp.send('Browser.setWindowBounds', { windowId, bounds: { ...at, windowState: 'normal', width: w, height: h } })
      const [iw, ih] = await page.evaluate(() => [innerWidth, innerHeight]).catch(() => [VIEW.width, VIEW.height])
      w += VIEW.width - iw; h += VIEW.height - ih
    }
    await cdp.send('Browser.setWindowBounds', { windowId, bounds: { ...at, width: w, height: h } })
    await cdp.detach().catch(() => {})
    return page
  }
  if (killOnClose) {
    ctx.close = async () => {
      await (await browser.newBrowserCDPSession()).send('Browser.close').catch(() => {})
      await Promise.race([killOnClose, new Promise(r => setTimeout(r, 10000))])
    }
  } else {
    // the real browser (§429): never send Browser.close to it, just drop our side of the connection
    ctx.close = async () => { /* the user's browser stays open; the process ends the CDP connection */ }
  }
  return ctx
}

/** Starts Chrome on our own profile and attaches to it (the default mode). */
export async function openFlow({ headless = true, slowMo = 0 } = {}) {
  if (CDP_URL) return attachFlow({ slowMo })
  const want = await debugPort()
  const args = [`--user-data-dir=${PROFILE}`, `--remote-debugging-port=${want}`, '--no-first-run', '--no-default-browser-check', '--window-size=1000,900',
    // The profile also carries the download managers' extensions (IDM, Xunlei: content scripts on every site, which Flow's "unusual activity"
    // notice names); nothing here needs an extension, so none is loaded.
    '--disable-extensions',
    // Blink's own automation feature, off (§428)
    '--disable-blink-features=AutomationControlled']
  // off-screen, so it must not be throttled as a hidden window
  if (!headless) args.push('--window-position=80,60')   // the profile remembers the off-screen spot of the hidden windows: a visible one (login) must not open there
  if (headless) args.push('--window-position=-2400,-2400', '--disable-backgrounding-occluded-windows', '--disable-renderer-backgrounding', '--disable-background-timer-throttling')
  const chrome = spawn(CHROME, [...args, 'about:blank'], { stdio: 'ignore' })
  let up = false
  for (let i = 0; i < 100 && !up; i++) {
    await new Promise(r => setTimeout(r, 200))
    up = await fetch(`http://127.0.0.1:${want}/json/version`).then(r => r.ok, () => false)
  }
  if (!up) { chrome.kill(); throw new Error('Chrome did not open its DevTools port (is another Chrome running on this profile, or the port taken?)') }
  const port = want
  // Chrome only writes DevToolsActivePort when it picks the port itself (§421): leave our own note, the tools and the probe use it.
  fs.writeFileSync(path.join(PROFILE, 'DevToolsPort'), String(port))
  const browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`, { slowMo })
  const exited = new Promise(r => chrome.once('exit', r))
  const ctx = await wire(browser.contexts()[0], browser, { killOnClose: exited, headless })
  ctx.chrome = chrome
  return ctx
}

/** Attaches to a Chrome that is already running (FLOW_CDP_URL): the user's real browser and profile (§429).
 *  Nothing of the user's is closed or changed; if Chrome is not running it is started on the normal profile with the port, and left open. */
export async function attachFlow({ slowMo = 0 } = {}) {
  const url = new URL(CDP_URL)
  const port = url.port || '9222'
  const probe = `http://${url.hostname}:${port}`
  const up = () => fetch(`${probe}/json/version`).then(r => r.ok, () => false)
  if (!(await up())) {
    if (process.env.FLOW_LAUNCH_REAL === '0') throw new Error(`nothing listening on ${probe}: start Chrome with --remote-debugging-port=${port}`)
    // Chrome only takes a debug port at launch, and only when no other Chrome uses the profile: start it on the normal profile
    spawn(CHROME, [`--remote-debugging-port=${port}`, '--restore-last-session'], { stdio: 'ignore', detached: true }).unref()
    let ready = false
    for (let i = 0; i < 150 && !ready; i++) { await new Promise(r => setTimeout(r, 200)); ready = await up() }
    if (!ready) throw new Error(`Chrome is running without a debug port (${probe} silent): quit Chrome completely and run the job again`)
  }
  const browser = await chromium.connectOverCDP(CDP_URL, { slowMo }).catch(e => {
    throw new Error(`could not attach to ${CDP_URL} (${e.message.split('\n')[0]})`)
  })
  const ctx = browser.contexts()[0]
  if (!ctx) throw new Error('no browser context on ' + CDP_URL)
  fs.writeFileSync(path.join(MAIN, 'DevToolsPort'), port)   // the tools (probe/trace) look the port up here
  return wire(ctx, browser, { killOnClose: null, headless: false })
}

/** True when Flow shows the project list (its project buttons) instead of the landing or sign-in page. */
export async function signedIn(page) {
  await page.goto('https://flow.google.com/', { waitUntil: 'domcontentloaded' })
  await page.waitForTimeout(5000)
  if (!page.url().startsWith('https://flow.google.com')) return false
  return page.getByRole('button', { name: /删除项目|Delete project|修改项目标题|Edit project title/ }).first().isVisible().catch(() => false)
}
