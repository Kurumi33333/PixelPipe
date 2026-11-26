// Change proposals compare roster and document changes. World analysis is a read-only candidate list with source excerpts.
import { ArrowDownIcon, ArrowUpIcon, EyeIcon, EyeOffIcon, FileDiffIcon, FileTextIcon, LinkIcon, ListChecksIcon, MinusIcon, PencilIcon, PlusIcon, ScanSearchIcon, SearchIcon, SparklesIcon, Trash2Icon, TriangleAlertIcon, Undo2Icon, UserRoundIcon } from 'lucide-react'
import { memo, useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { useIsMutating } from '@tanstack/react-query'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Choice } from '@/common'
import { useConfirm } from '@/components/confirm'
import { notify } from '@/lib/notify'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Press } from '@/components/press'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { LoadingState } from '@/components/states'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'
import { api, CATEGORY_LABEL, type AssetCategory, type QuickFields, type RosterEntry, type RosterProposal } from './api'
import { runUndo, undoable } from './undo'
import { docKind, isolated } from './DocPreview'
import type { useRosterMutations } from './queries'
import { row, stack } from '@/components/layout'
import { StatusBadge, toStatus, type Status } from './status'

export const KIND: Record<RosterProposal['kind'], string> = {
  analyze: '世界观分析', add: '增加资产', remove: '删除', adopt: '收编已有资产', edit: '改设定', delete: '彻底删除角色',
}
export const STATUS: Record<RosterProposal['status'], { label: string; status: Status }> = {
  pending: { label: '候选', status: 'candidate' }, applied: { label: '已采用', status: 'adopted' }, rejected: { label: '未采用', status: 'skipped' }, rolled_back: { label: '未采用', status: 'skipped' },
}
export const proposalStatus = (p: RosterProposal) => p.kind === 'analyze'
  ? { label: '候选分析', status: toStatus('candidate') }
  : STATUS[p.status]
const catLabel = (c: string | null | undefined) => (c ? CATEGORY_LABEL[c as AssetCategory] ?? c : '未分类')
const labelOf = (p: RosterProposal, key: string) => p.items.find(it => it.key === key)?.label ?? (key === 'catalog' ? '资产档案' : key)

type Section = 'add' | 'remove' | 'update' | 'link' | 'existing'
const SECTION: Record<Section, { label: string; icon: typeof PlusIcon; tone: string; bar: string }> = {
  add: { label: '新增', icon: PlusIcon, tone: 'text-pass', bar: 'bg-pass' },
  remove: { label: '删除', icon: MinusIcon, tone: 'text-fail', bar: 'bg-fail' },
  update: { label: '编辑 / 分类', icon: PencilIcon, tone: 'text-warn', bar: 'bg-warn' },
  link: { label: '关联', icon: LinkIcon, tone: 'text-echo', bar: 'bg-echo' },
  existing: { label: '资产清单', icon: ListChecksIcon, tone: 'text-echo', bar: 'bg-echo' },
}

/** One row of the dashboard, whatever kind of change it is. */
interface Item { section: Section; id: string; name: string; category: string | null; meta: string; note: string; source?: string; race?: string; template?: string; origin?: 'candidate' | 'managed' | 'suggestion' | 'proposal'; dismissed?: boolean }

function items(p: RosterProposal): Item[] {
  return [
    ...p.add.map(a => ({ section: 'add' as const, id: a.id, name: a.name, category: a.category,
      meta: [catLabel(a.category), a.race, a.character_id && '已建成'].filter(Boolean).join(' · '), note: a.idea, source: a.source, race: a.race, template: a.template, origin: 'candidate' as const })),
    ...p.remove.map(r => ({ section: 'remove' as const, id: r.id, name: r.name, category: null, meta: '', note: r.reason })),
    ...p.update.map(u => ({ section: 'update' as const, id: u.id, name: u.name, category: u.category,
      meta: u.fields && Object.keys(u.fields).length
        ? Object.entries(u.fields).map(([key, value]) => `${key} → ${String(value)}`).join(' · ')
        : `${catLabel(u.was.category)}${u.was.race ? ` · ${u.was.race}` : ''} → ${catLabel(u.category)}${u.race ? ` · ${u.race}` : ''}`,
      note: u.fields && Object.keys(u.fields).length ? '确认后同时更新资产清单、资产档案和相关文档。' : '这是已有资产的分类建议；当前记录没有修改。', origin: 'suggestion' as const, race: u.race })),
    ...p.link.map(l => ({ section: 'link' as const, id: l.id, name: l.name, category: null, meta: '', note: '设定集里的未建条目与同 ID 的已有资产接上' })),
  ]
}

function managedItems(roster: RosterEntry[]): Item[] {
  return roster.filter(entry => entry.stage === 'new').map(entry => ({ section: 'existing', id: entry.id, name: entry.name, category: entry.category,
    meta: [catLabel(entry.category), entry.race, '已加入资产清单'].filter(Boolean).join(' · '), note: entry.idea, source: entry.source,
    race: entry.race ?? '', template: entry.template, origin: 'managed' as const }))
}

const summarySaysNoDocChange = (summary: string) =>
  /(?:文档|原文|世界观文档)[^。；]{0,16}(?:不(?:作)?修改|不会(?:被)?修改|不变|无需修改|没有改动|未改动)|(?:不(?:作)?修改|不会(?:被)?修改|不变|无需修改|没有改动|未改动)[^。；]{0,16}(?:文档|原文)/.test(summary)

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

export function ProposalDialog({ pid, proposal: p, onClose, onProposalCreated, templates = {}, roster = [], m }: { pid: string; proposal: RosterProposal | null; onClose: () => void; onProposalCreated?: (id: number) => void; templates?: Record<string, { label: string }>; roster?: RosterEntry[]; m: ReturnType<typeof useRosterMutations> }) {
  return (
    <Dialog open={!!p} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="flex h-[92svh] w-[96vw] max-w-[1400px] flex-col gap-0 overflow-hidden p-0 sm:max-w-[1400px]" data-testid="proposal-dialog">
        {p && <Review key={p.id} pid={pid} p={p} onClose={onClose} onProposalCreated={onProposalCreated} templates={templates} roster={roster} m={m} />}
      </DialogContent>
    </Dialog>
  )
}

/** The same review, sitting in a page instead of a dialog (the roster's step 2 workspace, handbook §348). */
export function ProposalPanel({ pid, proposal: p, onClose, onProposalCreated, templates = {}, roster = [], m }: { pid: string; proposal: RosterProposal; onClose: () => void; onProposalCreated?: (id: number) => void; templates?: Record<string, { label: string }>; roster?: RosterEntry[]; m: ReturnType<typeof useRosterMutations> }) {
  return (
    <div className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-xl border bg-card" data-testid="proposal-panel">
      <Review key={p.id} embedded pid={pid} p={p} onClose={onClose} onProposalCreated={onProposalCreated} templates={templates} roster={roster} m={m} />
    </div>
  )
}

