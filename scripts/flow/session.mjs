// Shared browser session for Google Flow: one persistent profile, so the login is done once and reused.
// Several videos at once (§169): server.mjs keeps this one browser open and runs each job in a tab of its own.
// Google's risk checks (§169): the browser is the installed Chrome started by us like a normal one — no Playwright launch flags
// (--no-sandbox, --enable-automation…), never headless (its user agent says HeadlessChrome) — and Playwright only attaches over the
// DevTools port. "Headless" here means the normal window placed off-screen.
import { chromium } from '../../frontend/node_modules/@playwright/test/index.mjs'
import { spawn } from 'node:child_process'
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const MAIN = path.join(root, 'projects/echo/local/flow-profile')   // projects/*/local/ is git-ignored
export const PROFILE = MAIN
const CHROME = process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe'

/** Starts Chrome on the profile and attaches to it. Returns its context; ctx.close() closes Chrome the normal way (cookies are flushed),
 *  ctx.chrome is the process. */
export async function openFlow({ headless = true, slowMo = 0 } = {}) {
  const portFile = path.join(PROFILE, 'DevToolsActivePort')
  fs.rmSync(portFile, { force: true })
  const args = [`--user-data-dir=${PROFILE}`, '--remote-debugging-port=0', '--no-first-run', '--no-default-browser-check', '--window-size=1000,900']
  // off-screen, so it must not be throttled as a hidden window
  if (headless) args.push('--window-position=-2400,-2400', '--disable-backgrounding-occluded-windows', '--disable-renderer-backgrounding', '--disable-background-timer-throttling')
  const chrome = spawn(CHROME, [...args, 'about:blank'], { stdio: 'ignore' })
  let port
  for (let i = 0; i < 100 && !port; i++) {
    await new Promise(r => setTimeout(r, 200))
    port = fs.existsSync(portFile) && Number(fs.readFileSync(portFile, 'utf8').split('\n')[0])
  }
  if (!port) { chrome.kill(); throw new Error('Chrome did not open its DevTools port (is another Chrome running on this profile?)') }
  const browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`, { slowMo })
  const ctx = browser.contexts()[0]
  const exited = new Promise(r => chrome.once('exit', r))
  ctx.chrome = chrome
  // a job gets a window of its own, not a tab: a background tab gets no animation frames, so Flow's menus never finish opening (§169)
  ctx.openPage = async () => {
    const cdp = await browser.newBrowserCDPSession()
    const opened = ctx.waitForEvent('page')
    const { targetId } = await cdp.send('Target.createTarget', { url: 'about:blank', newWindow: true })
    if (headless) {
      const { windowId } = await cdp.send('Browser.getWindowForTarget', { targetId })
      await cdp.send('Browser.setWindowBounds', { windowId, bounds: { left: -2400, top: -2400, width: 1000, height: 900 } })
    }
    await cdp.detach().catch(() => {})
    return opened
  }
  ctx.close = async () => {
    await (await browser.newBrowserCDPSession()).send('Browser.close').catch(() => {})
    await Promise.race([exited, new Promise(r => setTimeout(r, 10000))])
  }
  return ctx
}

/** True when Flow shows the project list (its project buttons) instead of the landing or sign-in page. */
export async function signedIn(page) {
  await page.goto('https://flow.google.com/', { waitUntil: 'domcontentloaded' })
  await page.waitForTimeout(5000)
  if (!page.url().startsWith('https://flow.google.com')) return false
  return page.getByRole('button', { name: /删除项目|Delete project|修改项目标题|Edit project title/ }).first().isVisible().catch(() => false)
}
