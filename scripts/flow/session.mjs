// Shared Playwright session for Google Flow: one persistent profile, so the login is done once (headed) and reused headless.
import { chromium } from '../../web/node_modules/@playwright/test/index.mjs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
export const PROFILE = path.join(root, 'projects/echo/local/flow-profile')   // projects/*/local/ is git-ignored

export async function openFlow({ headless = true, slowMo = 0 } = {}) {
  // real Chrome + no automation banner: Google refuses sign-in in the bundled Chromium
  return chromium.launchPersistentContext(PROFILE, {
    channel: 'chrome', headless, slowMo, viewport: { width: 1400, height: 900 },
    ignoreDefaultArgs: ['--enable-automation'],
    args: ['--disable-blink-features=AutomationControlled'],
  })
}

/** True when Flow shows the project list (its project buttons) instead of the landing or sign-in page. */
export async function signedIn(page) {
  await page.goto('https://flow.google.com/', { waitUntil: 'domcontentloaded' })
  await page.waitForTimeout(5000)
  if (!page.url().startsWith('https://flow.google.com')) return false
  return page.getByRole('button', { name: /删除项目|Delete project|修改项目标题|Edit project title/ }).first().isVisible().catch(() => false)
}