const PlainHeader = ({ className, children }: { className?: string; children: React.ReactNode }) => <div className={cn(stack('xs'), className)}>{children}</div>
const PlainTitle = ({ className, children }: { className?: string; children: React.ReactNode }) => <h2 className={cn('text-base font-semibold', className)}>{children}</h2>
const PlainDesc = ({ children }: { children: React.ReactNode }) => <p className="line-clamp-1 text-xs text-muted-foreground" title={typeof children === 'string' ? children : undefined}>{children}</p>

function Review({ embedded, pid, p, onClose, onProposalCreated, templates, roster, m }: { embedded?: boolean; pid: string; p: RosterProposal; onClose: () => void; onProposalCreated?: (id: number) => void; templates: Record<string, { label: string }>; roster: RosterEntry[]; m: ReturnType<typeof useRosterMutations> }) {
  const isAnalysis = p.kind === 'analyze'
  const Header = embedded ? PlainHeader : DialogHeader
  const Title = embedded ? PlainTitle : DialogTitle
  const Desc = embedded ? PlainDesc : DialogDescription
  const busy = m.decide.isPending
  const decide = async (action: 'apply' | 'reject' | 'rollback') => { await m.decide.mutateAsync({ id: p.id, action }); if (action !== 'apply') onClose() }
  const ask = useConfirm()
  const drafting = useIsMutating({ mutationKey: ['roster-draft'] })
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [analysisPanel, setAnalysisPanel] = useState<'detail' | 'role' | 'asset' | 'edit'>('detail')
  const [optimisticallyHidden, setOptimisticallyHidden] = useState<Set<string>>(new Set())
  const [showDismissed, setShowDismissed] = useState(false)
  const dismissedIds = useMemo(() => new Set(p.dismissed), [p.dismissed])
  const rawItems = useMemo(() => [...items(p).map(i => (i.origin === 'candidate' && dismissedIds.has(i.id) ? { ...i, dismissed: true } : i)), ...(isAnalysis ? managedItems(roster) : [])],
    [isAnalysis, p, roster, dismissedIds])
  const all = useMemo(() => rawItems.filter(item => !optimisticallyHidden.has(item.id)), [rawItems, optimisticallyHidden])
  const files = useMemo(() => parseDiff(p.diff), [p.diff])
  const [focus, setFocus] = useState<Item | null>(() => isAnalysis ? all[0] ?? null : null)
  const hide = (list: Item[]) => {
    const ids = list.map(i => i.id)
    setOptimisticallyHidden(current => new Set([...current, ...ids]))
    setSelected(current => { const next = new Set(current); ids.forEach(id => next.delete(id)); return next })
    setFocus(current => (current && ids.includes(current.id) ? null : current))
    setAnalysisPanel('detail')
  }
  const restore = (item: Item) => {
    setOptimisticallyHidden(current => { const next = new Set(current); next.delete(item.id); return next })
    setFocus(item)
  }
  // how often each asset shows up in the diff's changed lines: an added one never written into the prose stands out
  const hits = useMemo(() => {
    const out = new Map<string, number>()
    for (const it of all) out.set(it.id, files.reduce((s, f) => s + f.lines.filter(l => (l.sign === '+' || l.sign === '-') && l.text.includes(it.name)).length, 0))
    return out
  }, [all, files])

  // ---- the fast paths (handbook §351): direct writes with an undo, batches, and Codex drafts that run in the background
  const unselect = (ids: string[]) => setSelected(current => { const next = new Set(current); ids.forEach(id => next.delete(id)); return next })
  const drafted = (pr: RosterProposal, what: string) => notify.ok(`${what}已起草（方案 #${pr.id}）`, '确认差异后才会写入，上方也有「审核」按钮',
    onProposalCreated ? { actionProps: { children: '去审核', onClick: () => onProposalCreated(pr.id) } } : undefined)
  const wasOf = (it: Item, fields: QuickFields): QuickFields => {
    const was: Record<string, string | null | undefined> = { category: it.category, race: it.race ?? '', template: it.template, idea: it.note }
    return Object.fromEntries(Object.keys(fields).filter(k => was[k] != null).map(k => [k, was[k]])) as QuickFields
  }
  const setAside = async (list: Item[], on: boolean) => {
    const ids = list.filter(i => i.origin === 'candidate').map(i => i.id)
    if (!ids.length) { notify.info('已入清单的资产没有「不采用」', '想去掉它请用删除'); return }
    await m.dismiss.mutateAsync({ id: p.id, ids, dismissed: on })
    unselect(ids)
    undoable(on ? `已不采用 ${ids.length} 项` : `已恢复 ${ids.length} 项`, () => m.dismiss.mutate({ id: p.id, ids, dismissed: !on }), on ? '在「未采用」里可以恢复' : undefined)
  }
  const adopt = async (list: Item[]) => {
    const ids = list.filter(i => i.origin === 'candidate').map(i => i.id)
    if (!ids.length) { notify.info('这些已经在资产清单里了'); return }
    const next = await m.selectCandidates.mutateAsync({ id: p.id, ids })
    const done = await m.decide.mutateAsync({ id: next.id, action: 'apply' })
    unselect(ids)
    if (done.status !== 'applied') { notify.warn('没能直接加入，已留成待审核方案', '原文或清单变过了，去审核处理'); onProposalCreated?.(next.id); return }
    undoable(`已加入资产清单 ${ids.length} 项`, () => m.decide.mutate({ id: done.id, action: 'rollback' }))
  }
  const reviewFirst = async (list: Item[]) => {
    const next = await m.selectCandidates.mutateAsync({ id: p.id, ids: list.filter(i => i.origin === 'candidate').map(i => i.id) })
    onProposalCreated?.(next.id)
  }
  const quick = async (list: Item[], fields: QuickFields) => {
    const cands = list.filter(i => i.origin === 'candidate'), listed = list.filter(i => i.origin === 'managed')
    const undos: (() => Promise<unknown>)[] = []
    if (cands.length) {
      await m.quickCandidates.mutateAsync({ id: p.id, ids: cands.map(i => i.id), fields })
      undos.push(async () => { for (const c of cands) await m.quickCandidates.mutateAsync({ id: p.id, ids: [c.id], fields: wasOf(c, fields) }) })
    }
    if (listed.length) {
      const made = await m.quickEntries.mutateAsync({ ids: listed.map(i => i.id), fields })
      if (made.length) undos.push(async () => { for (const d of [...made].reverse()) await m.decide.mutateAsync({ id: d.id, action: 'rollback' }) })
    }
    if (!undos.length) return
    undoable(`已更新 ${list.length} 项`, () => { void (async () => { for (const u of undos) await u() })().catch(() => {}) })
  }
  const save = async (it: Item, fields: AssetFields) => {
    const { name, ...rest } = fields
    const changed: QuickFields = {}
    if (rest.category !== undefined && rest.category !== it.category) changed.category = rest.category
    if (rest.race !== undefined && (rest.race ?? '').trim() !== (it.race ?? '').trim()) changed.race = rest.race
    if (rest.template !== undefined && rest.template !== it.template) changed.template = rest.template
    if (rest.idea !== undefined && rest.idea.trim() !== it.note.trim()) changed.idea = rest.idea
    const rename = name?.trim() && name.trim() !== it.name ? name.trim() : ''
    if (!Object.keys(changed).length && !rename) { notify.info('没有变化'); return }
    setAnalysisPanel('detail')
    if (Object.keys(changed).length) await quick([it], changed)
    if (rename) {
      m[it.origin === 'managed' ? 'patch' : 'editCandidate'].mutateAsync(
        (it.origin === 'managed' ? { id: it.id, fields: { name: rename } } : { proposalId: p.id, id: it.id, fields: { name: rename } }) as never)
        .then(pr => drafted(pr, `改名「${it.name}」`)).catch(() => {})
    }
  }
  const remove = async (list: Item[]) => {
    const targets = list.filter(i => i.section === 'add' || i.section === 'existing')
    if (!targets.length) return
    if (!(await ask({ title: targets.length === 1 ? `从世界观删除「${targets[0].name}」？` : `从世界观删除这 ${targets.length} 项？`,
      description: 'Codex 会在后台起草删除方案（含原文差异）；你审核之后才会真正删除。', confirmLabel: '起草删除方案', danger: true }))) return
    hide(targets)
    const listed = targets.filter(i => i.origin === 'managed'), cands = targets.filter(i => i.origin === 'candidate')
    void (async () => {
      if (listed.length) {
        try { drafted(await m.plan.mutateAsync({ mode: 'remove', ids: listed.map(i => i.id) }), `删除 ${listed.length} 项`) } catch { listed.forEach(restore) }
      }
      for (const c of cands) {
        try { drafted(await m.removeCandidate.mutateAsync({ proposalId: p.id, id: c.id }), `删除「${c.name}」`) } catch { restore(c) }
      }
    })()
  }
  const quietly = <A extends unknown[]>(fn: (...args: A) => Promise<unknown>) => (...args: A) => { void fn(...args).catch(() => {}) }
  const act: Actions = {
    adopt: quietly(adopt), dismiss: quietly(setAside), edit: it => { setFocus(it); setAnalysisPanel('edit') }, remove: quietly(remove), quick: quietly(quick),
    rename: (it, name) => { void save(it, { name }).catch(() => {}) }, review: quietly(reviewFirst),
    add: (text, category) => {
      const t = text.trim()
      m.plan.mutateAsync({ mode: 'add', request: `新增一个资产：${t}。请补全设定并写回世界观 HTML。`, category })
        .then(pr => drafted(pr, `新增「${t.length > 12 ? `${t.slice(0, 12)}…` : t}」`)).catch(() => {})
    },
  }
  const picked = all.filter(i => selected.has(i.id))

  return (
    <>
      <Header className={cn('border-b', embedded ? 'px-4 py-2' : 'px-5 py-4 pr-12')}>
        <Title className={row('sm', { align: 'center', wrap: true })}>
          {isAnalysis ? `世界观分析结果 #${p.id}` : `${p.kind === 'edit' ? '资产设定' : KIND[p.kind]}方案 #${p.id}`}
          <StatusBadge status={proposalStatus(p).status} label={proposalStatus(p).label} />
          <span className="text-xs font-normal text-muted-foreground">{p.created_at.slice(0, 16).replace('T', ' ')}</span>
          {drafting > 0 && <span className={cn(row('xs', { align: 'center' }), 'ml-auto text-xs font-normal text-muted-foreground')} role="status" data-testid="drafting"><Spinner className="size-3.5" />Codex 起草中 {drafting}</span>}
        </Title>
        {!(embedded && isAnalysis) && <Desc>
          {isAnalysis ? '在这里管理世界观候选和未建资产：新增、编辑、删除或勾选加入。每项改动先生成审核提案，确认后再同步资产清单和 HTML。'
            : p.request ? `你的要求：${p.request}`
            : p.kind === 'adopt' ? '不经 Agent：把已经建成、但设定集里没有的资产补进清单和资产档案，资产本身和进度都不动。'
              : p.kind === 'edit' ? 'Codex 润色资产设定。确认后清单、资产档案和世界观段落一起写入。'
                : '由 Codex 根据世界观起草。'}
        </Desc>}
      </Header>

      <div className="grid min-h-0 flex-1 grid-rows-[auto_minmax(420px,1fr)] overflow-y-auto md:grid-cols-[minmax(320px,5fr)_7fr] md:grid-rows-1 md:overflow-hidden">
        <Dashboard p={p} all={all} hits={hits} files={files} focus={focus} onFocus={item => { setFocus(item); setAnalysisPanel('detail') }} selected={selected}
          onSelectMany={(ids, checked) => setSelected(current => { const next = new Set(current); ids.forEach(id => (checked ? next.add(id) : next.delete(id))); return next })}
          showDismissed={showDismissed} onShowDismissed={setShowDismissed} onAddRole={() => setAnalysisPanel('role')} onAddAsset={() => setAnalysisPanel('asset')} act={act} />
        {isAnalysis ? <AnalysisPane focus={focus} hasResults={all.length > 0} mode={analysisPanel} onModeChange={setAnalysisPanel}
          drafted={drafted} act={act} onSave={(it, fields) => { void save(it, fields).catch(() => {}) }} templates={templates} m={m} /> : <DocPane pid={pid} prid={p.id} files={files} focus={focus} />}
      </div>

      <footer className={cn(row('sm', { align: 'center', wrap: true }), 'border-t', embedded ? 'px-4 py-2' : 'px-5 py-3')}>
        {isAnalysis
          ? <AnalysisFooter picked={picked} act={act} onClose={onClose} />
          : <>
              <p className="mr-auto min-w-0 text-xs text-muted-foreground">
                {p.status === 'pending' && (p.stale ? '' : p.kind === 'edit' ? '采用后：资产清单、资产档案和右侧文档改动一起写入；写入前备份，失败时整体回滚。'
                  : '采用后：左侧资产条目和右侧文档改动一起写入；数字分别按条目数和文档行数统计。写入前备份，失败时整体回滚。')}
                {p.status === 'applied' && <>已落库{p.backup && '，落库前的资产清单和被改的世界观文档已备份'}。{p.backup_zip ? `删除前的备份：${p.backup_zip}` : p.can_rollback ? '这是最近一次落库，可以回滚。' : '只有最近一次落库、新增条目还没建成角色、且被改的文档之后没被替换时才能回滚。'}</>}
              </p>
              {p.status === 'pending' && (
                <>
                  <Button variant="outline" onClick={() => decide('reject')} disabled={busy}>放弃</Button>
                  <Button onClick={() => decide('apply')} disabled={busy || p.conflicts.some(c => c.key === 'catalog')}
                    variant="default">{busy && <Spinner data-icon="inline-start" />}{p.conflicts.some(c => c.key === 'catalog') ? '先对齐资产档案' : '采用并落库'}</Button>
                </>
              )}
              {p.status === 'applied' && p.can_rollback && (
                <Button variant="outline" onClick={() => decide('rollback')} disabled={busy}><Undo2Icon data-icon="inline-start" />回滚到落库前</Button>
              )}
              {p.status !== 'pending' && <Button onClick={onClose}>关闭</Button>}
            </>}
      </footer>
    </>
  )
}

