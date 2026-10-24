import { Link } from '@tanstack/react-router'
import { BookOpenTextIcon, CheckIcon, ChevronDownIcon, DicesIcon, FileDiffIcon, HistoryIcon, ImagesIcon, LinkIcon, PlusIcon, RefreshCwIcon, ScanSearchIcon, Trash2Icon, Undo2Icon, XIcon } from 'lucide-react'
import { useState } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'
import { api, CATEGORY_LABEL, type AssetCategory, type RosterEntry, type RosterProposal } from './api'
import { useCharacterMutations, useProjectMutations, useRoster, useRosterCatalog, useRosterMutations, useRosterOrphans, useRosterProposals, useTemplates } from './queries'

const STAGE: Record<RosterEntry['stage'], { label: string; cls?: string }> = {
  new: { label: '未建' },
  draft: { label: '设定草稿' },
  confirmed: { label: '待出设计稿' },
  designed: { label: '设计稿已定', cls: 'bg-pass/15 text-pass' },
}

const CATEGORY = CATEGORY_LABEL
const catLabel = (c: string | null | undefined) => (c ? CATEGORY[c as AssetCategory] ?? c : '未分类')

type Filter = 'all' | 'new' | 'review' | 'designed'
const FILTERS: [Filter, string][] = [['all', '全部'], ['new', '未建'], ['review', '待定稿'], ['designed', '已定稿']]
const inFilter = (e: RosterEntry, f: Filter) =>
  f === 'all' || (f === 'new' ? e.stage === 'new' : f === 'designed' ? e.stage === 'designed' : e.stage !== 'new' && e.stage !== 'designed')

