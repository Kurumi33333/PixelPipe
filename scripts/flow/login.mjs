// One-time login: opens a plain, visible Chrome window on Flow (the same profile the automation uses). Sign in to Google there, then close the
// window yourself; this script then checks that the profile is signed in.
// The sign-in has to happen in a Chrome that nothing is attached to: Google's sign-in page refuses a browser that is being driven over the
// DevTools port ("this browser or app may not be secure"). The automation only reuses the cookies afterwards.
// Stop the server first (POST /shutdown): one profile, one Chrome.
import { spawn } from 'node:child_process'
import { openFlow, signedIn, CHROME, PROFILE } from './session.mjs'

const chrome = spawn(CHROME, [`--user-data-dir=${PROFILE}`, '--no-first-run', '--no-default-browser-check', '--window-position=80,60', '--window-size=1000,900', '--disable-extensions', 'https://flow.google.com/'], { stdio: 'ignore' })
console.log('A Chrome window is open: sign in to Google there, then close the window.')
await new Promise(r => chrome.once('exit', r))
await new Promise(r => setTimeout(r, 2000))   // let the profile flush

const ctx = await openFlow({ headless: true })
const page = await ctx.newPage()
const ok = await signedIn(page)
console.log(ok ? 'SIGNED IN: profile saved.' : 'NOT signed in yet: run this again.')
await ctx.close()
process.exit(ok ? 0 : 1)
