// Layout check (HANDBOOK §55): spacing and page shells come from src/components/layout.tsx, not from class strings.
// Run by `npm run lint`. Skips components/ui (shadcn parts) and layout.tsx itself. A deliberate exception goes in ALLOW below,
// with the reason, so it is reviewed instead of silently passing.
import { readdirSync, readFileSync } from 'node:fs'
import { join, relative } from 'node:path'

const SRC = new URL('../src', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')
const SKIP = ['components/ui/', 'components/layout.tsx', 'api.gen.ts']
const ALLOW = [
  // [file, text of the string, why]
  ['ArtSpecPanel.tsx', 'inline-flex items-center gap-1', 'inline swatch next to text, not a layout row'],
]

const RULES = [
  { id: 'flex-gap', msg: 'hand-written flex gap: use stack()/row() from components/layout',
    test: s => /(^|\s)(flex|inline-flex)(\s|$)/.test(s) && /(^|\s)gap-(?!0(\s|$))[0-9.]+(\s|$)/.test(s) && !/(^|\s)grid/.test(s) },
  { id: 'page-shell', msg: 'hand-written page width: use <Page width=…> from components/layout',
    test: s => /(^|\s)max-w-(3xl|4xl|6xl)(\s|$)/.test(s) && /(^|\s)flex-col(\s|$)/.test(s) },
]

function* files(dir) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = join(dir, e.name)
    if (e.isDirectory()) yield* files(p)
    else if (/\.tsx$/.test(e.name)) yield p
  }
}

let bad = 0
for (const f of files(SRC)) {
  const rel = relative(SRC, f).split(String.fromCharCode(92)).join('/')
  if (SKIP.some(s => rel.startsWith(s) || rel === s)) continue
  const lines = readFileSync(f, 'utf8').split(/\r?\n/)
  lines.forEach((line, i) => {
    for (const m of line.matchAll(/["'`]([^"'`]*)["'`]/g)) {
      const s = m[1]
      if (ALLOW.some(([af, at]) => af === rel && s.includes(at))) continue
      for (const r of RULES) if (r.test(s)) { console.log(`${rel}:${i + 1}  [${r.id}] ${r.msg}\n    "${s.slice(0, 90)}"`); bad++ }
    }
  })
}
if (bad) { console.log(`\n${bad} layout problem(s). See docs/HANDBOOK.md §55.`); process.exit(1) }
console.log('layout check: ok')
