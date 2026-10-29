// One-time login: opens a visible Chrome window on Flow. Sign in to Google there; the window closes itself once Flow shows your account.
// Stop the server first (POST /shutdown): one profile, one Chrome.
import { openFlow, signedIn } from './session.mjs'

const ctx = await openFlow({ headless: false })
const page = ctx.pages()[0] ?? await ctx.newPage()
const closedByHand = () => { console.log('window closed before the login finished'); process.exit(1) }
ctx.chrome.on('exit', closedByHand)
if (!(await signedIn(page))) {
  console.log('Not signed in: sign in to Google in the opened window (up to 10 minutes).')
  await page.goto('https://flow.google.com/')
  const btn = page.getByRole('button', { name: /使用 Google Flow 创建|Create with Flow/ }).first()
  await btn.click({ timeout: 15000 }).catch(() => {})
  const t0 = Date.now()
  while (Date.now() - t0 < 600000) {
    if (page.url().startsWith('https://flow.google.com') && await signedIn(page)) break
    await page.waitForTimeout(3000)
  }
}
console.log((await signedIn(page)) ? 'SIGNED IN: profile saved.' : 'Timed out without a login.')
ctx.chrome.off('exit', closedByHand)
await ctx.close()
