// node scripts/flow/server.mjs [--port 8765]
// The resident Flow browser (§169): one signed-in Chrome kept open, every job in a window of its own, so several videos run at once and the
// browser is never killed in the middle of a job (a hard kill can lose Google's rotated session cookie and sign the profile out).
// The backend starts it when it first needs Flow (videojob.ensure_server); it outlives backend restarts.
//   GET  /health                                                       -> {ok, jobs}
//   POST /video {image, prompt, out, model?, seconds?, ref?, project?, tag?} -> text stream: the job's log lines, then one JSON verdict line
//   POST /balance                                                      -> {ok, balance}
//   POST /project                                                      -> {ok, id}: a new empty Flow project (one per parallel slot)
//   POST /shutdown                                                     -> closes the browser cleanly and exits
import http from 'node:http'
import fs from 'node:fs'
import { openFlow } from './session.mjs'
import { inTab, runJob, generate, downloadNewest, readBalance, lock, unlock, log, FlowError } from './flow.mjs'

const arg = n => { const i = process.argv.indexOf('--' + n); return i < 0 ? undefined : process.argv[i + 1] }
const PORT = Number(arg('port') ?? process.env.FLOW_PORT ?? 8765)
// FLOW_CDP_URL set = use the browser the user is browsing in (§429); otherwise a browser of our own on a profile of our own.
const MODE = process.env.FLOW_CDP_URL ? `attached to ${process.env.FLOW_CDP_URL}` : 'own profile'

lock()
// Where our traffic leaves (§421): Flow's risk checks score the exit address, a datacenter/VPN address together with a zh-CN browser is what
// the "unusual activity" notice looks like. Printed at startup and on every rejection, so a node switch can be seen in the log.
const egress = async () => {
  const r = await fetch('https://ipinfo.io/json', { signal: AbortSignal.timeout(8000) }).then(r => r.json(), () => null)
  return r?.ip ? `${r.ip} ${r.org ?? ''} (${r.country ?? '?'}, browser clock is ${Intl.DateTimeFormat().resolvedOptions().timeZone})` : 'exit address unknown'
}
// A normal visible window by default; FLOW_OFFSCREEN=1 puts the windows off-screen again (a page can read where its window is).
const ctx = await openFlow({ headless: process.env.FLOW_OFFSCREEN === '1' })
// The first job waits for a plain visit to the Flow home page (no scripted mouse movement).
const warmedUp = (async () => {
  const page = await ctx.openPage()
  let webdriver = 'unknown'
  try {
    await page.goto('https://flow.google.com/', { waitUntil: 'domcontentloaded', timeout: 40000 })
    await page.waitForTimeout(8000)
    // the one thing a risk check reads that we can still get wrong (§421): it must read false
    webdriver = await page.evaluate(() => navigator.webdriver).catch(() => 'unknown')
  } catch (e) { console.error('warm-up:', e.message.slice(0, 120)) } finally { await page.close().catch(() => {}) }
  log(`warm-up done: navigator.webdriver=${webdriver}, exit ${await egress()}`)
})()
let jobs = 0
let closing = false
const shutdown = async () => {
  if (closing) return
  closing = true
  await ctx.close().catch(() => {})
  unlock()
  process.exit(0)
}
ctx.chrome?.on('exit', () => { unlock(); if (!closing) process.exit(1) })   // the browser died: exit, the backend starts a new server (own-browser mode only)
for (const sig of ['SIGINT', 'SIGTERM', 'SIGBREAK']) process.on(sig, shutdown)

const body = req => new Promise((ok, bad) => {
  let s = ''
  req.on('data', c => { s += c })
  req.on('end', () => { try { ok(s ? JSON.parse(s) : {}) } catch (e) { bad(e) } })
})
const verdict = e => ({ ok: false, code: e.code ?? 'ERROR', error: e.message.split('\n')[0] })
const json = (res, o) => { res.writeHead(200, { 'content-type': 'application/json' }); res.end(JSON.stringify(o)) }

