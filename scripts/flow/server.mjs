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

lock()
const ctx = await openFlow({ headless: true })
let jobs = 0
let closing = false
const shutdown = async () => {
  if (closing) return
  closing = true
  await ctx.close().catch(() => {})
  unlock()
  process.exit(0)
}
ctx.chrome.on('exit', () => { unlock(); if (!closing) process.exit(1) })   // the browser died: exit, the backend starts a new server
for (const sig of ['SIGINT', 'SIGTERM', 'SIGBREAK']) process.on(sig, shutdown)

const body = req => new Promise((ok, bad) => {
  let s = ''
  req.on('data', c => { s += c })
  req.on('end', () => { try { ok(s ? JSON.parse(s) : {}) } catch (e) { bad(e) } })
})
const verdict = e => ({ ok: false, code: e.code ?? 'ERROR', error: e.message.split('\n')[0] })
const json = (res, o) => { res.writeHead(200, { 'content-type': 'application/json' }); res.end(JSON.stringify(o)) }

// jobs start at least 5 s apart: four tabs loading a project at the same moment timed out (§169)
let nextStart = 0
const staggered = async () => {
  const wait = Math.max(0, nextStart - Date.now())
  nextStart = Math.max(Date.now(), nextStart) + 5000
  await new Promise(r => setTimeout(r, wait))
}

async function video(b, res) {
  res.writeHead(200, { 'content-type': 'text/plain; charset=utf-8' })
  const sink = line => { res.write(line + '\n'); console.error(`${b.tag ?? ''} ${line}`) }
  let out
  try {
    if (!b.image || !b.out || !b.prompt?.trim()) throw new FlowError('SUBMIT', 'video needs image, prompt and out')
    if (!fs.existsSync(b.image)) throw new FlowError('NOREF', `image not found: ${b.image}`)
    await staggered()
    out = await runJob(sink, () => inTab(ctx, async page => {
      const g = await generate(page, { image: b.image, refVideo: b.ref, prompt: b.prompt, seconds: b.seconds, model: b.model })
      await downloadNewest(page, b.out)
      return { ok: true, out: b.out, ...g, balance: await readBalance(page) }
    }, { project: b.project, tag: b.tag }))
  } catch (e) { out = verdict(e) }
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
}).listen(PORT, '127.0.0.1', () => log(`server on 127.0.0.1:${PORT}`))