/** What the list, the detail pane and the footer can do to items (handbook §351). Every one of them fails quietly: the mutation already told the user. */
interface Actions {
  adopt: (list: Item[]) => void
  dismiss: (list: Item[], on: boolean) => void
  edit: (it: Item) => void
  remove: (list: Item[]) => void
  quick: (list: Item[], fields: QuickFields) => void
  rename: (it: Item, name: string) => void
  add: (text: string, category: AssetCategory) => void
  review: (list: Item[]) => void
}

const rowKey = (i: Item) => `${i.section}:${i.id}`
/** Candidates and listed assets can be picked; suggestions can't. */
const pickable = (i: Item) => i.section === 'add' || i.section === 'existing'

function Dashboard({ p, all, hits, files, focus, onFocus, selected, onSelectMany, showDismissed, onShowDismissed, onAddRole, onAddAsset, act }: {
  p: RosterProposal; all: Item[]; hits: Map<string, number>; files: FileDiff[]; focus: Item | null; onFocus: (it: Item | null) => void
  selected: Set<string>; onSelectMany: (ids: string[], checked: boolean) => void; showDismissed: boolean; onShowDismissed: (on: boolean) => void
  onAddRole: () => void; onAddAsset: () => void; act: Actions
}) {
  const isAnalysis = p.kind === 'analyze'
  const [section, setSection] = useState<Section | null>(null)
  const [cat, setCat] = useState<string | null>(null)
  const [q, setQ] = useState('')
  const [renaming, setRenaming] = useState<string | null>(null)
  const listRef = useRef<HTMLUListElement>(null)
  const searchRef = useRef<HTMLInputElement>(null)
  const anchor = useRef<string | null>(null)
  const shift = useRef(false)
  const skipRename = useRef(false)
  const sections = isAnalysis ? ['add', 'existing', 'update'] as Section[] : (Object.keys(SECTION).filter(key => key !== 'existing') as Section[])
  const live = useMemo(() => all.filter(i => !i.dismissed), [all])
  const count = (s: Section) => live.filter(i => i.section === s).length
  const dismissedN = all.length - live.length
  const cats = useMemo(() => {
    const m = new Map<string, number>()
    for (const i of live) if (i.section === 'add') m.set(i.category ?? '', (m.get(i.category ?? '') ?? 0) + 1)
    return [...m].sort((a, b) => b[1] - a[1])
  }, [live])
  const shown = all.filter(i => (!isAnalysis || !!i.dismissed === showDismissed) && (!section || i.section === section) && (!cat || (i.section === 'add' && (i.category ?? '') === cat))
    && (!q || i.name.includes(q) || i.id.includes(q) || i.note.includes(q)))
  const pickShown = shown.filter(pickable)
  const allPicked = pickShown.length > 0 && pickShown.every(i => selected.has(i.id))
  const total = all.length || 1

  const toggleRow = (it: Item, checked: boolean) => {
    const a = shift.current && anchor.current ? pickShown.findIndex(i => i.id === anchor.current) : -1
    const b = pickShown.findIndex(i => i.id === it.id)
    if (a >= 0 && b >= 0) { onSelectMany(pickShown.slice(Math.min(a, b), Math.max(a, b) + 1).map(i => i.id), checked); return }
    anchor.current = it.id
    onSelectMany([it.id], checked)
  }
  const focusRow = (it: Item) => requestAnimationFrame(() => listRef.current?.querySelector<HTMLElement>(`[data-row="${CSS.escape(rowKey(it))}"]`)?.focus())
  const finishRename = (it: Item, value: string) => {
    setRenaming(null)
    if (skipRename.current) { skipRename.current = false; return }
    if (value.trim() && value.trim() !== it.name) act.rename(it, value.trim())
  }

  // J/K-style list work from the keyboard; typing in a field, a menu or the checkbox keeps its own keys
  const onKeyDown = (e: React.KeyboardEvent<HTMLElement>) => {
    const target = e.target as HTMLElement
    if (!e.currentTarget.contains(target) || e.ctrlKey || e.metaKey || e.altKey) return
    if (target.closest('input,textarea,[contenteditable="true"],[role="combobox"],[role="checkbox"],[role="menu"],[role="listbox"]')) return
    const at = focus ? shown.findIndex(i => rowKey(i) === rowKey(focus)) : -1
    const targets = (): Item[] => selected.size ? all.filter(i => selected.has(i.id)) : focus ? [focus] : []
    const advance = () => {
      const next = shown[at + 1] ?? shown[at - 1]
      if (next && !selected.size) { onFocus(next); focusRow(next) }
    }
    const key = e.key.length === 1 ? e.key.toLowerCase() : e.key
    if (key === 'ArrowDown' || key === 'ArrowUp') {
      e.preventDefault()
      const next = shown[Math.max(0, Math.min(shown.length - 1, at + (key === 'ArrowDown' ? 1 : -1)))]
      if (next) { onFocus(next); focusRow(next) }
    } else if (key === ' ' && focus && pickable(focus)) {
      e.preventDefault()
      toggleRow(focus, !selected.has(focus.id))
    } else if (!isAnalysis) {
      return
    } else if (key === 'a' && targets().length) { e.preventDefault(); advance(); act.adopt(targets()) }
    else if (key === 'x' && targets().length) { e.preventDefault(); const list = targets(); advance(); act.dismiss(list, !list.every(i => i.dismissed)) }
    else if (key === 'e' && focus && pickable(focus)) { e.preventDefault(); act.edit(focus) }
    else if (key === 'Delete' && targets().length) { e.preventDefault(); act.remove(targets()) }
    else if (key === 'u') { e.preventDefault(); runUndo() }
    else if (key === '/') { e.preventDefault(); searchRef.current?.focus() }
  }

  return (
    <aside className={cn(stack('md'), 'md:min-h-0 md:overflow-y-auto border-b p-3 md:border-r md:border-b-0')} data-testid="proposal-dashboard" onKeyDown={onKeyDown}>
      {p.summary && <p className="line-clamp-2 text-xs leading-5 text-muted-foreground" title={p.summary}>{p.summary}</p>}
      {!isAnalysis && <h3 className="text-xs font-medium text-muted-foreground" data-testid="proposal-roster-heading">资产清单变动（按条目计）</h3>}
      {!isAnalysis && files.length > 0 && p.summary && summarySaysNoDocChange(p.summary) && (
        <Alert className="border-warn/50 bg-warn/5" data-testid="proposal-summary-mismatch">
          <TriangleAlertIcon className="text-warn" />
          <AlertDescription>摘要称文档不变，但右侧确有文档改动；摘要不可靠，请以差异和冲突提示为准。</AlertDescription>
        </Alert>
      )}
      {!isAnalysis && p.stale && (
        <Alert className="border-warn/50 bg-warn/5" data-testid="proposal-stale">
          <TriangleAlertIcon className="text-warn" />
          <AlertDescription>起草之后资产清单或世界观文档变过了：采用时会按现在的文档重新定位每一处改动，找不到锚点的条目列在下面的冲突里，其余的照常写进去。</AlertDescription>
        </Alert>
      )}
      {!isAnalysis && p.conflicts.length > 0 && (
        <Alert variant="destructive" data-testid="proposal-conflicts">
          <TriangleAlertIcon />
          <AlertDescription>
            <ul className={cn(stack('xs'), 'text-foreground')}>
              <li className="font-medium">这些改动暂时无法安全写入：</li>
              {p.conflicts.map(c => <li key={c.key} data-testid="proposal-conflict">{labelOf(p, c.key)}：{c.reason}</li>)}
            </ul>
          </AlertDescription>
        </Alert>
      )}
      <div className={cn(isAnalysis ? row('xs', { wrap: true }) : 'grid grid-cols-4 gap-2')}>
        {sections.map(s => {
          const S = SECTION[s]
          const n = count(s)
          const Icon = isAnalysis && s === 'add' ? ScanSearchIcon : S.icon
          const label = isAnalysis ? s === 'add' ? '候选资产' : s === 'existing' ? '资产清单' : '分类建议' : S.label
          const tone = isAnalysis && s === 'add' ? 'text-echo' : S.tone
          return (
            <Press key={s} type="button" disabled={!n} onClick={() => { setSection(section === s ? null : s); setCat(null); onShowDismissed(false) }} data-testid={`stat-${s}`}
              aria-pressed={section === s}
              className={cn(isAnalysis ? row('xs', { align: 'center' }) : stack('xs', 'start'), 'button-surface rounded-lg border bg-card text-left transition-colors hover:bg-accent disabled:opacity-45 disabled:hover:bg-card', isAnalysis ? 'px-2 py-1' : 'px-2.5 py-2',
                section === s && !showDismissed && 'border-primary ring-1 ring-primary')}>
              <span className={cn(row('xs', { align: 'center' }), 'text-xs text-muted-foreground')}><Icon className={cn('size-3.5', tone)} />{label}</span>
              <span className={cn('font-semibold tabular-nums', isAnalysis ? 'text-sm' : 'text-2xl', n ? tone : 'text-muted-foreground')}>{n}</span>
            </Press>
          )
        })}
        {isAnalysis && (dismissedN > 0 || showDismissed) && (
          <Press type="button" onClick={() => onShowDismissed(!showDismissed)} aria-pressed={showDismissed} data-testid="stat-dismissed"
            className={cn(row('xs', { align: 'center' }), 'button-surface rounded-lg border bg-card px-2 py-1 text-left transition-colors hover:bg-accent', showDismissed && 'border-primary ring-1 ring-primary')}>
            <span className={cn(row('xs', { align: 'center' }), 'text-xs text-muted-foreground')}><EyeOffIcon className="size-3.5" />未采用</span>
            <span className="text-sm font-semibold tabular-nums text-muted-foreground">{dismissedN}</span>
          </Press>
        )}
      </div>
      {!isAnalysis && <div className="flex h-1.5 overflow-hidden rounded-full bg-muted">
        {sections.map(s => <div key={s} className={SECTION[s].bar} style={{ width: `${(count(s) / total) * 100}%` }} />)}
      </div>}

      {cats.length > 1 && (
        <div className={row('xs', { wrap: true })} aria-label={isAnalysis ? '候选资产类别' : '新增资产的类别'}>
          {cats.map(([c, n]) => (
            <Press key={c} type="button" onClick={() => { setCat(cat === c ? null : c); setSection('add'); onShowDismissed(false) }} aria-pressed={cat === c}
              className={cn('rounded-full border px-2 py-0.5 text-xs transition-colors hover:button-surface hover:bg-accent', cat === c && 'button-surface border-primary bg-accent')}>
              {catLabel(c || null)} <span className="tabular-nums text-muted-foreground">{n}</span>
            </Press>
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

      <div className={row('xs', { align: 'center' })}>
        {isAnalysis && pickShown.length > 0 && <Checkbox checked={allPicked} onCheckedChange={c => onSelectMany(pickShown.map(i => i.id), !!c)} aria-label="全选当前列表" data-testid="select-all" />}
        <div className="relative min-w-0 flex-1">
          <SearchIcon className="pointer-events-none absolute top-1/2 left-2.5 size-3.5 -translate-y-1/2 text-muted-foreground" />
          <Input ref={searchRef} value={q} onChange={e => setQ(e.target.value)} placeholder="按名称、类别或描述筛选（/）" className="h-8 pl-8 text-sm" aria-label={isAnalysis ? '筛选分析结果' : '筛选改动'} />
        </div>
        {isAnalysis && <>
          <Button size="sm" variant="outline" onClick={onAddRole}><UserRoundIcon data-icon="inline-start" />角色</Button>
          <Button size="sm" variant="outline" onClick={onAddAsset}><PlusIcon data-icon="inline-start" />资产</Button>
        </>}
      </div>

      <ul ref={listRef} className={cn(stack('xs'), '-mx-1 max-h-[45svh] min-h-40 flex-1 overflow-y-auto px-1 md:max-h-none')} data-testid="proposal-items" aria-label={isAnalysis ? '候选资产、已入清单资产和分类建议' : '提案改动'}>
        {shown.length === 0 && <li className="py-6 text-center text-xs text-muted-foreground">{showDismissed ? '没有未采用的候选' : all.length ? '没有符合条件的内容' : '没有识别到候选资产、已入清单资产或分类建议'}</li>}
        {shown.map(it => {
          const S = SECTION[it.section]
          const n = hits.get(it.id) ?? 0
          const Icon = isAnalysis && it.section === 'add' ? ScanSearchIcon : S.icon
          const tone = isAnalysis && it.section === 'add' ? 'text-echo' : S.tone
          const on = focus != null && rowKey(focus) === rowKey(it)
          const pick = isAnalysis && pickable(it)
          const meta = pick ? [it.race, it.origin === 'managed' && '已入清单'].filter(Boolean).join(' · ') : it.meta
          return (
            <li key={rowKey(it)} data-testid="proposal-item" data-section={it.section}>
              <div className={row('xs', { align: 'center' })}>
                {pick && <Checkbox checked={selected.has(it.id)} onClick={e => { shift.current = e.shiftKey }} onCheckedChange={checked => toggleRow(it, !!checked)} aria-label={`选择 ${it.name}`} />}
                {renaming === rowKey(it)
                  ? <Input autoFocus defaultValue={it.name} className="h-7 min-w-0 flex-1 text-sm" aria-label="新名称（回车交给 Codex 同步原文）"
                      onBlur={e => finishRename(it, e.currentTarget.value)}
                      onKeyDown={e => { if (e.key === 'Enter') e.currentTarget.blur(); if (e.key === 'Escape') { skipRename.current = true; setRenaming(null) } }} />
                  : <Press data-row={rowKey(it)} onClick={() => onFocus(on ? null : it)} onDoubleClick={() => { if (pick) { skipRename.current = false; setRenaming(rowKey(it)) } }} aria-pressed={on}
                      title={pick ? '双击改名（名称会牵动原文，交给 Codex 同步）' : undefined}
                      className={cn(row('sm', { align: 'start' }), 'min-w-0 flex-1 rounded-md border border-transparent px-2 py-1 text-left text-sm transition-colors hover:bg-accent',
                        on && 'border-primary/50 bg-accent', it.dismissed && 'opacity-60')}>
                      <span className={cn('mt-0.5 grid size-5 shrink-0 place-items-center rounded', tone, 'bg-current/10')}><Icon className="size-3.5" /></span>
                      <span className="flex min-w-0 flex-1 flex-col">
                        <span className={row('sm', { align: 'baseline' })}>
                          <b className="truncate font-medium">{it.name}</b>
                          <span className="truncate text-xs text-muted-foreground">{meta}</span>
                        </span>
                        {it.note && <span className="line-clamp-1 text-xs text-muted-foreground">{it.note}</span>}
                      </span>
                      {!isAnalysis && <span title={n ? `差异里有 ${n} 行改动提到它，点击定位` : '差异里没有提到它'}
                        className={cn(row('xs', { align: 'center' }), 'mt-0.5 shrink-0 text-[11px] tabular-nums', n ? 'text-muted-foreground' : 'text-muted-foreground/50')}>
                        <FileTextIcon className="size-3" />{n}
                      </span>}
                    </Press>}
                {pick && it.category && it.category in CATEGORY_LABEL && !it.dismissed && (
                  <Choice className="h-6! w-[5.5rem] shrink-0 px-2 text-xs" ariaLabel={`${it.name} 的类别`} value={it.category as AssetCategory}
                    onChange={v => { if (v !== it.category) act.quick([it], { category: v }) }}
                    items={Object.entries(CATEGORY_LABEL).map(([value, label]) => ({ value: value as AssetCategory, label }))} />
                )}
              </div>
            </li>
          )
        })}
      </ul>
      {isAnalysis && !showDismissed && <QuickAdd onAdd={act.add} />}
    </aside>
  )
}

/** One line under the list: pick a category, type a name or a sentence, Enter hands it to Codex in the background. */
function QuickAdd({ onAdd }: { onAdd: (text: string, category: AssetCategory) => void }) {
  const [text, setText] = useState('')
  const [category, setCategory] = useState<AssetCategory>('character')
  return (
    <div className={row('xs', { align: 'center' })}>
      <Choice className="h-8! w-[5.5rem] shrink-0 px-2 text-xs" ariaLabel="快速添加的类别" value={category} onChange={setCategory}
        items={Object.entries(CATEGORY_LABEL).map(([value, label]) => ({ value: value as AssetCategory, label }))} />
      <Input value={text} onChange={e => setText(e.target.value)} className="h-8 min-w-0 flex-1 text-sm" aria-label="快速添加资产" data-testid="quick-add"
        placeholder="快速添加：名字或一句话，回车交给 Codex"
        onKeyDown={e => { if (e.key === 'Enter' && !e.nativeEvent.isComposing && text.trim()) { e.preventDefault(); onAdd(text, category); setText('') } }} />
    </div>
  )
}

/** Text that turns into a field on click and saves on blur / Enter (Ctrl+Enter for many lines); Esc drops the edit. */
function InlineText({ value, placeholder, multiline, onSave, className }: { value: string; placeholder: string; multiline?: boolean; onSave: (v: string) => void; className?: string }) {
  const [editing, setEditing] = useState(false)
  const [text, setText] = useState(value)
  const cancelled = useRef(false)
  if (!editing) {
    return (
      <Press onClick={() => { setText(value); cancelled.current = false; setEditing(true) }} title="点击修改"
        className={cn('-mx-1 block max-w-full rounded px-1 transition-colors hover:bg-accent', className)}>
        {value ? <span className="whitespace-pre-wrap">{value}</span> : <span className="text-muted-foreground">{placeholder}</span>}
      </Press>
    )
  }
  const done = () => { setEditing(false); if (!cancelled.current && text.trim() !== value.trim()) onSave(text.trim()) }
  const shared = {
    autoFocus: true, value: text, onBlur: done, 'aria-label': placeholder,
    onKeyDown: (e: React.KeyboardEvent) => {
      if (e.key === 'Escape') { e.stopPropagation(); cancelled.current = true; setEditing(false) }
      else if (e.key === 'Enter' && !e.nativeEvent.isComposing && (!multiline || e.ctrlKey || e.metaKey)) { e.preventDefault(); done() }
    },
  }
  return multiline
    ? <Textarea rows={5} {...shared} onChange={e => setText(e.target.value)} />
    : <Input className="h-7 text-sm" {...shared} onChange={e => setText(e.target.value)} />
}

/** Footer of the analysis review: the shortcut legend, or — once something is picked — what can be done to the pick. */
function AnalysisFooter({ picked, act, onClose }: { picked: Item[]; act: Actions; onClose: () => void }) {
  const candidates = picked.filter(i => i.origin === 'candidate')
  const listed = picked.filter(i => i.origin === 'managed')
  if (!picked.length) {
    return (
      <>
        <p className="mr-auto min-w-0 truncate text-xs text-muted-foreground" title="↑↓ 切换 · 空格 勾选 · A 加入清单 · X 不采用 · E 编辑 · Del 删除 · / 搜索 · U 撤销">
          ↑↓ 切换 · 空格 勾选 · A 加入 · X 不采用 · E 编辑 · Del 删除 · / 搜索 · U 撤销
        </p>
        <Button onClick={onClose}>完成</Button>
      </>
    )
  }
  const allDismissed = candidates.length > 0 && candidates.every(i => i.dismissed)
  return (
    <>
      <p className="mr-auto min-w-0 truncate text-xs text-muted-foreground" data-testid="batch-count">已选 {picked.length} 项{listed.length > 0 && candidates.length > 0 ? `（候选 ${candidates.length}，已入清单 ${listed.length}）` : ''}</p>
      <DropdownMenu>
        <DropdownMenuTrigger render={<Button variant="outline" />}>改类别</DropdownMenuTrigger>
        <DropdownMenuContent align="end" side="top">
          {Object.entries(CATEGORY_LABEL).map(([value, label]) => <DropdownMenuItem key={value} onClick={() => act.quick(picked, { category: value as AssetCategory })}>{label}</DropdownMenuItem>)}
        </DropdownMenuContent>
      </DropdownMenu>
      {candidates.length > 0 && <Button variant="outline" onClick={() => act.dismiss(candidates, !allDismissed)}><EyeOffIcon data-icon="inline-start" />{allDismissed ? '恢复' : '不采用'}</Button>}
      <Button variant="outline" className="text-fail" onClick={() => act.remove(picked)}><Trash2Icon data-icon="inline-start" />删除</Button>
      {candidates.length > 0 && <Button variant="outline" onClick={() => act.review(candidates)}>先看差异</Button>}
      {candidates.length > 0 && <Button onClick={() => act.adopt(candidates)}><PlusIcon data-icon="inline-start" />加入清单（{candidates.length}）</Button>}
    </>
  )
}

type AnalysisPanel = 'detail' | 'role' | 'asset' | 'edit'
type AssetFields = Parameters<typeof api.patchRoster>[2]

function AnalysisPane({ focus, hasResults, mode, onModeChange, drafted, act, onSave, templates, m }: {
  focus: Item | null; hasResults: boolean; mode: AnalysisPanel
  onModeChange: (mode: AnalysisPanel) => void; drafted: (pr: RosterProposal, what: string) => void; act: Actions; onSave: (it: Item, fields: AssetFields) => void
  templates: Record<string, { label: string }>; m: ReturnType<typeof useRosterMutations>
}) {
  // Codex drafts run in the background: the form closes at once, the toast / the buttons above bring the proposal back
  const createRole = async (name: string, position: string, race: string, details: string) => {
    const request = [
      '只新增一个人物资产，类别固定为 character，角色名称必须保留。请润色设定并写回世界观 HTML。',
      `角色名称：${name.trim()}`,
      position.trim() && `角色定位：${position.trim()}`,
      race.trim() && `种族或势力：${race.trim()}`,
      details.trim() && `补充设定：${details.trim()}`,
      !position.trim() && !details.trim() && '只有名字：请结合世界观补全定位与设定。',
    ].filter(Boolean).join('\n')
    onModeChange('detail')
    m.plan.mutateAsync({ mode: 'add', request, category: 'character' }).then(pr => drafted(pr, `新增角色「${name.trim()}」`)).catch(() => {})
  }
  const createAsset = async (request: string) => {
    onModeChange('detail')
    m.plan.mutateAsync({ mode: 'add', request }).then(pr => drafted(pr, '新增资产')).catch(() => {})
  }
  const title = mode === 'role' ? '增加角色' : mode === 'asset' ? '增加其他资产'
    : mode === 'edit' ? focus?.origin === 'managed' ? '编辑资产设定' : '编辑候选资产' : '识别结果详情'
  const editable = focus && (focus.section === 'add' || focus.section === 'existing')

  return (
    <section className="flex min-h-0 flex-col bg-muted/20" data-testid="proposal-analysis">
      <header className={cn(row('sm', { align: 'center', wrap: true }), 'border-b px-4 py-2')}>
        <h4 className="text-sm font-medium">{title}</h4>
        {mode === 'detail' ? <span className="text-xs text-muted-foreground">{focus?.dismissed ? '未采用 · 不会加入资产清单' : focus?.origin === 'managed' ? '已加入资产清单' : '候选 · 尚未加入资产清单'}</span>
          : <Button size="sm" variant="ghost" className="ml-auto" onClick={() => onModeChange('detail')}>返回详情</Button>}
      </header>
      {mode === 'role' ? <AddRoleForm onSubmit={createRole} onCancel={() => onModeChange('detail')} busy={false} />
        : mode === 'asset' ? <AddAssetForm onSubmit={createAsset} onCancel={() => onModeChange('detail')} busy={false} />
          : mode === 'edit' && editable
            ? <CandidateEditForm key={focus.id} item={focus} templates={templates} onSubmit={async fields => { onSave(focus, fields) }} onCancel={() => onModeChange('detail')} busy={false} />
            : focus ? (
              <article className={cn(stack('md'), 'min-h-0 overflow-y-auto p-5')}>
                <div className={stack('xs')}>
                  <h3 className="text-lg font-semibold">{focus.name}</h3>
                  {editable
                    ? <div className={row('sm', { align: 'center', wrap: true })}>
                        <Choice className="h-7! w-28 text-xs" ariaLabel="类别" value={(focus.category && focus.category in CATEGORY_LABEL ? focus.category : 'character') as AssetCategory}
                          onChange={v => { if (v !== focus.category) act.quick([focus], { category: v }) }}
                          items={Object.entries(CATEGORY_LABEL).map(([value, label]) => ({ value: value as AssetCategory, label }))} />
                        <InlineText value={focus.race ?? ''} placeholder="种族 / 势力（点击填写）" className="text-sm text-muted-foreground" onSave={v => act.quick([focus], { race: v })} />
                      </div>
                    : focus.meta && <p className="text-sm text-muted-foreground">{focus.meta}</p>}
                  <p className="break-all text-xs text-muted-foreground">ID：{focus.id}</p>
                </div>
                {(focus.note || editable) && <section className={stack('xs')}>
                  <h5 className="text-xs font-medium text-muted-foreground">{focus.section === 'add' ? '候选设定' : focus.section === 'existing' ? '资产设定' : '分类建议'}</h5>
                  {editable
                    ? <InlineText multiline value={focus.note} placeholder="设定描述（点击填写，Ctrl+Enter 保存）" className="text-sm leading-6" onSave={v => act.quick([focus], { idea: v })} />
                    : <p className="whitespace-pre-wrap text-sm leading-6">{focus.note}</p>}
                </section>}
                {editable && (focus.source
                  ? <section className={stack('xs')}>
                      <h5 className="text-xs font-medium text-muted-foreground">{focus.origin === 'managed' ? '资产设定来源' : '世界观原文依据'}</h5>
                      <blockquote className="max-h-64 overflow-y-auto whitespace-pre-wrap break-words rounded-md border bg-background p-3 text-sm leading-6">{focus.source}</blockquote>
                    </section>
                  : <p className="text-sm text-muted-foreground">{focus.origin === 'managed' ? '这条资产没有单独的来源摘录。' : '本条没有原文摘录，请结合世界观自行核对。'}</p>)}
                {editable && <div className={row('sm', { align: 'center', wrap: true })}>
                  {focus.origin === 'candidate' && <Button onClick={() => act.adopt([focus])} disabled={!!focus.dismissed}><PlusIcon data-icon="inline-start" />加入清单</Button>}
                  {focus.origin === 'candidate' && <Button variant="outline" onClick={() => act.dismiss([focus], !focus.dismissed)}><EyeOffIcon data-icon="inline-start" />{focus.dismissed ? '恢复' : '不采用'}</Button>}
                  <Button variant="outline" onClick={() => onModeChange('edit')}><PencilIcon data-icon="inline-start" />{focus.origin === 'managed' ? '编辑资产' : '编辑候选'}</Button>
                  <Button variant="outline" className="text-fail" onClick={() => act.remove([focus])}><Trash2Icon data-icon="inline-start" />从世界观删除</Button>
                </div>}
                {focus.section === 'update' && <p className="text-sm text-muted-foreground">这条建议只作参考，当前资产分类没有改动。</p>}
              </article>
            ) : (
              <div className="grid min-h-0 flex-1 place-items-center p-6 text-center text-sm text-muted-foreground">
                <p className="max-w-sm">{hasResults ? '选择左侧条目，查看设定和原文依据。' : '没有识别到候选资产或分类建议。你可以在左侧新增角色或其他资产。'}</p>
              </div>
            )}
    </section>
  )
}

function AddRoleForm({ onSubmit, onCancel, busy }: { onSubmit: (name: string, position: string, race: string, details: string) => Promise<void>; onCancel: () => void; busy: boolean }) {
  const [name, setName] = useState('')
  const [position, setPosition] = useState('')
  const [race, setRace] = useState('')
  const [details, setDetails] = useState('')
  const submit = async (event: FormEvent) => { event.preventDefault(); await onSubmit(name, position, race, details) }
  return (
    <form onSubmit={submit} className={cn(stack('md'), 'min-h-0 overflow-y-auto p-5')}>
      <p className="text-sm text-muted-foreground">只需要名字，定位和设定可以不填，Codex 会结合世界观补全；在后台起草，HTML 差异确认后才会写入。</p>
      <Input autoFocus value={name} onChange={event => setName(event.target.value)} placeholder="角色名称" aria-label="角色名称" />
      <Input value={position} onChange={event => setPosition(event.target.value)} placeholder="角色定位（可选），如：守护边境的年轻骑士" aria-label="角色定位" />
      <Input value={race} onChange={event => setRace(event.target.value)} placeholder="种族或势力（可选）" aria-label="种族或势力" />
      <Textarea rows={5} value={details} onChange={event => setDetails(event.target.value)} placeholder="外貌、性格、经历、与世界观的关系等（可选）" aria-label="角色补充设定" />
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-end')}>
        <Button type="button" variant="ghost" onClick={onCancel}>取消</Button>
        <Button type="submit" disabled={!name.trim() || busy}>
          {busy ? <Spinner data-icon="inline-start" /> : <SparklesIcon data-icon="inline-start" />}交给 Codex 润色并审核
        </Button>
      </div>
    </form>
  )
}

function AddAssetForm({ onSubmit, onCancel, busy }: { onSubmit: (request: string) => Promise<void>; onCancel: () => void; busy: boolean }) {
  const [request, setRequest] = useState('')
  const submit = async (event: FormEvent) => { event.preventDefault(); await onSubmit(request) }
  return (
    <form onSubmit={submit} className={cn(stack('md'), 'min-h-0 overflow-y-auto p-5')}>
      <p className="text-sm text-muted-foreground">描述建筑、生物、植物、道具等，Codex 会整理设定并生成 HTML 差异供审核。</p>
      <Textarea autoFocus rows={7} value={request} onChange={event => setRequest(event.target.value)} placeholder="例如：增加一座雾灯谷的旧灯塔，兼作守卫巡逻站。" aria-label="要增加的资产" />
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-end')}>
        <Button type="button" variant="ghost" onClick={onCancel}>取消</Button>
        <Button type="submit" disabled={!request.trim() || busy}>
          {busy ? <Spinner data-icon="inline-start" /> : <SparklesIcon data-icon="inline-start" />}交给 Codex 起草并审核
        </Button>
      </div>
    </form>
  )
}

function CandidateEditForm({ item, templates, onSubmit, onCancel, busy }: {
  item: Item; templates: Record<string, { label: string }>; onSubmit: (fields: AssetFields) => Promise<void>; onCancel: () => void; busy: boolean
}) {
  const [name, setName] = useState(item.name)
  const [category, setCategory] = useState<AssetCategory>((item.category && item.category in CATEGORY_LABEL ? item.category : 'character') as AssetCategory)
  const [race, setRace] = useState(item.race ?? '')
  const [template, setTemplate] = useState(item.template && templates[item.template] ? item.template : Object.keys(templates)[0] ?? '')
  const [idea, setIdea] = useState(item.note)
  const submit = async (event: FormEvent) => { event.preventDefault(); await onSubmit({ name, category, race, template, idea }) }
  return (
    <form onSubmit={submit} className={cn(stack('sm'), 'min-h-0 overflow-y-auto p-5')}>
      <p className="text-sm text-muted-foreground">类别、种族、模板、设定描述直接保存（可撤销）；改名会牵动原文，交给 Codex 在后台起草，审核后才写入。</p>
      <Input autoFocus value={name} onChange={event => setName(event.target.value)} placeholder="资产名称" aria-label="资产名称" />
      <Choice value={category} onChange={v => setCategory(v as AssetCategory)} ariaLabel="资产类别"
        items={Object.entries(CATEGORY_LABEL).map(([value, label]) => ({ value, label }))} />
      <Input value={race} onChange={event => setRace(event.target.value)} placeholder="种族或势力（可选）" aria-label="种族或势力" />
      <Choice value={template} onChange={setTemplate} ariaLabel="美术模板"
        items={Object.entries(templates).map(([value, t]) => ({ value, label: t.label }))} />
      <Textarea rows={5} value={idea} onChange={event => setIdea(event.target.value)} placeholder="描述、定位或其他设定" aria-label="资产设定" />
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-end')}>
        <Button type="button" variant="ghost" onClick={onCancel}>取消</Button>
        <Button type="submit" disabled={!name.trim() || busy}>
          {busy ? <Spinner data-icon="inline-start" /> : <SparklesIcon data-icon="inline-start" />}保存
        </Button>
      </div>
    </form>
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
        <span className={stack('sm', 'center')}><FileDiffIcon className="size-8 opacity-40" />无文档改动</span>
      </section>
    )
  }
  return (
    <section className="flex min-h-0 flex-col bg-muted/20" data-testid="proposal-diff">
      <header className={cn(row('sm', { align: 'center', wrap: true }), 'border-b px-4 py-2')}>
        <h4 className="text-sm font-medium">世界观文档改动（按行计）</h4>
        <span className="text-xs text-muted-foreground">采用后写入原文件</span>
        <div className="ml-auto flex rounded-md border bg-background p-0.5 text-xs" role="group" aria-label="显示方式">
          {([['diff', '差异', FileDiffIcon], ['preview', '预览', EyeIcon]] as const).map(([k, label, Icon]) => (
            <Press key={k} type="button" onClick={() => setMode(k)} aria-pressed={mode === k} data-testid={`pane-${k}`}
              className={cn(row('xs', { align: 'center' }), 'rounded px-2 py-0.5 transition-colors', mode === k ? 'button-surface bg-primary text-primary-foreground' : 'text-muted-foreground hover:text-foreground')}>
              <Icon className="size-3.5" />{label}
            </Press>
          ))}
        </div>
      </header>
      {files.length > 1 && (
        <nav className={cn(row('xs'), 'overflow-x-auto border-b px-3 py-1.5')} aria-label="被改的文档">
          {files.map((f, i) => (
            <Press key={f.name} type="button" onClick={() => setActive(i)} aria-pressed={i === active}
              className={cn(row('xs', { align: 'center' }), 'shrink-0 rounded-md px-2 py-1 text-xs hover:button-surface hover:bg-accent', i === active && 'button-surface bg-background shadow-sm ring-1 ring-border')}>
              <FileTextIcon className="size-3.5 text-muted-foreground" />{f.name}
              <span className="tabular-nums text-pass">+{f.added} 行</span><span className="tabular-nums text-fail">−{f.removed} 行</span>
            </Press>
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
        <span className="shrink-0 tabular-nums"><span className="text-pass">+{file.added} 行</span> <span className="text-fail">−{file.removed} 行</span></span>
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
            <Press key={k} type="button" onClick={() => setSide(k)} aria-pressed={side === k}
              className={cn('rounded px-2 py-0.5', side === k ? 'button-surface bg-accent font-medium' : 'text-muted-foreground hover:text-foreground')}>{label}</Press>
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
              {text === null ? <LoadingState className="h-full" label="正在读取文档…" /> : <StaticDoc text={text} kind={kind} />}
            </div>
          )}
    </div>
  )
}