// A plain queue (§388): one video at a time, from opening its window to the finished download, then a pause before the next. Overlapping
// jobs (starts spaced out, submits spaced out, a gate that waited for "generating") were still rejected as unusual activity, so nothing overlaps.
// FLOW_CONCURRENCY raises the number of jobs that run at once; FLOW_JOB_GAP_S is the pause after each job.
const LIMIT = Number(process.env.FLOW_CONCURRENCY ?? 1)
const JOB_GAP_MS = Number(process.env.FLOW_JOB_GAP_S ?? 15) * 1000
// A job Flow rejects as "unusual activity" fails and is not asked again on its own (§409). 被拒之后整体退后（§431）：
// 后台记录显示拒绝一旦成片出现，接下来几小时几乎全拒，而且每次重试都在加深它。FLOW_BACKOFF_MIN 可调（0 = 关）。
const BACKOFF_MS = Number(process.env.FLOW_BACKOFF_MIN ?? 60) * 60 * 1000
let rejectedUntil = 0
let running = 0
const waiting = []
const takeTurn = () => new Promise(go => { if (running < LIMIT) { running++; go() } else waiting.push(go) })
const giveTurn = () => setTimeout(() => { const next = waiting.shift(); if (next) next(); else running-- }, JOB_GAP_MS)

async function video(b, res) {
  res.writeHead(200, { 'content-type': 'text/plain; charset=utf-8' })
  const sink = line => { res.write(line + '\n'); console.error(`${b.tag ?? ''} ${line}`) }
  let out
  try {
    if (!b.image || !b.out || !b.prompt?.trim()) throw new FlowError('SUBMIT', 'video needs image, prompt and out')
    if (!fs.existsSync(b.image)) throw new FlowError('NOREF', `image not found: ${b.image}`)
    if (Date.now() < rejectedUntil) throw new FlowError('COOLDOWN', `Flow flagged unusual activity: paused for another ${Math.ceil((rejectedUntil - Date.now()) / 60000)} more minutes`)
    await warmedUp
    sink('queued')
    await takeTurn()
    try {
      out = await runJob(sink, () => inTab(ctx, async page => {
        const g = await generate(page, { image: b.image, refVideo: b.ref, prompt: b.prompt, seconds: b.seconds, model: b.model, aspect: b.aspect, resolution: b.resolution, dry: !!b.dry })
        if (g.dry) return { ok: true, ...g }
        await downloadNewest(page, b.out)
        return { ok: true, out: b.out, ...g, balance: await readBalance(page) }
      }, { project: b.project, tag: b.tag }))
    } finally { giveTurn() }
  } catch (e) {
    out = verdict(e)
    if (out.code === 'FAILED' && BACKOFF_MS > 0) {
      rejectedUntil = Date.now() + BACKOFF_MS
      log(`Flow rejected this one; backing off ${Math.round(BACKOFF_MS / 60000)} min before the next (FLOW_BACKOFF_MIN)`)
      log(`exit ${await egress()}`)
    }
  }
  res.end(JSON.stringify(out) + '\n')
}

/** A new project from the Flow home page: its id is in the URL it opens. */
async function newProject() {
  const page = await ctx.newPage()
  try {
    await page.goto('https://flow.google.com/', { waitUntil: 'domcontentloaded', timeout: 40000 })
    await page.getByRole('button', { name: /新建项目|New project/ }).first().click({ timeout: 20000 })
    await page.waitForURL(/\/project\/[0-9a-f-]{36}/, { timeout: 30000 })
    return page.url().match(/\/project\/([0-9a-f-]{36})/)[1]
  } finally { await page.close().catch(() => {}) }
}

http.createServer(async (req, res) => {
  try {
    if (req.method === 'GET' && req.url === '/health') return json(res, { ok: true, jobs })
    if (req.method !== 'POST') return json(res, { ok: false, code: 'USAGE', error: 'unknown route' })
    const b = await body(req)
    if (req.url === '/shutdown') { json(res, { ok: true }); return shutdown() }
    jobs++
    try {
      if (req.url === '/video') return await video(b, res)
      if (req.url === '/balance') return json(res, { ok: true, balance: await inTab(ctx, readBalance) })
      if (req.url === '/project') return json(res, { ok: true, id: await newProject() })
      json(res, { ok: false, code: 'USAGE', error: 'routes: /health /video /balance /project /shutdown' })
    } finally { jobs-- }
  } catch (e) {
    if (!res.headersSent) json(res, verdict(e))
    else res.end()
  }
}).listen(PORT, '127.0.0.1', () => log(`server on 127.0.0.1:${PORT} (${MODE})`))
