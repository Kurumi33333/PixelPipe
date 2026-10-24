// Review of a roster change proposal (handbook §43, §44): left a dashboard of what changes in the roster, right the diff of the
// world documents it rewrites, as a diff or rendered (§45). Picking an asset on the left finds it there. Nothing is written before "采用并落库".
import { ArrowDownIcon, ArrowUpIcon, EyeIcon, FileDiffIcon, FileTextIcon, LinkIcon, MinusIcon, PencilIcon, PlusIcon, SearchIcon, TriangleAlertIcon, Undo2Icon } from 'lucide-react'
import { memo, useEffect, useMemo, useRef, useState } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { api, CATEGORY_LABEL, type AssetCategory, type RosterProposal } from './api'
import { docKind, isolated } from './DocPreview'
import type { useRosterMutations } from './queries'
import { row, stack } from '@/components/layout'

export const KIND: Record<RosterProposal['kind'], string> = { analyze: '分析世界观', add: '追加', remove: '删除', adopt: '收编已有资产' }
export const STATUS: Record<RosterProposal['status'], { label: string; cls?: string }> = {
  pending: { label: '待审核' }, applied: { label: '已落库', cls: 'bg-pass/15 text-pass' }, rejected: { label: '已放弃' }, rolled_back: { label: '已回滚' },
}
const catLabel = (c: string | null | undefined) => (c ? CATEGORY_LABEL[c as AssetCategory] ?? c : '未分类')

type Section = 'add' | 'remove' | 'update' | 'link'
const SECTION: Record<Section, { label: string; icon: typeof PlusIcon; tone: string; bar: string }> = {
  add: { label: '新增', icon: PlusIcon, tone: 'text-pass', bar: 'bg-pass' },
  remove: { label: '删除', icon: MinusIcon, tone: 'text-fail', bar: 'bg-fail' },
  update: { label: '改分类', icon: PencilIcon, tone: 'text-warn', bar: 'bg-warn' },
  link: { label: '关联', icon: LinkIcon, tone: 'text-echo', bar: 'bg-echo' },
}

/** One row of the dashboard, whatever kind of change it is. */
interface Item { section: Section; id: string; name: string; category: string | null; meta: string; note: string }

function items(p: RosterProposal): Item[] {
  return [
    ...p.add.map(a => ({ section: 'add' as const, id: a.id, name: a.name, category: a.category,
      meta: [catLabel(a.category), a.race, a.character_id && '已建成'].filter(Boolean).join(' · '), note: a.idea })),
    ...p.remove.map(r => ({ section: 'remove' as const, id: r.id, name: r.name, category: null, meta: '', note: r.reason })),
    ...p.update.map(u => ({ section: 'update' as const, id: u.id, name: u.name, category: u.category,
      meta: `${catLabel(u.was.category)}${u.was.race ? ` · ${u.was.race}` : ''} → ${catLabel(u.category)}${u.race ? ` · ${u.race}` : ''}`, note: '' })),
    ...p.link.map(l => ({ section: 'link' as const, id: l.id, name: l.name, category: null, meta: '', note: '设定集里的未建条目与同 ID 的已有资产接上' })),
  ]
}

/** A diff line with its line numbers in the document before / after; hunks start with a `hunk` row. */
interface Line { sign: ' ' | '+' | '-' | '@'; text: string; old?: number; new?: number }
interface FileDiff { name: string; lines: Line[]; added: number; removed: number }

/** The unified diff split per document ("--- name（现在）" / "+++ name（采用后）" open each one), with line numbers. */
export function parseDiff(diff: string[]): FileDiff[] {
  const files: FileDiff[] = []
  let o = 0, n = 0
  for (let i = 0; i < diff.length; i++) {
    const l = diff[i]
    if (l.startsWith('--- ') && diff[i + 1]?.startsWith('+++ ')) { files.push({ name: l.slice(4).replace(/（现在）$/, ''), lines: [], added: 0, removed: 0 }); i++; continue }
    const f = files[files.length - 1]
    if (!f) continue
    const h = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(l)
    if (h) { o = +h[1]; n = +h[2]; f.lines.push({ sign: '@', text: `第 ${n} 行附近` }); continue }
    if (l.startsWith('+')) { f.lines.push({ sign: '+', text: l.slice(1), new: n++ }); f.added++ }
    else if (l.startsWith('-')) { f.lines.push({ sign: '-', text: l.slice(1), old: o++ }); f.removed++ }
    else f.lines.push({ sign: ' ', text: l.slice(1), old: o++, new: n++ })
  }
  return files
}

