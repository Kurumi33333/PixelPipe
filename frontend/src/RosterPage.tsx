import { Link, useNavigate } from '@tanstack/react-router'
import { EmptyState } from '@/components/states'
import { ImageZoom, type Zoom } from '@/components/image-zoom'
import { Press } from '@/components/press'
import { AddCharacterDialog } from '@/components/add-character-dialog'
import { BatchProduction } from '@/components/batch-production'
import { BookOpenTextIcon, ChevronDownIcon, DicesIcon, HistoryIcon, ImagesIcon, LinkIcon, PlusIcon, RefreshCwIcon, ScanSearchIcon, Undo2Icon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { api, CATEGORY_LABEL, type AssetCategory, type RosterEntry, type RosterProposal } from './api'
import { ClearLibraryCard } from './ClearLibraryCard'
import { KIND, ProposalPanel, proposalStatus } from './ProposalDialog'
import { useBatchProduction, useProjectMutations, useRoster, useRosterCatalog, useRosterMutations, useRosterOrphans, useRosterProposals, useTemplates } from './queries'
import { StatusBadge, toStatus } from './status'
import { StepBar, type StepItem } from '@/components/step-bar'
import { PageTitle, ScrollColumn, row, stack } from '@/components/layout'

/** The three words a card and the filter share, read from the sheets that are really there (rejected draws are not listed): no sheet yet, a sheet waiting for a pick, a picked one. */
type Phase = 'new' | 'review' | 'designed'
const PHASE: Record<Phase, { label: string; key: string }> = {
  new: { label: '未开始', key: 'idle' },
  review: { label: '候选', key: 'candidate' },
  designed: { label: '已采用', key: 'designed' },
}
const phaseOf = (e: RosterEntry): Phase => (e.stage === 'designed' ? 'designed' : e.sheets.some(s => s.status === 'done') ? 'review' : 'new')

const CATEGORY = CATEGORY_LABEL
const catLabel = (c: string | null | undefined) => (c ? CATEGORY[c as AssetCategory] ?? c : '未分类')

type Filter = 'all' | Phase
const FILTERS: [Filter, string][] = [['all', '全部'], ['new', PHASE.new.label], ['review', PHASE.review.label], ['designed', PHASE.designed.label]]
const inFilter = (e: RosterEntry, f: Filter) => f === 'all' || phaseOf(e) === f

/** Category tabs, in the sidebar's shelf order; entries Codex has not classified yet get their own tab instead of a guess. */
type CatTab = AssetCategory | 'none' | 'all'
const catOf = (e: RosterEntry): CatTab => e.category ?? 'none'

/** The persistent asset roster: analysis is read-only; changes to roster entries and world documents are reviewed and backed up before writing. */
export function RosterPage({ pid }: { pid: string }) {
  const batch = useBatchProduction(pid)
  const { data: roster = [] } = useRoster(pid, !!batch.status.data?.working)
  const { data: templates = {} } = useTemplates(pid)
  const { data: proposals = [] } = useRosterProposals(pid)
  const { data: orphans = [] } = useRosterOrphans(pid)
  const { syncCharacters } = useProjectMutations(pid)
  const m = useRosterMutations(pid)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [filter, setFilter] = useState<Filter>('all')
  const [cat, setCat] = useState<CatTab>('all')
  const [zoom, setZoom] = useState<Zoom | null>(null)
  const [reviewId, setReviewId] = useState<number | null>(null)
  const [catalogOpen, setCatalogOpen] = useState(false)
  const [userStep, setUserStep] = useState<number | null>(null)

  const unbuilt = roster.filter(e => e.stage === 'new')
  const sel = unbuilt.filter(e => picked.has(e.id)).map(e => e.id)
  const cats = ([...Object.keys(CATEGORY), 'none'] as CatTab[]).map(c => [c, roster.filter(e => catOf(e) === c).length] as const).filter(([, n]) => n > 0)
  const shown = roster.filter(e => inFilter(e, filter) && (cat === 'all' || catOf(e) === cat))
  const races = [...new Set(roster.map(e => e.race).filter(Boolean))]
  const pending = proposals.filter(p => p.status === 'pending' && p.kind !== 'analyze')
  const pendingAdopt = pending.find(p => p.kind === 'adopt')
  const analyzeProposal = proposals.find(p => p.kind === 'analyze')
  const current = proposals.find(p => p.id === reviewId) ?? analyzeProposal ?? null   // step 2 shows this one in the workspace
  const analyzed = roster.some(e => e.category) || !!analyzeProposal
  const applied = proposals.some(p => p.status === 'applied')
  const designedCount = roster.filter(e => e.stage === 'designed').length
  const reviewed = pending.length === 0 && (applied || roster.some(e => e.category) || !!analyzeProposal)
  const auto = pending.length || !analyzed || roster.length === 0 ? 1 : 2
  const step = userStep ?? auto
  const STEPS: [number, string, boolean][] = [[1, '分析世界观', reviewed], [2, '创建资产', roster.length > 0 && designedCount === roster.length]]
  const toggle = (id: string, on: boolean) => setPicked(p => { const n = new Set(p); if (on) n.add(id); else n.delete(id); return n })
  const planning = m.plan.isPending
  const [addOpen, setAddOpen] = useState(false)

  async function plan(mode: RosterProposal['kind'], req = '', ids: string[] = [], category?: AssetCategory) {
    const p = await m.plan.mutateAsync({ mode, request: req, ids, category })
    setReviewId(p.id)
    setUserStep(1)
    return p
  }

  const navigate = useNavigate()
  const [building, setBuilding] = useState(false)
  /** The selected entries get a drafted, confirmed spec and become characters. Drawing happens on the character page, never here. */
  async function create(ids: string[] = sel, open = false) {
    setBuilding(true)
    try {
      const res = await m.build.mutateAsync({ ids, confirm: true })
      setPicked(new Set())
      if (open && res.created[0]) navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: res.created[0] } })
    } finally { setBuilding(false) }
  }
  const analyzing = planning && m.plan.variables?.mode === 'analyze'
  const spin = (on: boolean, icon: ReactNode) => (on ? <Spinner data-icon="inline-start" /> : icon)
  // Same frame as the character workbench: title + global actions, the step bar, then one full-width workspace per step.
  const stepItems: StepItem[] = STEPS.map(([n, label, done]) => ({
    key: String(n), label, state: done ? 'done' : n === auto ? 'now' : 'todo',
    hint: n === 1 && pending.length > 0 ? `候选 ${pending.length}` : n === 2 && roster.length > 0 && !done ? `已采用 ${designedCount}/${roster.length}` : undefined,
  }))
  const toolbar = row('sm', { align: 'center', wrap: true })

  return (
    <div className={cn(stack('lg'), 'h-full min-h-0')}>
      <div className={stack('md')}>
        <div className={row('sm', { align: 'center', wrap: true })}>
          <PageTitle className="flex-1">资产设定集 <span className="text-sm font-normal text-muted-foreground">{roster.length} 项 · {PHASE.new.label} {roster.filter(e => phaseOf(e) === 'new').length}{races.length > 0 && ` · ${races.length} 个种族/势力`}</span></PageTitle>
          <Button size="sm" variant="outline" onClick={() => setAddOpen(true)}><PlusIcon data-icon="inline-start" />加个角色</Button>
          <Button size="sm" variant="ghost" onClick={() => setCatalogOpen(true)}><BookOpenTextIcon data-icon="inline-start" />资产档案</Button>
          <Button size="sm" variant="ghost" onClick={() => syncCharacters.mutate()} disabled={syncCharacters.isPending}
            title="把项目里 characters/*.json 的已有角色读进来；设定集里没有它们条目的，会出现「收编」提示">
            <RefreshCwIcon data-icon="inline-start" />导入已有角色文件
          </Button>
          <ClearLibraryCard pid={pid} />
        </div>
        <BatchProduction pid={pid} batch={batch} />
        <StepBar items={stepItems} shown={String(step)} onPick={k => setUserStep(Number(k))} />
      </div>

      <div className={cn(stack('md'), 'min-h-0 flex-1')}>
        {step === 1 && (
          <>
            <div className={toolbar}>
              {pending.filter(pr => pr.id !== current?.id).map((pr, i) => <Button key={pr.id} variant={i === 0 ? 'default' : 'outline'} onClick={() => setReviewId(pr.id)}>审核资产变更方案 #{pr.id}（{KIND[pr.kind]}）</Button>)}
              {analyzeProposal && current && current.id !== analyzeProposal.id && <Button variant="outline" onClick={() => setReviewId(null)}>回到分析结果</Button>}
              <Button variant={analyzed || pending.length > 0 ? 'outline' : 'default'} onClick={() => plan('analyze')} disabled={planning}>
                {spin(analyzing, <ScanSearchIcon data-icon="inline-start" />)}{analyzed ? '重新分析' : '分析世界观'}
              </Button>
            </div>
            {analyzing && <p className={cn(row('sm', { align: 'center' }), 'text-sm text-muted-foreground')} role="status"><Spinner />Codex 正在读完整个世界观，可能要几分钟…</p>}
            {current
              ? <ProposalPanel pid={pid} proposal={current} onProposalCreated={setReviewId} templates={templates} roster={roster} m={m}
                  onClose={() => { const was = current; setReviewId(null); if (was.kind === 'analyze') setUserStep(2) }} />
              : !analyzing && <EmptyState title="暂无分析结果" hint="分析世界观后，这里会列出资产候选。" />}
            {proposals.length > 0 && <History proposals={proposals} onOpen={setReviewId} m={m} />}
          </>
        )}

        {step === 2 && (
          <>
            {orphans.length > 0 && (
              <Alert data-testid="orphans">
                <AlertDescription className={row('sm', { align: 'center', wrap: true })}>
                  <span className="min-w-0 flex-1 basis-64">
                    有 <b>{orphans.length}</b> 个资产已经建好、在侧边栏里，但设定集里没有它们的条目（例如 {orphans.slice(0, 3).map(o => o.name).join('、')}）。
                    收编后两边一致，原有进度不受影响。
                  </span>
                  {pendingAdopt
                    ? <Button size="sm" onClick={() => { setReviewId(pendingAdopt.id); setUserStep(1) }}><LinkIcon data-icon="inline-start" />审核收编方案 #{pendingAdopt.id}</Button>
                    : <Button size="sm" onClick={() => plan('adopt')} disabled={planning}><LinkIcon data-icon="inline-start" />起草收编方案</Button>}
                </AlertDescription>
              </Alert>
            )}
            <div className={toolbar}>
              <div className={cn(row('xs', { align: 'center', wrap: true }), 'flex-1')} role="tablist" aria-label="类别">
                <Button size="sm" variant={cat === 'all' ? 'secondary' : 'ghost'} onClick={() => setCat('all')}>全部类别 <span className="tabular-nums text-muted-foreground">{roster.length}</span></Button>
                {cats.map(([c, n]) => (
                  <Button key={c} size="sm" variant={cat === c ? 'secondary' : 'ghost'} onClick={() => setCat(c)}
                    title={c === 'none' ? '还没分类：「分析世界观」可查看分类建议' : undefined}>
                    {c === 'none' ? '未分类' : CATEGORY[c as AssetCategory]} <span className="tabular-nums text-muted-foreground">{n}</span>
                  </Button>
                ))}
                <span className="mx-1 h-4 w-px bg-border" />
                {FILTERS.map(([k, label]) => (
                  <Button key={k} size="sm" variant={filter === k ? 'secondary' : 'ghost'} onClick={() => setFilter(k)}>
                    {label} <span className="tabular-nums text-muted-foreground">{roster.filter(e => inFilter(e, k)).length}</span>
                  </Button>
                ))}
              </div>
              {unbuilt.length > 0 && (
                <div className={row('sm', { align: 'center' })}>
                  <span className="text-xs tabular-nums text-muted-foreground">已选 {sel.length} / 可选 {unbuilt.length}</span>
                  <Button size="sm" variant="ghost" onClick={() => setPicked(sel.length ? new Set() : new Set(unbuilt.map(e => e.id)))}>{sel.length ? '清除选择' : '全选'}</Button>
                  <Button size="sm" onClick={() => create()} disabled={!sel.length || building}
                    title="Codex 起草设定并确认，建成角色。出设计稿、抽卡都在角色页（工作台）里做。">
                    {spin(building, <ImagesIcon data-icon="inline-start" />)}创建所选
                  </Button>
                </div>
              )}
            </div>

            <ScrollColumn gap="md">
            {shown.length === 0 && <EmptyState title={roster.length ? '没有符合条件的资产' : '资产清单为空'}
              hint={roster.length ? '试试切换筛选条件。' : '分析世界观，或手动添加角色。'} />}
            <ul className="grid grid-cols-[repeat(auto-fill,minmax(280px,1fr))] gap-3" data-testid="roster-list">
              {shown.map(e => (
                <Entry key={e.id} pid={pid} e={e} templates={templates} on={picked.has(e.id)} onPick={v => toggle(e.id, v)} onCreate={() => create([e.id], true)} creating={building}
                  onZoom={(src, title) => setZoom({ src, title })} />
              ))}
            </ul>
            </ScrollColumn>
          </>
        )}
      </div>

      <AddCharacterDialog open={addOpen} busy={planning} onClose={() => setAddOpen(false)}
        onSubmit={async req => { await plan('add', req, [], 'character'); setAddOpen(false) }} />
      <CatalogDialog pid={pid} open={catalogOpen} onClose={() => setCatalogOpen(false)} />

      <ImageZoom zoom={zoom} onClose={() => setZoom(null)} />
    </div>
  )
}

function History({ proposals, onOpen, m }: { proposals: RosterProposal[]; onOpen: (id: number) => void; m: ReturnType<typeof useRosterMutations> }) {
  return (
    <Collapsible>
      <CollapsibleTrigger className={cn(row('xs', { align: 'center' }), 'text-sm text-muted-foreground hover:text-foreground')}>
        <HistoryIcon className="size-4" />分析与变更记录 {proposals.length}<ChevronDownIcon className="size-3" />
      </CollapsibleTrigger>
      <CollapsibleContent>
        <ul className={cn(stack('xs'), 'mt-2')} data-testid="proposal-history">
          {proposals.map(p => {
            const status = proposalStatus(p)
            return (
              <li key={p.id} className={cn(row('sm', { align: 'center' }), 'rounded-md border bg-card px-2.5 py-1.5 text-sm')}>
                <StatusBadge status={proposalStatus(p).status} label={status.label} />
                <span className="font-medium">{KIND[p.kind]}</span>
                <span className="min-w-0 flex-1 truncate text-xs text-muted-foreground" title={p.summary}>
                  {p.kind === 'analyze' ? p.summary : `+${p.add.length} −${p.remove.length} ~${p.update.length} · ${p.summary}`}
                </span>
                <span className="text-xs text-muted-foreground">{p.created_at.slice(5, 16).replace('T', ' ')}</span>
                <Button size="sm" variant="ghost" onClick={() => onOpen(p.id)}>查看</Button>
                {p.can_rollback && (
                  <Button size="sm" variant="outline" disabled={m.decide.isPending} onClick={() => m.decide.mutate({ id: p.id, action: 'rollback' })}>
                    <Undo2Icon data-icon="inline-start" />回滚
                  </Button>
                )}
              </li>
            )
          })}
        </ul>
      </CollapsibleContent>
    </Collapsible>
  )
}

/** The read-only asset catalogue: generated from the roster and written into the main world document on every approved change. */
function CatalogDialog({ pid, open, onClose }: { pid: string; open: boolean; onClose: () => void }) {
  const { data, isLoading } = useRosterCatalog(pid, open)
  return (
    <Dialog open={open} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="max-h-[85vh] max-w-2xl overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>资产档案</DialogTitle>
          <DialogDescription>按资产清单生成并写入主世界观文档；分析结果里的增删改审核通过后会自动同步到这里。</DialogDescription>
        </DialogHeader>
        {isLoading ? <Spinner /> : data?.text
          ? <article className="md-body" data-testid="catalog-md"><ReactMarkdown remarkPlugins={[remarkGfm]}>{data.text}</ReactMarkdown></article>
          : <EmptyState title="暂无资产档案" hint="资产加入清单后会同步到这里。" />}
      </DialogContent>
    </Dialog>
  )
}

function Entry({ pid, e, templates, on, onPick, onCreate, creating, onZoom }: {
  pid: string; e: RosterEntry; templates: Record<string, { label: string }>; on: boolean; onPick: (v: boolean) => void
  onCreate: () => void; creating: boolean; onZoom: (src: string, title: string) => void
}) {
  const built = e.stage !== 'new'
  const st = PHASE[phaseOf(e)]
  return (
    <li className={cn(stack('sm'), 'rounded-lg border bg-card p-2')} data-testid="roster-entry" data-stage={e.stage} data-category={e.category ?? ''}>
      {built ? <SheetPreview pid={pid} e={e} onZoom={onZoom} /> : (
        <div className={cn(stack('xs'), 'aspect-[3/2] items-center justify-center rounded-md bg-muted text-xs text-muted-foreground')}>
          <span>还没创建</span>
          <Button size="sm" onClick={onCreate} disabled={creating}>{creating ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}创建并开始</Button>
        </div>
      )}
      <div className={row('sm', { align: 'center' })}>
        {!built && <Checkbox checked={on} onCheckedChange={v => onPick(!!v)} aria-label={`选择 ${e.name}`} />}
        {built
          ? <Link to="/p/$pid/c/$cid" params={{ pid, cid: e.character_id! }} className="flex-1 truncate text-sm font-medium hover:underline">{e.name}</Link>
          : <span className="min-w-0 flex-1 truncate text-sm font-medium">{e.name}</span>}
        <StatusBadge status={toStatus(st.key)} label={st.label} />
      </div>
      <div className={row('xs', { align: 'center', wrap: true })}>
        <Badge variant="outline">{catLabel(e.category)}</Badge>
        {e.race && <Badge variant="outline">{e.race}</Badge>}
        <Badge variant="outline">{templates[e.template]?.label ?? e.template}</Badge>
      </div>
      <p className="line-clamp-2 text-xs text-muted-foreground" title={e.idea}>{e.idea}</p>
      {e.source && (
        <Collapsible>
          <CollapsibleTrigger className={cn(row('xs', { align: 'center' }), 'text-xs text-muted-foreground hover:text-foreground')}>
            <ChevronDownIcon className="size-3" />设定原文
          </CollapsibleTrigger>
          <CollapsibleContent><p className="mt-1 whitespace-pre-wrap rounded-md bg-muted p-2 text-xs">{e.source}</p></CollapsibleContent>
        </Collapsible>
      )}
    </li>
  )
}

/** The design sheet of a built character, read-only: the picked one (else the newest draw). Picking, rejecting and redrawing happen in one place, the character page's first step. */
function SheetPreview({ pid, e, onZoom }: { pid: string; e: RosterEntry; onZoom: (src: string, title: string) => void }) {
  const cid = e.character_id!
  const done = e.sheets.filter(s => s.status === 'done')
  const busy = e.sheets.filter(s => s.status === 'queued' || s.status === 'running').length
  const current = done.find(s => s.id === e.sheet_id) ?? done[done.length - 1]
  const approved = !!current && current.id === e.sheet_id
  return (
    <div className={cn('relative aspect-[3/2] overflow-hidden rounded-md', current ? 'bg-sheet-key' : 'bg-stage')}>
      {current
        ? <Press className="absolute inset-0 block cursor-zoom-in" onClick={() => onZoom(api.sheetImage(pid, current.id), `${e.name} · 设计稿 #${current.id}`)} aria-label={`放大 ${e.name} 设计稿`}>
            <img src={api.sheetImage(pid, current.id)} alt={`${e.name} 设计稿 #${current.id}`} loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
          </Press>
        : <div className={cn(stack('xs'), 'size-full items-center justify-center text-xs text-white/60')}>
            {busy ? <Spinner className="text-white/70" /> : (
              <>
                <span>还没有设计稿</span>
                <Button size="sm" render={<Link to="/p/$pid/c/$cid" params={{ pid, cid }} />}>去工作台出设计稿</Button>
              </>
            )}
          </div>}
      {current && !approved && (
        <Button size="sm" className="absolute right-1.5 top-1.5" render={<Link to="/p/$pid/c/$cid" params={{ pid, cid }} />}>去选定稿（{done.length} 张）</Button>
      )}
      {busy > 0 && current && <span className={cn(row('xs', { align: 'center' }), 'absolute bottom-1.5 left-1.5 rounded bg-black/60 px-1.5 py-0.5 text-[11px] text-white')}><Spinner className="size-3" />生成中 {busy}</span>}
    </div>
  )
}
