import { openFlow, signedIn } from './session.mjs'
const ctx = await openFlow({ headless: true })
const page = ctx.pages()[0] ?? await ctx.newPage()
console.log((await signedIn(page)) ? 'SIGNED IN (headless)' : 'NOT signed in')
await ctx.close()