export function ProposalDialog({ pid, proposal: p, onClose, m }: { pid: string; proposal: RosterProposal | null; onClose: () => void; m: ReturnType<typeof useRosterMutations> }) {
  return (
    <Dialog open={!!p} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="flex h-[92svh] w-[96vw] max-w-[1400px] flex-col gap-0 overflow-hidden p-0 sm:max-w-[1400px]" data-testid="proposal-dialog">
        {p && <Review key={p.id} pid={pid} p={p} onClose={onClose} m={m} />}
      </DialogContent>
    </Dialog>
  )
}

function Review({ pid, p, onClose, m }: { pid: string; p: RosterProposal; onClose: () => void; m: ReturnType<typeof useRosterMutations> }) {
  const busy = m.decide.isPending
  const decide = async (action: 'apply' | 'reject' | 'rollback') => { await m.decide.mutateAsync({ id: p.id, action }); if (action !== 'apply') onClose() }
  const all = useMemo(() => items(p), [p])
  const files = useMemo(() => parseDiff(p.diff), [p.diff])
  const [focus, setFocus] = useState<Item | null>(null)
  // how often each asset shows up in the diff's changed lines: an added one never written into the prose stands out
  const hits = useMemo(() => {
    const out = new Map<string, number>()
    for (const it of all) out.set(it.id, files.reduce((s, f) => s + f.lines.filter(l => (l.sign === '+' || l.sign === '-') && l.text.includes(it.name)).length, 0))
    return out
  }, [all, files])

  return (
    <>
      <DialogHeader className="border-b px-5 py-4 pr-12">
        <DialogTitle className={row('sm', { align: 'center', wrap: true })}>
          {KIND[p.kind]}方案 #{p.id}
          <Badge variant="secondary" className={STATUS[p.status].cls}>{STATUS[p.status].label}</Badge>
          <span className="text-xs font-normal text-muted-foreground">{p.created_at.slice(0, 16).replace('T', ' ')}</span>
        </DialogTitle>
        <DialogDescription>
          {p.request ? `你的要求：${p.request}` : p.kind === 'adopt' ? '不经 Agent：把已经建成、但设定集里没有的资产补进清单和资产档案，资产本身和进度都不动。' : '由 Agent 根据世界观起草。'}
        </DialogDescription>
      </DialogHeader>

      <div className="grid min-h-0 flex-1 grid-rows-[auto_minmax(420px,1fr)] overflow-y-auto md:grid-cols-[minmax(320px,5fr)_7fr] md:grid-rows-1 md:overflow-hidden">
        <Dashboard p={p} all={all} hits={hits} focus={focus} onFocus={setFocus} />
        <DocPane pid={pid} prid={p.id} files={files} focus={focus} />
      </div>

      <footer className={cn(row('sm', { align: 'center', wrap: true }), 'border-t px-5 py-3')}>
        <p className="mr-auto min-w-0 text-xs text-muted-foreground">
          {p.status === 'pending' && (p.stale ? '' : '采用后：资产清单和左边一致，右边的改动写入世界观原文件，写入前自动备份，可以回滚。')}
          {p.status === 'applied' && <>已落库{p.backup && '，落库前的资产清单和被改的世界观文档已备份'}。{p.can_rollback ? '这是最近一次落库，可以回滚。' : '只有最近一次落库、新增条目还没建成角色、且被改的文档之后没被替换时才能回滚。'}</>}
        </p>
        {p.status === 'pending' && (
          <>
            <Button variant="outline" onClick={() => decide('reject')} disabled={busy}>放弃</Button>
            <Button onClick={() => decide('apply')} disabled={busy || p.stale}>{busy && <Spinner data-icon="inline-start" />}采用并落库</Button>
          </>
        )}
        {p.status === 'applied' && p.can_rollback && (
          <Button variant="outline" onClick={() => decide('rollback')} disabled={busy}><Undo2Icon data-icon="inline-start" />回滚到落库前</Button>
        )}
        {p.status !== 'pending' && <Button onClick={onClose}>关闭</Button>}
      </footer>
    </>
  )
}

