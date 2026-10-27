// Dev server that comes back by itself. Vite sometimes dies on Windows with exit code 3221226505 (0xC0000409: a native
// part of the toolchain aborting, not a JS error), which left the frontend down until someone restarted it (HANDBOOK §93).
// Every abnormal exit is appended to node_modules/.tmp/dev-crash.log with its time and code, and Node writes a diagnostic
// report there when it can, so the next crash says where it happened.
import { spawn } from 'node:child_process'
import { appendFileSync, mkdirSync } from 'node:fs'
import { join } from 'node:path'

const root = join(import.meta.dirname, '..')
const logDir = join(root, 'node_modules', '.tmp')
const vite = join(root, 'node_modules', 'vite', 'bin', 'vite.js')
mkdirSync(logDir, { recursive: true })

let stopping = false
let fast = 0
for (const sig of ['SIGINT', 'SIGTERM']) process.on(sig, () => { stopping = true; process.exit(0) })

function run() {
  const started = Date.now()
  const child = spawn(process.execPath, ['--report-on-fatalerror', `--report-directory=${logDir}`, vite, ...process.argv.slice(2)],
    { cwd: root, stdio: 'inherit' })
  child.on('exit', (code, signal) => {
    if (stopping) return
    const line = `${new Date().toISOString()} vite exited code=${code} signal=${signal} after ${Math.round((Date.now() - started) / 1000)}s`
    appendFileSync(join(logDir, 'dev-crash.log'), line + '\n')
    console.error(`[dev-forever] ${line}, restarting`)
    fast = Date.now() - started < 5000 ? fast + 1 : 0
    if (fast >= 5) { console.error('[dev-forever] crashed 5 times within seconds of starting, giving up'); process.exit(1) }
    setTimeout(run, 1000)
  })
}
run()