const KIND: Record<RosterProposal['kind'], string> = { analyze: '分析世界观', add: '追加', remove: '删除', adopt: '收编已有资产' }
/** Category tabs, in the sidebar's shelf order; entries the Agent has not classified yet get their own tab instead of a guess. */
type CatTab = AssetCategory | 'none' | 'all'
const catOf = (e: RosterEntry): CatTab => e.category ?? 'none'
const STATUS: Record<RosterProposal['status'], { label: string; cls?: string }> = {
  pending: { label: '待审核' }, applied: { label: '已落库', cls: 'bg-pass/15 text-pass' }, rejected: { label: '已放弃' }, rolled_back: { label: '已回滚' },
}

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
  const [confirm, setConfirm] = useState(true)
  const [filter, setFilter] = useState<Filter>('all')
  const [cat, setCat] = useState<CatTab>('all')
  const [zoom, setZoom] = useState<{ title: string; src: string } | null>(null)
  const [adding, setAdding] = useState(false)
  const [request, setRequest] = useState('')
  const [reviewId, setReviewId] = useState<number | null>(null)
  const [catalogOpen, setCatalogOpen] = useState(false)

  const unbuilt = roster.filter(e => e.stage === 'new')
  const sel = unbuilt.filter(e => picked.has(e.id)).map(e => e.id)
  const cats = ([...Object.keys(CATEGORY), 'none'] as CatTab[]).map(c => [c, roster.filter(e => catOf(e) === c).length] as const).filter(([, n]) => n > 0)
  const shown = roster.filter(e => inFilter(e, filter) && (cat === 'all' || catOf(e) === cat))
  const races = [...new Set(roster.map(e => e.race).filter(Boolean))]
  const pending = proposals.filter(p => p.status === 'pending')
  const pendingAdopt = pending.find(p => p.kind === 'adopt')
  const toggle = (id: string, on: boolean) => setPicked(p => { const n = new Set(p); if (on) n.add(id); else n.delete(id); return n })
  const planning = m.plan.isPending

  async function plan(mode: RosterProposal['kind'], req = '', ids: string[] = []) {
    const p = await m.plan.mutateAsync({ mode, request: req, ids })
    setReviewId(p.id)
    return p
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
      <Card>
        {/* on a phone the actions drop below the description instead of squeezing the title into a narrow column */}
        <CardHeader className="max-sm:grid-cols-1!">
          <CardTitle>资产设定集 <span className="text-sm font-normal text-muted-foreground">{roster.length} 项 · 未建 {unbuilt.length}{races.length > 0 && ` · ${races.length} 个种族/势力`}</span></CardTitle>
          <CardDescription>
            所有资产都从这里来：先让 Agent 通读世界观，列出人物、生物、建筑、植物、道具等全部资产并预留位置，再从这里创建、出设计稿。设定集里没有的东西不能直接建；要加就在这里追加：Agent 同时改资产清单和世界观文档本身（在合适的位置写入或删改设定，并更新文末的「资产档案」），先给你看差异，同意后才写入，并留备份可回滚。分类和左侧侧边栏的资产架一一对应。
          </CardDescription>
          <CardAction className="flex flex-wrap items-center gap-2 max-sm:col-start-1 max-sm:row-span-1 max-sm:row-start-3 max-sm:justify-self-start max-sm:pt-2">
            <Button variant="outline" onClick={() => setCatalogOpen(true)}><BookOpenTextIcon data-icon="inline-start" />资产档案</Button>
            <Button variant="ghost" size="icon" onClick={() => syncCharacters.mutate()} disabled={syncCharacters.isPending} aria-label="从文件同步"
              title="从 characters/*.json 读入已有资产；不在设定集里的会出现在「收编」提示里">
              <RefreshCwIcon />
            </Button>
            <Button variant="outline" onClick={() => m.sheets.mutate(2)} disabled={m.sheets.isPending}
              title="为所有「设定已确认」且还没有设计稿的角色各抽 2 张设计稿">
              <ImagesIcon data-icon="inline-start" />批量抽设计稿
            </Button>
          </CardAction>
        </CardHeader>
        <CardContent className="flex flex-col gap-3">
          <ol className="grid gap-2 sm:grid-cols-3" aria-label="流程">
            <Step n={1} title="分析世界观" done={roster.some(e => e.category)} hint="Agent 通读世界观文档，补齐各类资产并标注类别、种族">
              <Button size="sm" onClick={() => plan('analyze')} disabled={planning}>
                {planning && m.plan.variables?.mode === 'analyze' ? <Spinner data-icon="inline-start" /> : <ScanSearchIcon data-icon="inline-start" />}
                {roster.some(e => e.category) ? '重新分析' : '分析世界观'}
              </Button>
            </Step>
            <Step n={2} title="审核差异并采用" done={proposals.some(p => p.status === 'applied')}
              hint={pending.length ? `有 ${pending.length} 个提案待你审核` : '提案不会直接写入，先看差异再决定'}>
              <Button size="sm" variant={pending.length ? 'default' : 'outline'} disabled={!pending.length} onClick={() => setReviewId(pending[0].id)}>
                审核提案{pending.length > 0 && ` (${pending.length})`}
              </Button>
            </Step>
            <Step n={3} title="追加 / 删除资产" hint="用一句话描述要加的资产，或勾选要删的条目，仍由 Agent 同步到世界观">
              <Button size="sm" variant="outline" onClick={() => setAdding(a => !a)}><PlusIcon data-icon="inline-start" />追加资产</Button>
            </Step>
          </ol>
          {orphans.length > 0 && (
            <Alert data-testid="orphans">
              <AlertDescription className="flex flex-wrap items-center gap-2">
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
          {planning && <p className="flex items-center gap-2 text-sm text-muted-foreground" role="status"><Spinner />Agent 正在处理「{KIND[m.plan.variables!.mode]}」，读完整个世界观可能要几分钟…</p>}
          {adding && (
            <div className="flex flex-col gap-2 rounded-lg border bg-muted/30 p-3">
              <Textarea aria-label="追加什么" rows={4} value={request} onChange={e => setRequest(e.target.value)}
                placeholder={'描述要追加的资产，可以一次写多个：\n例如「再加一个北方雪原的猎人部族：猎人、萨满、雪狼，以及他们的兽皮帐篷」。'} />
              <div className="flex items-center justify-between gap-2">
                <p className="text-xs text-muted-foreground">Agent 会补全类别、种族和设定，并更新世界观文档里的资产档案；已有的条目不会被覆盖。</p>
                <Button onClick={async () => { await plan('add', request); setRequest(''); setAdding(false) }} disabled={!request.trim() || planning}>
                  {planning && m.plan.variables?.mode === 'add' ? <Spinner data-icon="inline-start" /> : null}让 Agent 起草追加方案
                </Button>
              </div>
            </div>
          )}
        </CardContent>
      </Card>

      <div className="flex flex-wrap items-center gap-1.5" role="tablist" aria-label="类别">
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
          <Entry key={e.id} pid={pid} e={e} templates={templates} on={picked.has(e.id)} onPick={v => toggle(e.id, v)} m={m}
            onRemove={() => plan('remove', '', [e.id])} onZoom={(src, title) => setZoom({ src, title })} />
        ))}
      </ul>

      {unbuilt.length > 0 && (
        <div className="sticky bottom-0 flex items-center justify-between gap-3 rounded-lg border bg-background p-2.5">
          <label className="flex items-center gap-2 text-sm">
            <Checkbox checked={confirm} onCheckedChange={v => setConfirm(!!v)} />直接确认设定
          </label>
          <div className="flex gap-2">
            <Button variant="ghost" onClick={() => setPicked(new Set(unbuilt.map(e => e.id)))}>全选未建</Button>
            <Button variant="outline" className="text-fail" onClick={async () => { await plan('remove', '', sel); setPicked(new Set()) }} disabled={!sel.length || planning}>
              <Trash2Icon data-icon="inline-start" />删除 {sel.length} 个（Agent 起草）
            </Button>
            <Button onClick={async () => { await m.build.mutateAsync({ ids: sel, confirm }); setPicked(new Set()) }} disabled={!sel.length || m.build.isPending}>
              {m.build.isPending && <Spinner data-icon="inline-start" />}创建 {sel.length} 个资产
            </Button>
          </div>
        </div>
      )}

      {proposals.length > 0 && <History proposals={proposals} onOpen={setReviewId} m={m} />}

      <ProposalDialog proposal={proposals.find(p => p.id === reviewId) ?? null} onClose={() => setReviewId(null)} m={m} />
      <CatalogDialog pid={pid} open={catalogOpen} onClose={() => setCatalogOpen(false)} />

      <Dialog open={!!zoom} onOpenChange={o => { if (!o) setZoom(null) }}>
        <DialogContent className="max-w-5xl sm:max-w-5xl">
          <DialogHeader><DialogTitle>{zoom?.title}</DialogTitle></DialogHeader>
          {zoom && <img src={zoom.src} alt={zoom.title} className="pixel max-h-[80vh] w-full rounded-md bg-stage object-contain" />}
        </DialogContent>
      </Dialog>
    </div>
  )
}