function Dashboard({ p, all, hits, focus, onFocus }: {
  p: RosterProposal; all: Item[]; hits: Map<string, number>; focus: Item | null; onFocus: (it: Item | null) => void
}) {
  const [section, setSection] = useState<Section | null>(null)
  const [cat, setCat] = useState<string | null>(null)
  const [q, setQ] = useState('')
  const count = (s: Section) => all.filter(i => i.section === s).length
  const cats = useMemo(() => {
    const m = new Map<string, number>()
    for (const i of all) if (i.section === 'add') m.set(i.category ?? '', (m.get(i.category ?? '') ?? 0) + 1)
    return [...m].sort((a, b) => b[1] - a[1])
  }, [all])
  const shown = all.filter(i => (!section || i.section === section) && (!cat || (i.section === 'add' && (i.category ?? '') === cat))
    && (!q || i.name.includes(q) || i.id.includes(q) || i.note.includes(q)))
  const total = all.length || 1

  return (
    <aside className={cn(stack('md'), 'md:min-h-0 border-b p-4 md:border-r md:border-b-0')} data-testid="proposal-dashboard">
      {p.summary && <p className="line-clamp-4 text-sm leading-6" title={p.summary}>{p.summary}</p>}
      {p.stale && <Alert variant="destructive"><AlertDescription>资产清单或世界观文档在起草之后变过了，这个方案不能再采用，请放弃后重新起草。</AlertDescription></Alert>}

      <div className="grid grid-cols-4 gap-2">
        {(Object.keys(SECTION) as Section[]).map(s => {
          const S = SECTION[s]
          const n = count(s)
          return (
            <button key={s} type="button" disabled={!n} onClick={() => { setSection(section === s ? null : s); setCat(null) }} data-testid={`stat-${s}`}
              aria-pressed={section === s}
              className={cn(stack('xs', 'start'), 'rounded-lg border bg-card px-2.5 py-2 text-left transition-colors hover:bg-accent disabled:opacity-45 disabled:hover:bg-card',
                section === s && 'border-primary ring-1 ring-primary')}>
              <span className={cn(row('xs', { align: 'center' }), 'text-xs text-muted-foreground')}><S.icon className={cn('size-3.5', S.tone)} />{S.label}</span>
              <span className={cn('text-2xl font-semibold tabular-nums', n ? S.tone : 'text-muted-foreground')}>{n}</span>
            </button>
          )
        })}
      </div>
      {/* proportion of each kind of change, at a glance */}
      <div className="flex h-1.5 overflow-hidden rounded-full bg-muted">
        {(Object.keys(SECTION) as Section[]).map(s => <div key={s} className={SECTION[s].bar} style={{ width: `${(count(s) / total) * 100}%` }} />)}
      </div>

      {cats.length > 1 && (
        <div className={row('xs', { wrap: true })} aria-label="新增资产的类别">
          {cats.map(([c, n]) => (
            <button key={c} type="button" onClick={() => { setCat(cat === c ? null : c); setSection('add') }} aria-pressed={cat === c}
              className={cn('rounded-full border px-2 py-0.5 text-xs transition-colors hover:bg-accent', cat === c && 'border-primary bg-accent')}>
              {catLabel(c || null)} <span className="tabular-nums text-muted-foreground">{n}</span>
            </button>
          ))}
        </div>
      )}

      {p.warnings.length > 0 && (
        <Alert className="border-warn/50 bg-warn/5" data-testid="proposal-warnings">
          <TriangleAlertIcon className="text-warn" />
          <AlertDescription>
            <ul className={cn(stack('xs'), 'text-foreground')}>{p.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul>
          </AlertDescription>
        </Alert>
      )}

      <div className="relative">
        <SearchIcon className="pointer-events-none absolute top-1/2 left-2.5 size-3.5 -translate-y-1/2 text-muted-foreground" />
        <Input value={q} onChange={e => setQ(e.target.value)} placeholder="按名称、ID 或描述筛选" className="h-8 pl-8 text-sm" aria-label="筛选改动" />
      </div>

      <ul className={cn(stack('xs'), '-mx-1 max-h-[45svh] min-h-0 flex-1 overflow-y-auto px-1 md:max-h-none')} data-testid="proposal-items">
        {shown.length === 0 && <li className="py-6 text-center text-xs text-muted-foreground">没有符合条件的改动</li>}
        {shown.map(it => {
          const S = SECTION[it.section]
          const n = hits.get(it.id) ?? 0
          const on = focus?.id === it.id && focus.section === it.section
          return (
            <li key={`${it.section}:${it.id}`} data-testid="proposal-item" data-section={it.section}>
              <button type="button" onClick={() => onFocus(on ? null : it)} aria-pressed={on}
                className={cn(row('sm', { align: 'start' }), 'w-full rounded-md border border-transparent px-2 py-1.5 text-left text-sm transition-colors hover:bg-accent',
                  on && 'border-primary/50 bg-accent')}>
                <span className={cn('mt-0.5 grid size-5 shrink-0 place-items-center rounded', S.tone, 'bg-current/10')}><S.icon className="size-3.5" /></span>
                <span className="flex min-w-0 flex-1 flex-col">
                  <span className={row('sm', { align: 'baseline' })}>
                    <b className="truncate font-medium">{it.name}</b>
                    <span className="truncate text-xs text-muted-foreground">{it.meta}</span>
                  </span>
                  {it.note && <span className="line-clamp-2 text-xs text-muted-foreground">{it.note}</span>}
                </span>
                <span title={n ? `差异里有 ${n} 行改动提到它，点击定位` : '差异里没有提到它'}
                  className={cn(row('xs', { align: 'center' }), 'mt-0.5 shrink-0 text-[11px] tabular-nums', n ? 'text-muted-foreground' : 'text-muted-foreground/50')}>
                  <FileTextIcon className="size-3" />{n}
                </span>
              </button>
            </li>
          )
        })}
      </ul>
    </aside>
  )
}

type Mode = 'diff' | 'preview'
type Side = 'after' | 'before'

/** Right column: the changed documents, as a line diff or rendered whole with the changed parts marked. */
function DocPane({ pid, prid, files, focus }: { pid: string; prid: number; files: FileDiff[]; focus: Item | null }) {
  const [mode, setMode] = useState<Mode>('diff')
  const [active, setActive] = useState(0)
  const file = files[Math.min(active, files.length - 1)]

  // a picked asset that is not in this document: switch to the first document that mentions it
  useEffect(() => {
    if (!focus || !file || file.lines.some(l => l.text.includes(focus.name))) return
    const other = files.findIndex(f => f.lines.some(l => l.text.includes(focus.name)))
    if (other >= 0) setActive(other)
  }, [focus]) // eslint-disable-line react-hooks/exhaustive-deps

  if (!file) {
    return (
      <section className="grid place-items-center p-6 text-center text-sm text-muted-foreground" data-testid="proposal-diff">
        <span className={stack('sm', 'center')}><FileDiffIcon className="size-8 opacity-40" />世界观文档没有变化</span>
      </section>
    )
  }
  return (
    <section className="flex min-h-0 flex-col bg-muted/20" data-testid="proposal-diff">
      <header className={cn(row('sm', { align: 'center', wrap: true }), 'border-b px-4 py-2')}>
        <h4 className="text-sm font-medium">世界观文档的改动</h4>
        <span className="text-xs text-muted-foreground">采用后写入原文件</span>
        <div className="ml-auto flex rounded-md border bg-background p-0.5 text-xs" role="group" aria-label="显示方式">
          {([['diff', '差异', FileDiffIcon], ['preview', '预览', EyeIcon]] as const).map(([k, label, Icon]) => (
            <button key={k} type="button" onClick={() => setMode(k)} aria-pressed={mode === k} data-testid={`pane-${k}`}
              className={cn(row('xs', { align: 'center' }), 'rounded px-2 py-0.5 transition-colors', mode === k ? 'bg-primary text-primary-foreground' : 'text-muted-foreground hover:text-foreground')}>
              <Icon className="size-3.5" />{label}
            </button>
          ))}
        </div>
      </header>
      {files.length > 1 && (
        <nav className={cn(row('xs'), 'overflow-x-auto border-b px-3 py-1.5')} aria-label="被改的文档">
          {files.map((f, i) => (
            <button key={f.name} type="button" onClick={() => setActive(i)} aria-pressed={i === active}
              className={cn(row('xs', { align: 'center' }), 'shrink-0 rounded-md px-2 py-1 text-xs hover:bg-accent', i === active && 'bg-background shadow-sm ring-1 ring-border')}>
              <FileTextIcon className="size-3.5 text-muted-foreground" />{f.name}
              <span className="tabular-nums text-pass">+{f.added}</span><span className="tabular-nums text-fail">−{f.removed}</span>
            </button>
          ))}
        </nav>
      )}
      {mode === 'diff' ? <DiffView key={file.name} file={file} focus={focus} /> : <PreviewView key={file.name} pid={pid} prid={prid} file={file} focus={focus} />}
    </section>
  )
}

/** "「name」 2 / 5 处 ↑ ↓": steps through the places a picked asset (or, in the preview, any change) shows up. */
function Stepper({ label, n, i, onGo, testid, note }: { label: string; n: number; i: number; onGo: (i: number) => void; testid: string; note: string }) {
  return (
    <span className={cn(row('xs', { align: 'center' }), 'shrink-0')} data-testid={testid}>
      <span className="text-muted-foreground">{label}</span>
      {n ? <span className="tabular-nums">{i + 1} / {n} 处</span> : <span className="text-muted-foreground">{note}</span>}
      <Button size="icon-xs" variant="ghost" aria-label="上一处" disabled={n < 2} onClick={() => onGo((i + n - 1) % n)}><ArrowUpIcon /></Button>
      <Button size="icon-xs" variant="ghost" aria-label="下一处" disabled={n < 2} onClick={() => onGo((i + 1) % n)}><ArrowDownIcon /></Button>
    </span>
  )
}

function DiffView({ file, focus }: { file: FileDiff; focus: Item | null }) {
  const [hit, setHit] = useState(0)
  const rows = useRef<(HTMLTableRowElement | null)[]>([])
  const matches = useMemo(() => (focus ? file.lines.flatMap((l, i) => (l.sign !== '@' && l.text.includes(focus.name) ? [i] : [])) : []), [focus, file])
  useEffect(() => setHit(0), [focus])
  useEffect(() => { if (matches.length) rows.current[matches[hit % matches.length]]?.scrollIntoView({ block: 'center', behavior: 'smooth' }) }, [matches, hit])
  const current = matches.length ? matches[hit % matches.length] : -1

  return (
    <div className="flex min-h-0 flex-1 flex-col" data-testid="proposal-diff-file">
      <div className={cn(row('sm', { align: 'center' }), 'px-4 py-1.5 text-xs')}>
        <FileDiffIcon className="size-3.5 shrink-0 text-muted-foreground" />
        <span className="truncate font-medium" title={file.name}>{file.name}</span>
        <span className="shrink-0 tabular-nums"><span className="text-pass">+{file.added}</span> <span className="text-fail">−{file.removed}</span></span>
        {focus && <span className="ml-auto"><Stepper testid="diff-focus" label={`「${focus.name}」`} n={matches.length} i={hit % (matches.length || 1)} onGo={setHit} note="这个文档里没有提到" /></span>}
      </div>
      <div className="min-h-0 flex-1 overflow-auto border-t bg-background">
        <table className="w-full border-collapse font-mono text-xs leading-5">
          <tbody>
            {file.lines.map((l, i) => l.sign === '@'
              ? (
                <tr key={i} ref={el => { rows.current[i] = el }} className="bg-muted/60 text-muted-foreground">
                  <td colSpan={4} className="px-3 py-0.5 font-sans">⋯ {l.text}</td>
                </tr>
              )
              : (
                <tr key={i} ref={el => { rows.current[i] = el }} data-sign={l.sign === '+' ? 'add' : l.sign === '-' ? 'del' : 'ctx'}
                  className={cn(l.sign === '+' && 'bg-pass/10', l.sign === '-' && 'bg-fail/10',
                    matches.includes(i) && 'bg-primary/10', i === current && 'outline-2 -outline-offset-2 outline-primary')}>
                  <td className="w-10 border-r px-1.5 text-right align-top text-muted-foreground/70 select-none tabular-nums">{l.old ?? ''}</td>
                  <td className="w-10 border-r px-1.5 text-right align-top text-muted-foreground/70 select-none tabular-nums">{l.new ?? ''}</td>
                  <td className={cn('w-5 text-center align-top select-none', l.sign === '+' ? 'text-pass' : l.sign === '-' ? 'text-fail' : '')}>{l.sign === ' ' ? '' : l.sign}</td>
                  <td className={cn('px-2 align-top break-all whitespace-pre-wrap', l.sign === '+' && 'text-pass', l.sign === '-' && 'text-fail')}>{l.text || ' '}</td>
                </tr>
              ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

/** What /doc-marks.js (public/) reports: it marks changed text in a rendered document, and runs inside previewed html pages too. */
interface Marks { changes: number; hits: number; inChanges: boolean }
declare global {
  interface Window { ppMarks?: { apply: (root: Element, o: { snippets: string[]; del: boolean; focus: string }) => Marks; go: (root: Element, i: number) => void } }
}

const entities = document.createElement('textarea')
/** A diff line as the reader sees it once rendered: tags, comments and markdown syntax dropped, entities decoded. */
function plain(s: string): string {
  entities.innerHTML = s.replace(/<!--[\s\S]*?-->/g, ' ').replace(/<[^>]*>/g, ' ')
    .replace(/^\s*(#{1,6}\s+|[-*+]\s+|\d+[.)]\s+|>\s*)/, '').replace(/\*\*|__|`/g, '').replace(/!?\[([^\]]*)\]\([^)]*\)/g, '$1')
  return entities.value
}

/** Markdown / text rendered once per document: marking edits this DOM, so React must not re-render it. */
const StaticDoc = memo(function StaticDoc({ text, kind }: { text: string; kind: 'md' | 'txt' }) {
  return kind === 'md'
    ? <article className="md-body mx-auto max-w-3xl rounded-md bg-card p-8 shadow-lg"><ReactMarkdown remarkPlugins={[remarkGfm]}>{text}</ReactMarkdown></article>
    : <article className="mx-auto max-w-3xl rounded-md bg-card p-8 text-sm leading-7 shadow-lg">{text.split('\n').map((l, i) => <div key={i} data-line className="min-h-7 whitespace-pre-wrap">{l}</div>)}</article>
})

function PreviewView({ pid, prid, file, focus }: { pid: string; prid: number; file: FileDiff; focus: Item | null }) {
  const [side, setSide] = useState<Side>('after')
  const [marks, setMarks] = useState<Marks | null>(null)
  const [at, setAt] = useState(0)
  const [text, setText] = useState<string | null>(null)
  const frame = useRef<HTMLIFrameElement>(null)
  const body = useRef<HTMLDivElement>(null)
  const kind = docKind(file.name)
  const url = api.proposalDoc(pid, prid, file.name, side)
  const snippets = useMemo(() => file.lines.filter(l => l.sign === (side === 'after' ? '+' : '-')).map(l => plain(l.text)), [file, side])
  const ask = useMemo(() => ({ snippets, del: side === 'before', focus: focus?.name ?? '' }), [snippets, side, focus])

  useEffect(() => {
    setMarks(null)
    if (kind === 'html') return
    let live = true
    setText(null)
    fetch(url).then(r => r.text()).then(t => { if (live) setText(t) }, () => { if (live) setText('读取失败') })
    return () => { live = false }
  }, [url, kind])
  // md / txt: mark in place once rendered
  useEffect(() => {
    if (kind === 'html' || text === null || !body.current || !window.ppMarks) return
    setMarks(window.ppMarks.apply(body.current, ask))
    setAt(0)
    window.ppMarks.go(body.current, 0)
  }, [ask, text, kind])
  // html: the page carries the same script on its own origin; talk to it by message
  useEffect(() => {
    if (kind !== 'html') return
    const post = () => frame.current?.contentWindow?.postMessage({ pp: 'apply', ...ask }, '*')
    const on = (e: MessageEvent) => {
      if (e.source !== frame.current?.contentWindow || !e.data) return
      if (e.data.pp === 'ready') post()
      if (e.data.pp === 'state') { setMarks({ changes: e.data.changes, hits: e.data.hits, inChanges: e.data.inChanges }); setAt(0) }
    }
    addEventListener('message', on)
    post()
    return () => removeEventListener('message', on)
  }, [ask, kind])

  const go = (i: number) => {
    setAt(i)
    if (kind === 'html') frame.current?.contentWindow?.postMessage({ pp: 'go', i }, '*')
    else if (body.current) window.ppMarks?.go(body.current, i)
  }
  const n = marks ? (focus ? marks.hits : marks.changes) : 0

  return (
    <div className="flex min-h-0 flex-1 flex-col" data-testid="proposal-preview" data-side={side}>
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'px-4 py-1.5 text-xs')}>
        <div className="flex rounded-md border bg-background p-0.5" role="group" aria-label="看哪一版">
          {([['after', '采用后'], ['before', '采用前']] as const).map(([k, label]) => (
            <button key={k} type="button" onClick={() => setSide(k)} aria-pressed={side === k}
              className={cn('rounded px-2 py-0.5', side === k ? 'bg-accent font-medium' : 'text-muted-foreground hover:text-foreground')}>{label}</button>
          ))}
        </div>
        <span className={cn(row('xs', { align: 'center' }), 'text-muted-foreground')}>
          <span className={cn('inline-block size-2.5 rounded-sm', side === 'after' ? 'bg-pass/60' : 'bg-fail/60')} />
          {side === 'after' ? '新增或改写的内容' : '会被删掉或改写的内容'}
        </span>
        <span className="ml-auto">
          {marks === null ? <Spinner className="size-3.5" />
            : focus ? <Stepper testid="preview-nav" label={`「${focus.name}」${marks.hits && !marks.inChanges ? '（在没改动的正文里）' : ''}`} n={n} i={at} onGo={go} note="这一版里没有提到" />
              : <Stepper testid="preview-nav" label="改动" n={n} i={at} onGo={go} note={side === 'after' ? '没有新增内容' : '没有删掉的内容'} />}
        </span>
      </div>
      {kind === 'html'
        ? <iframe key={url} ref={frame} src={isolated(url)} title={file.name} sandbox="allow-scripts allow-same-origin" className="min-h-0 flex-1 border-t bg-white" />
        : kind === 'other' ? <p className="m-auto text-sm text-muted-foreground">这个格式不能预览</p>
          : (
            <div ref={body} className="min-h-0 flex-1 overflow-y-auto border-t bg-stage/60 p-3" data-testid="preview-body">
              {text === null ? <Skeleton className="h-full w-full" /> : <StaticDoc text={text} kind={kind} />}
            </div>
          )}
    </div>
  )
}
