// Shared Playwright session for Google Flow: one persistent profile, so the login is done once (headed) and reused headless.
// Several videos at once (§168): each slot (FLOW_SLOT=1, 2…) has its own copy of the signed-in profile — one Chrome profile cannot be
// opened twice — cloned from the main one the first time it is used.
import { chromium } from '../../web/node_modules/@playwright/test/index.mjs'
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const MAIN = path.join(root, 'projects/echo/local/flow-profile')   // projects/*/local/ is git-ignored
const SLOT = Number(process.env.FLOW_SLOT || 0)
export const PROFILE = SLOT ? `${MAIN}-${SLOT}` : MAIN

// what a clone leaves out: the running-instance locks and the caches (they are rebuilt)
const SKIP = new Set(['SingletonLock', 'SingletonCookie', 'SingletonSocket', 'lockfile', 'Cache', 'Code Cache', 'GPUCache', 'GrShaderCache', 'ShaderCache', 'DawnCache', 'Service Worker'])

function cloneProfile() {
  if (PROFILE === MAIN || fs.existsSync(PROFILE)) return
  fs.cpSync(MAIN, PROFILE, { recursive: true, filter: src => !SKIP.has(path.basename(src)) })
}

export async function openFlow({ headless = true, slowMo = 0 } = {}) {
  cloneProfile()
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