function Step({ n, title, hint, done, children }: { n: number; title: string; hint: string; done?: boolean; children: React.ReactNode }) {
  return (
    <li className="flex flex-col gap-2 rounded-lg border bg-card p-3">
      <div className="flex items-center gap-2">
        <span className={cn('grid size-5 place-items-center rounded-full text-xs font-medium', done ? 'bg-pass text-background' : 'bg-muted text-muted-foreground')}>
          {done ? <CheckIcon className="size-3" /> : n}
        </span>
        <span className="text-sm font-medium">{title}</span>
      </div>
      <p className="flex-1 text-xs text-muted-foreground">{hint}</p>
      <div>{children}</div>
    </li>
  )
}

/** The review dialog: what the Agent wants to change, as entry lists plus a unified diff per world document. Nothing is written before "采用". */
function ProposalDialog({ proposal: p, onClose, m }: { proposal: RosterProposal | null; onClose: () => void; m: ReturnType<typeof useRosterMutations> }) {
  const busy = m.decide.isPending
  const decide = async (action: 'apply' | 'reject' | 'rollback') => { await m.decide.mutateAsync({ id: p!.id, action }); if (action !== 'apply') onClose() }
  return (
    <Dialog open={!!p} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="flex max-h-[90vh] max-w-4xl flex-col gap-3 sm:max-w-4xl" data-testid="proposal-dialog">
        {p && (
          <>
            <DialogHeader>
              <DialogTitle>{KIND[p.kind]}方案 #{p.id} <Badge variant="secondary" className={cn('ml-1 align-middle', STATUS[p.status].cls)}>{STATUS[p.status].label}</Badge></DialogTitle>
              <DialogDescription>
                {p.request ? `你的要求：${p.request}` : p.kind === 'adopt' ? '不经 Agent：把已经建成、但设定集里没有的资产补进清单和资产档案，资产本身和进度都不动。' : '由 Agent 根据世界观起草。'}
              </DialogDescription>
            </DialogHeader>
            <div className="flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto">
              {p.summary && <Alert><AlertDescription className="whitespace-pre-wrap">{p.summary}</AlertDescription></Alert>}
              {p.stale && <Alert variant="destructive"><AlertDescription>资产清单或世界观在起草之后变过了，这个方案不能再采用，请放弃后重新起草。</AlertDescription></Alert>}
              {p.link.length > 0 && (
                <ChangeList title={`关联 ${p.link.length}`} tone="update" empty="">
                  {p.link.map(l => <li key={l.id}><b>{l.name}</b> <span className="text-xs text-muted-foreground">设定集里的未建条目与同 ID 的已有资产接上</span></li>)}
                </ChangeList>
              )}
              <div className="grid gap-3 md:grid-cols-3">
                <ChangeList title={`新增 ${p.add.length}`} tone="add" empty="没有新增">
                  {p.add.map(a => <li key={a.id}><b>{a.name}</b> <span className="text-muted-foreground">{catLabel(a.category)}{a.race && ` · ${a.race}`}{a.character_id && ' · 已建成'}</span><br /><span className="text-xs text-muted-foreground">{a.idea}</span></li>)}
                </ChangeList>
                <ChangeList title={`删除 ${p.remove.length}`} tone="remove" empty="没有删除">
                  {p.remove.map(r => <li key={r.id}><b>{r.name}</b>{r.reason && <><br /><span className="text-xs text-muted-foreground">{r.reason}</span></>}</li>)}
                </ChangeList>
                <ChangeList title={`改分类 ${p.update.length}`} tone="update" empty="没有改动">
                  {p.update.map(u => (
                    <li key={u.id}><b>{u.name}</b><br /><span className="text-xs text-muted-foreground">
                      {catLabel(u.was.category)}{u.was.race && ` · ${u.was.race}`} → {catLabel(u.category)}{u.race && ` · ${u.race}`}</span></li>
                  ))}
                </ChangeList>
              </div>
              {p.warnings.length > 0 && (
                <Alert className="border-warn/50" data-testid="proposal-warnings">
                  <AlertDescription>
                    <ul className="flex list-disc flex-col gap-0.5 pl-4 text-warn">{p.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul>
                  </AlertDescription>
                </Alert>
              )}
              <DocDiffs diff={p.diff} />
              {p.status === 'applied' && <p className="text-xs text-muted-foreground">已落库{p.backup && '，落库前的资产清单和被改的世界观文档已备份'}。{p.can_rollback ? '这是最近一次落库，可以回滚。' : '只有最近一次落库、新增条目还没建成角色、且被改的文档之后没被替换时才能回滚。'}</p>}
            </div>
            <DialogFooter>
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
            </DialogFooter>
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}

/** The diff split per document ("--- name（现在）" / "+++ name（采用后）" open each one). */
function DocDiffs({ diff }: { diff: string[] }) {
  const files: { name: string; lines: string[] }[] = []
  for (let i = 0; i < diff.length; i++) {
    if (diff[i].startsWith('--- ') && diff[i + 1]?.startsWith('+++ ')) { files.push({ name: diff[i].slice(4).replace(/（现在）$/, ''), lines: [] }); i++ }
    else if (files.length) files[files.length - 1].lines.push(diff[i])
  }
  if (!files.length) return <p className="text-xs text-muted-foreground">世界观文档没有变化。</p>
  return (
    <div className="flex flex-col gap-2" data-testid="proposal-diff">
      <h4 className="text-sm font-medium">世界观文档的改动（采用后写入原文件）</h4>
      {files.map(f => (
        <section key={f.name} className="overflow-hidden rounded-md border" data-testid="proposal-diff-file">
          <header className="flex items-center gap-2 border-b bg-muted/50 px-2 py-1 text-xs">
            <FileDiffIcon className="size-3.5 text-muted-foreground" /><span className="truncate font-medium" title={f.name}>{f.name}</span>
            <span className="ml-auto shrink-0 tabular-nums"><span className="text-pass">+{f.lines.filter(l => l.startsWith('+')).length}</span> <span className="text-fail">−{f.lines.filter(l => l.startsWith('-')).length}</span></span>
          </header>
          <pre className="max-h-80 overflow-auto bg-muted/20 p-2 text-xs leading-5">
            {f.lines.map((l, i) => (
              <div key={i} className={cn('whitespace-pre-wrap break-all px-1', l.startsWith('+') && 'bg-pass/15 text-pass', l.startsWith('-') && 'bg-fail/15 text-fail',
                l.startsWith('@@') && 'text-muted-foreground')}>{l || ' '}</div>
            ))}
          </pre>
        </section>
      ))}
    </div>
  )
}

function ChangeList({ title, tone, empty, children }: { title: string; tone: 'add' | 'remove' | 'update'; empty: string; children: React.ReactNode[] }) {
  const cls = { add: 'border-pass/40', remove: 'border-fail/40', update: 'border-primary/40' }[tone]
  return (
    <section className={cn('rounded-md border p-2', cls)}>
      <h4 className="mb-1 text-sm font-medium">{title}</h4>
      {children.length ? <ul className="flex max-h-56 flex-col gap-1.5 overflow-y-auto text-sm">{children}</ul> : <p className="text-xs text-muted-foreground">{empty}</p>}
    </section>
  )
}

function History({ proposals, onOpen, m }: { proposals: RosterProposal[]; onOpen: (id: number) => void; m: ReturnType<typeof useRosterMutations> }) {
  return (
    <Collapsible>
      <CollapsibleTrigger className="flex items-center gap-1.5 text-sm text-muted-foreground hover:text-foreground">
        <HistoryIcon className="size-4" />修改记录 {proposals.length}<ChevronDownIcon className="size-3" />
      </CollapsibleTrigger>
      <CollapsibleContent>
        <ul className="mt-2 flex flex-col gap-1.5" data-testid="proposal-history">
          {proposals.map(p => (
            <li key={p.id} className="flex items-center gap-2 rounded-md border bg-card px-2.5 py-1.5 text-sm">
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
          : <p className="text-sm text-muted-foreground">还没有资产档案。先「分析世界观」或追加资产。</p>}
      </DialogContent>
    </Dialog>
  )
}

function Entry({ pid, e, templates, on, onPick, m, onRemove, onZoom }: {
  pid: string; e: RosterEntry; templates: Record<string, { label: string }>; on: boolean; onPick: (v: boolean) => void
  m: ReturnType<typeof useRosterMutations>; onRemove: () => void; onZoom: (src: string, title: string) => void
}) {
  const built = e.stage !== 'new'
  const st = STAGE[e.stage]
  const [name, setName] = useState(e.name)
  return (
    <li className="flex flex-col gap-2 rounded-lg border bg-card p-2" data-testid="roster-entry" data-stage={e.stage} data-category={e.category ?? ''}>
      {built ? <SheetPreview pid={pid} e={e} onZoom={onZoom} /> : (
        <div className="grid aspect-[3/2] place-items-center rounded-md bg-muted text-xs text-muted-foreground">还没建成资产，没有设计稿</div>
      )}
      <div className="flex items-center gap-2">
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
      <div className="flex flex-wrap items-center gap-1.5">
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
          <CollapsibleTrigger className="flex items-center gap-1 text-xs text-muted-foreground hover:text-foreground">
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
    <div className="flex flex-col gap-1.5">
      <div className={cn('relative aspect-[3/2] overflow-hidden rounded-md bg-stage', approved && 'ring-2 ring-pass/60')}>
        {current
          ? <button type="button" className="absolute inset-0 block cursor-zoom-in" onClick={() => onZoom(api.sheetImage(pid, current.id), `${e.name} · 设计稿 #${current.id}`)} aria-label={`放大 ${e.name} 设计稿`}>
              <img src={api.sheetImage(pid, current.id)} alt={`${e.name} 设计稿 #${current.id}`} loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
            </button>
          : <div className="grid size-full place-items-center text-xs text-white/60">{busy ? <Spinner className="text-white/70" /> : '还没有设计稿'}</div>}
        {approved && <Badge className="absolute left-1.5 top-1.5 bg-pass text-background">已定稿</Badge>}
        {busy > 0 && current && <span className="absolute right-1.5 top-1.5 flex items-center gap-1 rounded bg-black/60 px-1.5 py-0.5 text-[11px] text-white"><Spinner className="size-3" />生成中 {busy}</span>}
      </div>
      <div className="flex items-center gap-1.5">
        {done.length > 1 && (
          <div className="flex gap-1">
            {done.map(s => (
              <button key={s.id} type="button" onClick={() => setPickedId(s.id)} aria-label={`看设计稿 #${s.id}`}
                className={cn('h-9 w-14 overflow-hidden rounded border bg-stage', s.id === current?.id && 'ring-2 ring-primary', s.id === e.sheet_id && 'border-pass')}>
                <img src={api.sheetImage(pid, s.id)} alt="" loading="lazy" className="pixel size-full object-contain" />
              </button>
            ))}
          </div>
        )}
        <div className="ml-auto flex items-center gap-1">
          {current && !approved && (
            <Button size="sm" onClick={() => cm.approveSheet.mutate(current.id)} disabled={cm.approveSheet.isPending}><CheckIcon data-icon="inline-start" />定稿</Button>
          )}
          {current && (
            <Button size="sm" variant="ghost" className="text-fail" onClick={() => { cm.rejectSheet.mutate(current.id); setPickedId(null) }}
              title="淘汰这张设计稿（已定稿的也会被撤销）"><XIcon data-icon="inline-start" />淘汰</Button>
          )}
          <Button size="sm" variant="outline" onClick={() => cm.drawSheets.mutate(2)} disabled={cm.drawSheets.isPending || e.stage === 'draft'}
            title={e.stage === 'draft' ? '先去角色页确认文字设定' : '再抽 2 张设计稿，旧的保留'}>
            <DicesIcon data-icon="inline-start" />重抽
          </Button>
        </div>
      </div>
    </div>
  )
}
