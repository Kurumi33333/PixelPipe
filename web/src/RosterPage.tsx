import { Link } from '@tanstack/react-router'
import { BookOpenTextIcon, CheckIcon, ChevronDownIcon, DicesIcon, HistoryIcon, ImagesIcon, LinkIcon, PlusIcon, RefreshCwIcon, ScanSearchIcon, SparklesIcon, Trash2Icon, Undo2Icon, XIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'
import { api, CATEGORY_LABEL, type AssetCategory, type RosterEntry, type RosterProposal } from './api'
import { ArtSpecPanel } from './ArtSpecPanel'
import { KIND, ProposalDialog, STATUS } from './ProposalDialog'
import { useCharacterMutations, useProjectMutations, useRoster, useRosterCatalog, useRosterMutations, useRosterOrphans, useRosterProposals, useTemplates, useArtStyle } from './queries'
import { Muted, PageTitle, ScrollColumn, Split, row, stack } from '@/components/layout'

const STAGE: Record<RosterEntry['stage'], { label: string; cls?: string }> = {
  new: { label: '未出稿' },
  draft: { label: '设定草稿' },
  confirmed: { label: '待出设计稿' },
  designed: { label: '设计稿已定', cls: 'bg-pass/15 text-pass' },
}

const CATEGORY = CATEGORY_LABEL
const catLabel = (c: string | null | undefined) => (c ? CATEGORY[c as AssetCategory] ?? c : '未分类')

type Filter = 'all' | 'new' | 'review' | 'designed'
const FILTERS: [Filter, string][] = [['all', '全部'], ['new', '未出稿'], ['review', '待定稿'], ['designed', '已定稿']]
const inFilter = (e: RosterEntry, f: Filter) =>
  f === 'all' || (f === 'new' ? e.stage === 'new' : f === 'designed' ? e.stage === 'designed' : e.stage !== 'new' && e.stage !== 'designed')

/** Category tabs, in the sidebar's shelf order; entries the Agent has not classified yet get their own tab instead of a guess. */
type CatTab = AssetCategory | 'none' | 'all'
const catOf = (e: RosterEntry): CatTab => e.category ?? 'none'

/** Design level 3 (handbook §25, §39, §41): the persistent asset roster, and the only way in for a new asset - it is reserved here
 *  first, then built. Every change (analyse the world, add, remove, adopt) is shown as a diff and only written - roster and the
 *  uploaded world documents together (the Agent's prose edits plus the generated catalogue, §43), with a backup - once the user approves. */
export function RosterPage({ pid }: { pid: string }) {
  const { data: roster = [] } = useRoster(pid)
  const { data: templates = {} } = useTemplates(pid)
  const { data: proposals = [] } = useRosterProposals(pid)
  const { data: orphans = [] } = useRosterOrphans(pid)
  const { syncCharacters } = useProjectMutations(pid)
  const m = useRosterMutations(pid)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [filter, setFilter] = useState<Filter>('all')
  const [cat, setCat] = useState<CatTab>('all')
  const [zoom, setZoom] = useState<{ title: string; src: string } | null>(null)
  const [adding, setAdding] = useState(false)
  const [request, setRequest] = useState('')
  const [reviewId, setReviewId] = useState<number | null>(null)
  const [catalogOpen, setCatalogOpen] = useState(false)
  const artKey = `pp.artOk.${pid}`
  const [artOk, setArtOk] = useState(() => { try { return localStorage.getItem(artKey) === '1' } catch { return false } })
  const art = useArtStyle(pid)
  const [userStep, setUserStep] = useState<number | null>(null)

  const unbuilt = roster.filter(e => e.stage === 'new')
  const sel = unbuilt.filter(e => picked.has(e.id)).map(e => e.id)
  const cats = ([...Object.keys(CATEGORY), 'none'] as CatTab[]).map(c => [c, roster.filter(e => catOf(e) === c).length] as const).filter(([, n]) => n > 0)
  const shown = roster.filter(e => inFilter(e, filter) && (cat === 'all' || catOf(e) === cat))
  const races = [...new Set(roster.map(e => e.race).filter(Boolean))]
  const pending = proposals.filter(p => p.status === 'pending')
  const pendingAdopt = pending.find(p => p.kind === 'adopt')
  const artDone = artOk || roster.length > 0
  // analysed once an analyze proposal is waiting for review or was applied (or the roster already carries categories)
  const analyzeProposal = proposals.find(p => p.kind === 'analyze' && (p.status === 'pending' || p.status === 'applied'))
  const analyzed = roster.some(e => e.category) || !!analyzeProposal
  const applied = proposals.some(p => p.status === 'applied')
  const designedCount = roster.filter(e => e.stage === 'designed').length
  const reviewed = pending.length === 0 && (applied || roster.some(e => e.category))
  const auto = !artDone ? 1 : pending.length || !analyzed ? 2 : 3
  const step = userStep ?? auto
  const STEPS: [number, string, boolean][] = [[1, '美术规范', artDone], [2, '分析并审核世界观', reviewed], [3, '出设计稿并审核', roster.length > 0 && designedCount === roster.length]]
  const toggle = (id: string, on: boolean) => setPicked(p => { const n = new Set(p); if (on) n.add(id); else n.delete(id); return n })
  const planning = m.plan.isPending

  async function plan(mode: RosterProposal['kind'], req = '', ids: string[] = []) {
    const p = await m.plan.mutateAsync({ mode, request: req, ids })
    setReviewId(p.id)
    setUserStep(null)
    return p
  }

  const stepState = (n: number, done: boolean) =>
    n === 2 && pending.length > 0 ? `待审核 ${pending.length}`
      : n === 3 && roster.length > 0 && !done ? `已定稿 ${designedCount} / ${roster.length}`
      : done ? '已完成' : step === n ? '进行中' : '未开始'
  const styleBusy = art.analyze.isPending
  const awaitingSheet = roster.filter(e => e.stage === 'confirmed')
  const [building, setBuilding] = useState(false)
  /** One step for the user: the selected entries get a drafted, confirmed spec and their design sheets are queued. */
  async function buildAndDraw(ids: string[] = sel) {
    setBuilding(true)
    try {
      const res = await m.build.mutateAsync({ ids, confirm: true })
      if (res.created.length) await m.sheets.mutateAsync({ n: 2, ids: res.created })
      setPicked(new Set())
    } finally { setBuilding(false) }
  }
  const analyzing = planning && m.plan.variables?.mode === 'analyze'
  const spin = (on: boolean, icon: ReactNode) => (on ? <Spinner data-icon="inline-start" /> : icon)

  // Right column: global actions (always), the steps with their state, and the actions of the current step.
  const rail = (
    <div className={stack('lg')}>
      <Card>
        <CardContent className={stack('xs')}>
          <Button variant="ghost" className="justify-start" onClick={() => setCatalogOpen(true)}><BookOpenTextIcon data-icon="inline-start" />资产档案</Button>
          <Button variant="ghost" className="justify-start" onClick={() => syncCharacters.mutate()} disabled={syncCharacters.isPending}
            title="把项目里 characters/*.json 的已有角色读进来；设定集里没有它们条目的，会出现「收编」提示">
            <RefreshCwIcon data-icon="inline-start" />导入已有角色文件
          </Button>
        </CardContent>
      </Card>
      <Card>
        <CardContent>
          <ol className={stack('xs')} aria-label="步骤">
            {STEPS.map(([n, title, done]) => (
              <li key={n}>
                <button type="button" onClick={() => setUserStep(n)} aria-current={step === n ? 'step' : undefined}
                  className={cn(row('sm', { align: 'center' }), 'w-full rounded-lg p-2 text-left text-sm transition-colors hover:bg-accent', step === n && 'bg-accent')}>
                  <span className={cn('grid size-5 shrink-0 place-items-center rounded-full text-xs font-medium', done ? 'bg-pass text-background' : step === n ? 'bg-primary text-primary-foreground' : 'bg-muted text-muted-foreground')}>
                    {done ? <CheckIcon className="size-3" /> : n}
                  </span>
                  <span className={cn(stack('xs'), 'min-w-0')}>
                    <span className="font-medium">{title}</span>
                    <span className="text-xs text-muted-foreground">{stepState(n, done)}</span>
                  </span>
                </button>
              </li>
            ))}
          </ol>
        </CardContent>
      </Card>
      <div className={stack('xs')}>
          {step === 1 && (
            <>
              <Button variant={art.style ? 'outline' : 'default'} onClick={() => art.analyze.mutate()} disabled={styleBusy}>
                {spin(styleBusy, <SparklesIcon data-icon="inline-start" />)}{styleBusy ? '正在读世界观…' : art.style ? '重新分析画风' : '分析画风'}
              </Button>
              <Button disabled={!art.style && !artDone} onClick={() => { try { localStorage.setItem(artKey, '1') } catch { /* private mode */ } setArtOk(true); setUserStep(2) }}>
                {artDone ? '已确认，下一步' : '确认，下一步'}
              </Button>
            </>
          )}
          {step === 2 && (
            <>
              {pending.map(pr => <Button key={pr.id} onClick={() => setReviewId(pr.id)}>审核提案 #{pr.id}（{KIND[pr.kind]}）</Button>)}
              <Button variant={analyzed ? 'outline' : 'default'} onClick={() => plan('analyze')} disabled={planning}>
                {spin(analyzing, <ScanSearchIcon data-icon="inline-start" />)}{analyzed ? '重新分析' : '分析世界观'}
              </Button>
            </>
          )}
          {step === 3 && (
            <>
              <Button variant="outline" onClick={() => setAdding(a => !a)}><PlusIcon data-icon="inline-start" />追加资产</Button>
              {unbuilt.length > 0 && (
                <>
                  <div className={cn(row('sm', { align: 'center' }), 'justify-between px-1 pt-2 text-xs text-muted-foreground')}>
                    <span>已选 {sel.length} / 未出稿 {unbuilt.length}</span>
                    <button type="button" className="hover:text-foreground" onClick={() => setPicked(sel.length ? new Set() : new Set(unbuilt.map(e => e.id)))}>{sel.length ? '清除选择' : '全选未出稿'}</button>
                  </div>
                  <Button onClick={() => buildAndDraw()} disabled={!sel.length || building}
                    title="Agent 起草设定并确认，再为每个排队抽 2 张设计稿（消耗生图额度）。设计稿定下来的资产才算入库。">
                    {spin(building, <ImagesIcon data-icon="inline-start" />)}出设计稿
                  </Button>
                  <Button variant="outline" className="text-fail" onClick={async () => { await plan('remove', '', sel); setPicked(new Set()) }} disabled={!sel.length || planning}>
                    <Trash2Icon data-icon="inline-start" />从设定集删除（Agent 起草）
                  </Button>
                </>
              )}
              {awaitingSheet.length > 0 && (
                <Button variant="outline" className="mt-2" onClick={() => m.sheets.mutate({ n: 2, ids: awaitingSheet.map(e => e.id) })} disabled={m.sheets.isPending}
                  title="这些资产设定已确认、还没有设计稿：各排队抽 2 张（消耗生图额度）">
                  {spin(m.sheets.isPending, <ImagesIcon data-icon="inline-start" />)}补出 {awaitingSheet.length} 个待出的设计稿
                </Button>
              )}
            </>
          )}
      </div>
    </div>
  )

  return (
    <ScrollColumn>
      <Split rail={rail}>
        <PageTitle>资产设定集 <span className="text-sm font-normal text-muted-foreground">{roster.length} 项 · 未出稿 {unbuilt.length}{races.length > 0 && ` · ${races.length} 个种族/势力`}</span></PageTitle>
        {step === 1 && <Card><CardContent><ArtSpecPanel style={art.style} loading={art.loading} /></CardContent></Card>}
        {step === 2 && (
          <Card>
            <CardContent className={stack('md')}>
              {analyzing && <p className={cn(row('sm', { align: 'center' }), 'text-sm text-muted-foreground')} role="status"><Spinner />Agent 正在读完整个世界观，可能要几分钟…</p>}
              {!analyzing && pending.length > 0 && <p className="text-sm">已分析完成，{pending.length} 个提案等你审核。</p>}
              {!analyzing && pending.length === 0 && (analyzed
                ? <p className={cn(row('sm', { align: 'center' }), 'text-sm')}><CheckIcon className="size-4 text-pass" />已分析完成，结果已采用。</p>
                : <Muted size="sm">还没有分析。</Muted>)}
              {proposals.length > 0 && <History proposals={proposals} onOpen={setReviewId} m={m} />}
            </CardContent>
          </Card>
        )}
        {step === 3 && orphans.length > 0 && (
          <Alert data-testid="orphans">
            <AlertDescription className={row('sm', { align: 'center', wrap: true })}>
              <span className="min-w-0 flex-1 basis-64">
                有 <b>{orphans.length}</b> 个资产已经建好、在侧边栏里，但设定集里没有它们的条目（例如 {orphans.slice(0, 3).map(o => o.name).join('、')}）。
                收编后两边一致，原有进度不受影响。
              </span>
              {pendingAdopt
                ? <Button size="sm" onClick={() => setReviewId(pendingAdopt.id)}><LinkIcon data-icon="inline-start" />审核收编方案 #{pendingAdopt.id}</Button>
                : <Button size="sm" onClick={() => plan('adopt')} disabled={planning}><LinkIcon data-icon="inline-start" />起草收编方案</Button>}
            </AlertDescription>
          </Alert>
        )}
        {step === 3 && adding && (
          <Card>
            <CardContent className={stack('sm')}>
              <Textarea aria-label="追加什么" rows={4} value={request} onChange={e => setRequest(e.target.value)}
                placeholder={'描述要追加的资产，可以一次写多个：\n例如「再加一个北方雪原的猎人部族：猎人、萨满、雪狼，以及他们的兽皮帐篷」。'} />
              <div className={cn(row('sm', { align: 'center' }), 'justify-between')}>
                <Muted>Agent 会补全类别、种族和设定，并更新世界观文档里的资产档案；已有的条目不会被覆盖。</Muted>
                <Button onClick={async () => { await plan('add', request); setRequest(''); setAdding(false) }} disabled={!request.trim() || planning}>
                  {spin(planning && m.plan.variables?.mode === 'add', null)}让 Agent 起草追加方案
                </Button>
              </div>
            </CardContent>
          </Card>
        )}

      {step === 3 && (
      <>
      <div className={row('xs', { align: 'center', wrap: true })} role="tablist" aria-label="类别">
        <Button size="sm" variant={cat === 'all' ? 'secondary' : 'ghost'} onClick={() => setCat('all')}>全部类别 <span className="tabular-nums text-muted-foreground">{roster.length}</span></Button>
        {cats.map(([c, n]) => (
          <Button key={c} size="sm" variant={cat === c ? 'secondary' : 'ghost'} onClick={() => setCat(c)}
            title={c === 'none' ? '还没分类：「分析世界观」会补上' : undefined}>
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

      {roster.length === 0 && <p className="py-8 text-center text-sm text-muted-foreground">还没有条目。先上传世界观文档，再点「分析世界观」让 Agent 列出资产。</p>}
      <ul className="grid grid-cols-[repeat(auto-fill,minmax(280px,1fr))] gap-3" data-testid="roster-list">
        {shown.map(e => (
          <Entry key={e.id} pid={pid} e={e} templates={templates} on={picked.has(e.id)} onPick={v => toggle(e.id, v)} onDraw={() => buildAndDraw([e.id])} drawing={building} m={m}
            onRemove={() => plan('remove', '', [e.id])} onZoom={(src, title) => setZoom({ src, title })} />
        ))}
      </ul>

      </>
      )}
      </Split>

      <ProposalDialog pid={pid} proposal={proposals.find(p => p.id === reviewId) ?? null} onClose={() => setReviewId(null)} m={m} />
      <CatalogDialog pid={pid} open={catalogOpen} onClose={() => setCatalogOpen(false)} />

      <Dialog open={!!zoom} onOpenChange={o => { if (!o) setZoom(null) }}>
        <DialogContent className="max-w-5xl sm:max-w-5xl">
          <DialogHeader><DialogTitle>{zoom?.title}</DialogTitle></DialogHeader>
          {zoom && <img src={zoom.src} alt={zoom.title} className="pixel max-h-[80vh] w-full rounded-md bg-stage object-contain" />}
        </DialogContent>
      </Dialog>
    </ScrollColumn>
  )
}

function History({ proposals, onOpen, m }: { proposals: RosterProposal[]; onOpen: (id: number) => void; m: ReturnType<typeof useRosterMutations> }) {
  return (
    <Collapsible>
      <CollapsibleTrigger className={cn(row('xs', { align: 'center' }), 'text-sm text-muted-foreground hover:text-foreground')}>
        <HistoryIcon className="size-4" />修改记录 {proposals.length}<ChevronDownIcon className="size-3" />
      </CollapsibleTrigger>
      <CollapsibleContent>
        <ul className={cn(stack('xs'), 'mt-2')} data-testid="proposal-history">
          {proposals.map(p => (
            <li key={p.id} className={cn(row('sm', { align: 'center' }), 'rounded-md border bg-card px-2.5 py-1.5 text-sm')}>
              <Badge variant="secondary" className={STATUS[p.status].cls}>{STATUS[p.status].label}</Badge>
              <span className="font-medium">{KIND[p.kind]}</span>
              <span className="min-w-0 flex-1 truncate text-xs text-muted-foreground" title={p.summary}>
                +{p.add.length} −{p.remove.length} ~{p.update.length} · {p.summary}
              </span>
              <span className="text-xs text-muted-foreground">{p.created_at.slice(5, 16).replace('T', ' ')}</span>
              <Button size="sm" variant="ghost" onClick={() => onOpen(p.id)}>查看</Button>
              {p.can_rollback && (
                <Button size="sm" variant="outline" disabled={m.decide.isPending} onClick={() => m.decide.mutate({ id: p.id, action: 'rollback' })}>
                  <Undo2Icon data-icon="inline-start" />回滚
                </Button>
              )}
            </li>
          ))}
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
          <DialogDescription>按资产设定集生成，写在主世界观文档的末尾，只读；要改请追加或删除资产，审核采用后一起更新。</DialogDescription>
        </DialogHeader>
        {isLoading ? <Spinner /> : data?.text
          ? <article className="md-body" data-testid="catalog-md"><ReactMarkdown remarkPlugins={[remarkGfm]}>{data.text}</ReactMarkdown></article>
          : <Muted size="sm">还没有资产档案。先「分析世界观」或追加资产。</Muted>}
      </DialogContent>
    </Dialog>
  )
}

function Entry({ pid, e, templates, on, onPick, onDraw, drawing, m, onRemove, onZoom }: {
  pid: string; e: RosterEntry; templates: Record<string, { label: string }>; on: boolean; onPick: (v: boolean) => void
  onDraw: () => void; drawing: boolean
  m: ReturnType<typeof useRosterMutations>; onRemove: () => void; onZoom: (src: string, title: string) => void
}) {
  const built = e.stage !== 'new'
  const st = STAGE[e.stage]
  const [name, setName] = useState(e.name)
  return (
    <li className={cn(stack('sm'), 'rounded-lg border bg-card p-2')} data-testid="roster-entry" data-stage={e.stage} data-category={e.category ?? ''}>
      {built ? <SheetPreview pid={pid} e={e} onZoom={onZoom} /> : (
        <div className={cn(stack('xs'), 'aspect-[3/2] items-center justify-center rounded-md bg-muted text-xs text-muted-foreground')}>
          <span>还没出设计稿</span>
          <Button size="sm" onClick={onDraw} disabled={drawing}>{drawing ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}出设计稿</Button>
        </div>
      )}
      <div className={row('sm', { align: 'center' })}>
        {!built && <Checkbox checked={on} onCheckedChange={v => onPick(!!v)} aria-label={`选择 ${e.name}`} />}
        {built
          ? <Link to="/p/$pid/c/$cid" params={{ pid, cid: e.character_id! }} className="flex-1 truncate text-sm font-medium hover:underline">{e.name}</Link>
          : <Input value={name} onChange={ev => setName(ev.target.value)} aria-label="名称" className="h-8 flex-1"
              onBlur={() => name.trim() && name !== e.name && m.patch.mutate({ id: e.id, fields: { name: name.trim() } })} />}
        <Badge variant="secondary" className={st.cls}>{st.label}</Badge>
        {!built && (
          <Button size="icon" variant="ghost" aria-label={`删除 ${e.name}`} title="由 Agent 起草删除方案，审核后才会删除" onClick={onRemove} disabled={m.plan.isPending}><Trash2Icon /></Button>
        )}
      </div>
      <div className={row('xs', { align: 'center', wrap: true })}>
        <Badge variant="outline">{catLabel(e.category)}</Badge>
        {e.race && <Badge variant="outline">{e.race}</Badge>}
        {built
          ? <Badge variant="outline">{templates[e.template]?.label ?? e.template}</Badge>
          : <select value={e.template} aria-label="资产模板" className="h-6 rounded-md border bg-background px-1.5 text-xs"
              onChange={ev => m.patch.mutate({ id: e.id, fields: { template: ev.target.value } })}>
              {Object.entries(templates).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}
            </select>}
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

/** The design sheet of a built character: big preview, the other draws as thumbnails, approve / reject / redraw on this card only. */
function SheetPreview({ pid, e, onZoom }: { pid: string; e: RosterEntry; onZoom: (src: string, title: string) => void }) {
  const cid = e.character_id!
  const cm = useCharacterMutations(pid, cid)
  const [pickedId, setPickedId] = useState<number | null>(null)
  const done = e.sheets.filter(s => s.status === 'done')
  const busy = e.sheets.filter(s => s.status === 'queued' || s.status === 'running').length
  const current = done.find(s => s.id === pickedId) ?? done.find(s => s.id === e.sheet_id) ?? done[done.length - 1]
  const approved = !!current && current.id === e.sheet_id
  return (
    <div className={stack('xs')}>
      <div className={cn('relative aspect-[3/2] overflow-hidden rounded-md bg-stage', approved && 'ring-2 ring-pass/60')}>
        {current
          ? <button type="button" className="absolute inset-0 block cursor-zoom-in" onClick={() => onZoom(api.sheetImage(pid, current.id), `${e.name} · 设计稿 #${current.id}`)} aria-label={`放大 ${e.name} 设计稿`}>
              <img src={api.sheetImage(pid, current.id)} alt={`${e.name} 设计稿 #${current.id}`} loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
            </button>
          : <div className="grid size-full place-items-center text-xs text-white/60">{busy ? <Spinner className="text-white/70" /> : '还没有设计稿'}</div>}
        {approved && <Badge className="absolute right-1.5 top-1.5 bg-pass text-background">已定稿</Badge>}
        {current && !approved && (
          <Button size="sm" className="absolute right-1.5 top-1.5" onClick={() => cm.approveSheet.mutate(current.id)} disabled={cm.approveSheet.isPending}><CheckIcon data-icon="inline-start" />定稿</Button>
        )}
        {current && (
          <Button size="sm" variant="secondary" className="absolute left-1.5 top-1.5 text-fail" onClick={() => { cm.rejectSheet.mutate(current.id); setPickedId(null) }}
            title="淘汰这张设计稿（已定稿的也会被撤销）"><XIcon data-icon="inline-start" />淘汰</Button>
        )}
        {current && (
          <Button size="sm" variant="secondary" className="absolute bottom-1.5 right-1.5" onClick={() => cm.drawSheets.mutate(2)} disabled={cm.drawSheets.isPending || e.stage === 'draft'}
            title={e.stage === 'draft' ? '先去角色页确认文字设定' : '再抽 2 张设计稿，旧的保留'}>
            <DicesIcon data-icon="inline-start" />重抽
          </Button>
        )}
        <div className={cn(stack('xs'), 'absolute bottom-1.5 left-1.5 items-start')}>
          {!approved && current?.check && current.check !== 'pass' && (
            <Badge className="bg-warn text-background" title={current.check_note ?? undefined}>尺寸不一致</Badge>
          )}
          {busy > 0 && current && <span className={cn(row('xs', { align: 'center' }), 'rounded bg-black/60 px-1.5 py-0.5 text-[11px] text-white')}><Spinner className="size-3" />生成中 {busy}</span>}
        </div>
      </div>
      {done.length > 1 && (
        <div className={row('xs')}>
          {done.map(s => (
            <button key={s.id} type="button" onClick={() => setPickedId(s.id)} aria-label={`看设计稿 #${s.id}`}
              className={cn('h-9 w-14 overflow-hidden rounded border bg-stage', s.id === current?.id && 'ring-2 ring-primary', s.id === e.sheet_id && 'border-pass')}>
              <img src={api.sheetImage(pid, s.id)} alt="" loading="lazy" className="pixel size-full object-contain" />
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
