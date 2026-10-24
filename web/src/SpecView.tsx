import { Link, useNavigate } from '@tanstack/react-router'
import { ChevronLeftIcon, ColumnsIcon, DicesIcon, FileInputIcon, FilmIcon, ImagesIcon, XIcon } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { DIR_LABEL, ENGINE_LABEL, type Candidate, type Engine } from './api'
import { CandidateCard } from './CandidateCard'
import { CompareDialog } from './Compare'
import { FlowVideoTab } from './FlowVideoTab'
import { OrderEditor } from './OrderEditor'
import { useCandidates, useCharacter, useCharacters, useGenerations, useSpec, useSpecMutations, useStatus } from './queries'
import { specRoute } from './router'
import { PageTitle, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** One spec: gacha controls, candidate wall, order editor (deep-linkable via ?edit=). */
export function SpecView({ pid, sid }: { pid: string; sid: number }) {
  const navigate = useNavigate()
  const { edit } = specRoute.useSearch()
  const { data: spec } = useSpec(pid, sid)
  const { data: chars = [] } = useCharacters(pid)
  const { data: gens = [] } = useGenerations(pid)
  const { data: status } = useStatus()
  const pending = gens.filter(g => g.spec_id === sid && (g.status === 'queued' || g.status === 'running'))
  const { data: cands } = useCandidates(pid, sid, pending.length > 0)
  const m = useSpecMutations(pid, sid)

  const [n, setN] = useState(() => {
    try { return Math.max(1, Math.min(16, +(localStorage.getItem('pp.drawN') ?? 4) || 4)) } catch { return 4 }
  })
  const changeN = (v: number) => {
    setN(v)
    try { localStorage.setItem('pp.drawN', String(v)) } catch { /* private mode */ }
  }
  const [engine, setEngine] = useState<Engine>(() => {
    try { return localStorage.getItem('pp.engine') === 'nanobanana' ? 'nanobanana' : 'codex' } catch { return 'codex' }
  })
  const changeEngine = (v: Engine) => {
    setEngine(v)
    try { localStorage.setItem('pp.engine', v) } catch { /* private mode */ }
  }
  // Wall filter by image backend, for side-by-side comparisons of the two engines.
  const [show, setShow] = useState<'all' | Engine>('all')
  const drawNow = () => m.draw.mutate({ n, engine })
  const [path, setPath] = useState('')
  const [hideRejected, setHideRejected] = useState(false)
  const [sel, setSel] = useState<number[]>([])
  const [comparing, setComparing] = useState(false)

  const importNow = () => {
    const submitted = path
    // Clear only if the user hasn't typed a new path while this import ran.
    m.importRaw.mutate(submitted, { onSuccess: () => setPath(p => (p === submitted ? '' : p)) })
  }

  const ms = spec?.clip_def?.ms ?? 120
  const ch = chars.find(c => c.id === spec?.character_id)
  const { data: chDetail } = useCharacter(pid, spec?.character_id ?? '')
  const clipLabel = chDetail?.clip_labels[spec?.clip ?? ''] ?? spec?.clip
  const engineOf = (c: Candidate): Engine => c.engine ?? 'codex'
  const count = (e: Engine) => (cands ?? []).filter(c => engineOf(c) === e).length
  const list = (cands ?? []).filter(c => (!hideRejected || c.status !== 'rejected') && (show === 'all' || engineOf(c) === show))
  const sorted = [...list].sort((a, b) => rank(a) - rank(b) || b.id - a.id)
  const toggle = (id: number, on: boolean) => setSel(s => (on ? [...s, id] : s.filter(x => x !== id)))
  const picked = sorted.filter(c => sel.includes(c.id))
  // Batch reject: one toast, one undo for the whole group.
  const rejectPicked = async () => {
    const ids = picked.filter(c => c.status !== 'rejected' && c.status !== 'approved').map(c => c.id)
    if (!ids.length) return
    await Promise.all(ids.map(cid => m.reject.mutateAsync({ cid, reasons: [], quiet: true })))
    setSel([])
    m.withUndo(`已淘汰 ${ids.length} 张`, () => ids.forEach(cid => m.unreject.mutate(cid)))
  }
  const failing = sorted.filter(c => c.status === 'pending' && c.report?.overall === 'fail').map(c => c.id)
  const editing = cands?.find(c => c.id === edit) ?? null
  // Candidates the animation editor can step through, in wall order.
  const editable = sorted.filter(c => c.report && c.status !== 'error')
  const editIdx = editable.findIndex(c => c.id === editing?.id)
  const setEdit = (cid?: number) => navigate({ to: '/p/$pid/spec/$sid', params: { pid, sid: String(sid) }, search: { edit: cid } })

  return (
    <div className={stack('lg')}>
      <div className={cn(row('lg', { align: 'end', wrap: true }), 'justify-between')}>
        <div>
          {spec && (
            <Link to="/p/$pid/c/$cid" params={{ pid, cid: spec.character_id }} className={cn(row('xs', { align: 'center' }), 'mb-1 w-fit text-xs text-muted-foreground hover:text-foreground')}>
              <ChevronLeftIcon className="size-3.5" />返回 {ch?.name ?? spec.character_id} 的资产矩阵
            </Link>
          )}
          <PageTitle>
            {ch?.name ?? spec?.character_id} · {clipLabel} · {DIR_LABEL[spec?.direction ?? ''] ?? spec?.direction}
          </PageTitle>
          <p className={cn(row('sm', { align: 'center' }), 'text-xs text-muted-foreground')}>
            {spec?.clip_def?.frames} 帧 · 每帧 {ms}ms · {spec?.clip_def?.loop ? '循环' : '不循环'} · 候选 {cands?.length ?? 0}
            {spec?.status === 'approved' && <Badge variant="secondary" className="bg-pass/15 text-pass">已有采用的资产</Badge>}
            {pending.length > 0 && <span className={cn(row('xs', { align: 'center' }), 'text-primary')}><Spinner />生成中 {pending.length} 张（队列 {status?.queue ?? 0}）</span>}
          </p>
        </div>
      </div>

      <Tabs defaultValue="draw">
        <TabsList>
          <TabsTrigger value="draw"><DicesIcon data-icon="inline-start" />抽卡</TabsTrigger>
          <TabsTrigger value="import"><FileInputIcon data-icon="inline-start" />导入已有的图</TabsTrigger>
          <TabsTrigger value="flow"><FilmIcon data-icon="inline-start" />Flow 视频</TabsTrigger>
          <TabsTrigger value="prompt">Prompt</TabsTrigger>
        </TabsList>
        <TabsContent value="draw">
          <div className={row('sm', { align: 'end', wrap: true })}>
            <Field className="w-auto">
              <FieldLabel>生图引擎</FieldLabel>
              <ToggleGroup variant="outline" size="sm" value={[engine]} onValueChange={v => v[0] && changeEngine(v[0] as Engine)} aria-label="生图引擎" data-testid="engine-pick">
                <ToggleGroupItem value="codex">Codex</ToggleGroupItem>
                <ToggleGroupItem value="nanobanana" disabled={status?.nanobanana?.available === false}>Nano Banana</ToggleGroupItem>
              </ToggleGroup>
            </Field>
            <Field className="w-24">
              <FieldLabel htmlFor="draw-n">抽几张</FieldLabel>
              <Input id="draw-n" type="number" min={1} max={16} value={n} onChange={e => changeN(Math.max(1, Math.min(16, +e.target.value || 1)))}
                onKeyDown={e => { if (e.key === 'Enter' && !m.draw.isPending) drawNow() }} />
            </Field>
            <Button onClick={drawNow} disabled={m.draw.isPending}>
              {m.draw.isPending ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}抽卡（消耗额度）
            </Button>
            <span className="pb-2 text-xs text-muted-foreground">
              {engine === 'nanobanana' ? '每张约 2–3 分钟，用 Antigravity 订阅额度' : '每张约 1 分钟，用 Codex 额度'}，所有项目共用一个队列
            </span>
          </div>
        </TabsContent>
        <TabsContent value="import">
          <div className={row('sm', { align: 'end' })}>
            <Field className="w-[480px]">
              <FieldLabel htmlFor="import-path">本机图片路径（不消耗额度）</FieldLabel>
              <Input id="import-path" placeholder="D:\...\raw.png" value={path} onChange={e => setPath(e.target.value)}
                onKeyDown={e => { if (e.key === 'Enter' && path && !m.importRaw.isPending) importNow() }} />
            </Field>
            <Button variant="secondary" disabled={!path || m.importRaw.isPending} onClick={importNow}>
              {m.importRaw.isPending && <Spinner data-icon="inline-start" />}导入
            </Button>
          </div>
        </TabsContent>
        <TabsContent value="flow">
          <FlowVideoTab pid={pid} sid={sid} />
        </TabsContent>
        <TabsContent value="prompt">
          <pre className="max-h-72 overflow-auto rounded-md bg-card p-3 text-xs whitespace-pre-wrap text-muted-foreground">{spec?.prompt}</pre>
        </TabsContent>
      </Tabs>

      <div className={row('lg', { align: 'center', wrap: true })}>
        <ToggleGroup variant="outline" size="sm" value={[show]} onValueChange={v => v[0] && setShow(v[0] as 'all' | Engine)} aria-label="按引擎筛选" data-testid="engine-filter">
          <ToggleGroupItem value="all">全部 {cands?.length ?? 0}</ToggleGroupItem>
          {(['codex', 'nanobanana'] as Engine[]).map(e => <ToggleGroupItem key={e} value={e}>{ENGINE_LABEL[e]} {count(e)}</ToggleGroupItem>)}
        </ToggleGroup>
        <div className={row('sm', { align: 'center' })}>
        <Checkbox id="hide-rejected" checked={hideRejected} onCheckedChange={v => setHideRejected(v === true)} />
        <Label htmlFor="hide-rejected" className="text-xs text-muted-foreground">隐藏已淘汰</Label>
        </div>
      </div>

      <div className={cn(row('sm', { align: 'center', wrap: true }), 'text-sm')} data-testid="batch-bar">
        {picked.length > 0 ? (
          <>
            <span className="text-muted-foreground">已选 {picked.length} 张</span>
            <Button size="sm" variant="secondary" disabled={picked.length < 2} onClick={() => setComparing(true)}><ColumnsIcon data-icon="inline-start" />并排对比</Button>
            <Button size="sm" variant="ghost" className="text-fail" onClick={rejectPicked}><XIcon data-icon="inline-start" />批量淘汰</Button>
            <Button size="sm" variant="ghost" onClick={() => setSel([])}>取消选择</Button>
          </>
        ) : failing.length > 0 ? (
          <Button size="sm" variant="ghost" onClick={() => setSel(failing)}>选中全部「不通过」（{failing.length}）</Button>
        ) : null}
      </div>

      {!cands && <div className={row('lg')}>{[0, 1, 2].map(i => <Skeleton key={i} className="h-[420px] w-[260px]" />)}</div>}
      {cands && sorted.length === 0 && pending.length === 0 && (
        <Empty className="border">
          <EmptyHeader>
            <EmptyMedia variant="icon"><ImagesIcon /></EmptyMedia>
            <EmptyTitle>还没有候选</EmptyTitle>
            <EmptyDescription>点"抽卡"，或者导入一张已有的图。</EmptyDescription>
          </EmptyHeader>
        </Empty>
      )}

      <motion.div layout className={row('lg', { wrap: true })}>
        <AnimatePresence mode="popLayout">
          {pending.map(g => (
            <motion.div key={`g${g.id}`} layout initial={{ opacity: 0, scale: 0.96 }} animate={{ opacity: 1, scale: 1 }} exit={{ opacity: 0, scale: 0.96 }}>
              <Skeleton className="grid h-[420px] w-[260px] place-items-center text-xs text-muted-foreground">
                <span className={row('sm', { align: 'center' })}><Spinner />生成 #{g.id} · {ENGINE_LABEL[g.engine ?? 'codex']} · {g.status === 'running' ? '进行中' : '排队中'}</span>
              </Skeleton>
            </motion.div>
          ))}
          {sorted.map(c => (
            <motion.div key={c.id} layout initial={{ opacity: 0, y: 8 }} animate={{ opacity: 1, y: 0 }} exit={{ opacity: 0, scale: 0.95 }}
              transition={{ type: 'spring', stiffness: 420, damping: 34 }}>
              <CandidateCard pid={pid} cand={c} ms={ms} tags={status?.reject_tags ?? []} mutations={m} onEdit={() => setEdit(c.id)} selected={sel.includes(c.id)} onSelect={on => toggle(c.id, on)} />
            </motion.div>
          ))}
        </AnimatePresence>
      </motion.div>

      {comparing && (
        <CompareDialog pid={pid} cands={picked} ms={ms} open onOpenChange={o => !o && setComparing(false)}
          onApprove={cid => { setSel([]); m.approve.mutate(cid) }} />
      )}

      {editing && (
        <OrderEditor key={editing.id} pid={pid} cand={editing} ms={ms} open onOpenChange={o => !o && setEdit(undefined)}
          nav={{ label: `${editIdx + 1} / ${editable.length}`, onPrev: editIdx > 0 ? () => setEdit(editable[editIdx - 1].id) : undefined, onNext: editIdx < editable.length - 1 ? () => setEdit(editable[editIdx + 1].id) : undefined }}
          onSave={(p, then) => m.setOrder.mutate({ cid: editing.id, ...p }, {
            onSuccess: () => setEdit(then === 'next' && editIdx < editable.length - 1 ? editable[editIdx + 1].id : undefined),
          })}
          saving={m.setOrder.isPending} />
      )}
    </div>
  )
}

/** Wall order: approved first, then pass / warn / fail pending, errors, rejected last. */
function rank(c: Candidate) {
  if (c.status === 'approved') return 0
  if (c.status === 'rejected') return 9
  if (c.status === 'error') return 8
  return { pass: 1, warn: 2, fail: 3, skip: 4 }[c.report?.overall ?? 'skip'] ?? 5
}
