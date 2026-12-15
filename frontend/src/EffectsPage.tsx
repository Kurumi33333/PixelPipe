// Effect workbench (handbook §481, §492), modelled on the character workbench. Three steps: ① 草稿 (describe an effect, draw N candidates,
// adopt one) ② 打磨 (the family-tree canvas: rework a node into new variants, or edit its code) ③ 入库 (the detail page: colours, seed,
// scale, then into the project). Left, a file tree; the detail is a second-level page opened on click, never a column.
import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { DownloadIcon, PlusIcon } from 'lucide-react'
import { EmptyState, ErrorState, InlineState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { LibraryBack, LibraryFilter, LibrarySearch } from '@/components/library-controls'
import { DownloadButton } from '@/components/download-button'
import { Textarea } from '@/components/ui/textarea'
import { Press } from '@/components/press'
import { Muted, row, stack } from '@/components/layout'
import { DrawControls, useDrawCount } from '@/components/draw-controls'
import { PurgeRejected } from '@/components/delete-rejected'
import { StepBar, type StepItem } from '@/components/step-bar'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ScrollHint } from '@/components/scroll-hint'
import { notify } from '@/lib/notify'
import { matchCommand } from '@/lib/command-search'
import { cn } from '@/lib/utils'
import { EffectsTree, type TreeFolder } from './EffectsTree'
import { EffectsCanvas, JobCard } from './EffectsCanvas'
import { CodeEditor, Detail, EffectFavorite } from './EffectDetail'
import { CATEGORY_ZH, EffectPreview, SheetPlayer, type Sprite } from './EffectsParts'
import { api, type FxEffect, type FxItem, type FxJob, type FxStatus } from './api'

type Detail = { fx: string; slug?: string }   // slug: the library clip, when opened from 已入库

export function EffectsPage({ pid }: { pid: string }) {
  const qc = useQueryClient()
  const cat = useQuery({ queryKey: ['fx-catalog'], queryFn: api.fxCatalog, staleTime: 60_000, refetchInterval: 60_000, retry: false })
  const lib = useQuery({ queryKey: ['fx-lib', pid], queryFn: () => api.fxLibrary(pid) })
  const custom = useQuery({ queryKey: ['fx-custom', pid], queryFn: () => api.fxCustom(pid) })
  const jobs = useQuery({ queryKey: ['fx-gen', pid], queryFn: () => api.fxGenJobs(pid), refetchInterval: q => q.state.data?.jobs.some(j => j.status === 'running') ? 3000 : false })
  const gridPosition = useRef({ top: 0 })
  const canvasPosition = useRef({ top: 0 })
  const [view, setView] = useState('all')
  const [kind, setKind] = useState<'all' | 'loop' | 'once'>('all')
  const [q, setQ] = useState('')
  const [focus, setFocus] = useState<string | null>(null)       // the effect on the canvas
  const [detail, setDetail] = useState<Detail | null>(null)     // the second-level page
  const [editing, setEditing] = useState(false)
  const [localRevs, setRevs] = useState<Record<string, number>>({})  // bumped when an own effect's code changes
  const [genText, setGenText] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [creating, setCreating] = useState(false)
  const [n, stepN] = useDrawCount('pixelpipe.fxDrawN', 2)

  const stock = useMemo(() => cat.data?.effects ?? [], [cat.data])
  const revision = cat.data?.revision ?? 0
  const revs = useMemo(() => ({ ...Object.fromEntries(stock.map(effect => [effect.id, revision])), ...localRevs }), [stock, revision, localRevs])
  const mine = useMemo(() => custom.data?.items ?? [], [custom.data])
  const live = useMemo(() => mine.filter(e => e.status !== 'rejected'), [mine])
  const rejected = mine.length - live.length
  const effects = useMemo(() => [...live, ...stock], [live, stock])
  const all = useMemo(() => [...mine, ...stock], [mine, stock])
  const byId = useMemo(() => new Map(all.map(e => [e.id, e])), [all])
  const favs = useMemo(() => new Set(lib.data?.favorites ?? []), [lib.data])
  const items = useMemo(() => lib.data?.items ?? [], [lib.data])
  const adoptedOf = useMemo(() => { const m = new Map<string, number>(); for (const it of items) m.set(it.effect, (m.get(it.effect) ?? 0) + 1); return m }, [items])
  const jobList = useMemo(() => jobs.data?.jobs ?? [], [jobs.data])

  const fits = (e: FxEffect | undefined, extra = '') => !!e && (kind === 'all' || (kind === 'loop') === e.loop)
    && matchCommand([e.id, e.name, e.desc, extra, ...e.tags].join(' '), q) > 0
  const shownFx = view === 'lib' ? [] : effects.filter(e => (view === 'all' || (view === 'fav' ? favs.has(e.id) : view === 'mine' ? !!e.custom : e.category === view)) && fits(e))
  const shownLib = view === 'lib' ? items.filter(it => fits(byId.get(it.effect), it.name)) : []
  const folders = useMemo<TreeFolder[]>(() => {
    const by = new Map<string, FxEffect[]>()
    for (const e of effects) by.set(e.category, [...(by.get(e.category) ?? []), e])
    const cats = (cat.data?.categories ?? []).filter(c => by.has(c.id)).map(c => ({ id: c.id, label: CATEGORY_ZH[c.id] ?? c.name, items: by.get(c.id) ?? [] }))
    return [{ id: 'mine', label: '自制', items: live }, ...cats]
  }, [effects, live, cat.data])

  // ---- data actions ----
  const setLib = (patch: Partial<NonNullable<typeof lib.data>>) => qc.setQueryData(['fx-lib', pid], (d: typeof lib.data) => d && { ...d, ...patch })
  const favoriteQueue = useRef(Promise.resolve())
  const toggleFav = (id: string, on: boolean) => {
    if (!lib.data) {
      notify.warn('请等收藏记录加载完成后再试')
      return
    }
    // Each response replaces the whole favorites list. Apply writes in click order.
    favoriteQueue.current = favoriteQueue.current.then(async () => {
      setLib({ favorites: (await api.fxFavorite(pid, id, on)).favorites })
    }).catch(e => { notify.fail('收藏更新失败', e) })
  }
  const seen = useRef<Map<string, FxJob['status']> | null>(null)
  useEffect(() => {
    const list = jobs.data?.jobs
    if (!list) return
    const prev = seen.current
    seen.current = new Map(list.map(j => [j.id, j.status]))
    if (!prev) return   // first load: only remember, never announce old jobs
    let done = 0
    for (const j of list) {
      if (prev.get(j.id) !== 'running' || j.status === 'running') continue
      if (j.status === 'done') done++
      else notify.fail('特效没生成出来', j.error ?? '')
    }
    if (done) { void qc.invalidateQueries({ queryKey: ['fx-custom', pid] }); notify.ok(`${done} 个特效生成好了`) }
  }, [jobs.data, qc, pid])
  const generate = async (text: string, base?: string, count = n): Promise<boolean> => {
    try {
      await api.fxGenerate(pid, text, base, count)
      await qc.invalidateQueries({ queryKey: ['fx-gen', pid] })
      notify.info(`开始生成 ${count} 个候选，每个约几分钟；可以继续看别的`)
      return true
    } catch (err) { notify.fail('没能开始生成', err); return false }
  }
  const dismiss = async (id: string) => {
    try { await api.fxGenDismiss(pid, id); await qc.invalidateQueries({ queryKey: ['fx-gen', pid] }) } catch (err) { notify.fail('没清掉', err) }
  }
  const setStatus = async (fx: FxEffect, status: FxStatus) => {
    if (!fx.slug) return
    try {
      await api.fxCustomSave(pid, fx.slug, { status })
      await qc.invalidateQueries({ queryKey: ['fx-custom', pid] })
      if (status === 'rejected' && focus === fx.id) setFocus(fx.base ?? null)
    } catch (err) { notify.fail('没改成', err) }
  }
  const purge = async () => {
    try { const r = await api.fxCustomPurge(pid); await qc.invalidateQueries({ queryKey: ['fx-custom', pid] }); notify.ok(`已清空 ${r.removed.length} 个淘汰的特效`) } catch (err) { notify.fail('没清掉', err) }
  }
  const createOwn = async (base?: string) => {
    try {
      const e = await api.fxCustomCreate(pid, base ? `${byId.get(base)?.name ?? '特效'} 副本` : '新特效', base)
      await qc.invalidateQueries({ queryKey: ['fx-custom', pid] })
      setView('mine'); setFocus(e.id); setDetail(null); setEditing(false)
      notify.ok(`已新建：${e.name}`)
    } catch (err) { notify.fail('没建成', err) }
  }
  const bump = (id: string) => setRevs(r => ({ ...r, [id]: (r[id] ?? 0) + 1 }))
  const refreshMine = () => void qc.invalidateQueries({ queryKey: ['fx-custom', pid] })

  // ---- navigation ----
  const toBrowse = (v?: string) => { setFocus(null); setDetail(null); setEditing(false); if (v) setView(v) }
  const toFocus = (id: string) => { setFocus(id); setDetail(null); setEditing(false) }
  const pickLeaf = (e: FxEffect) => {
    setDetail(null); setEditing(false); setFocus(e.id)
  }
  const step: 'draft' | 'polish' | 'library' = detail ? 'library' : focus ? 'polish' : 'draft'
  const adoptedCount = live.filter(e => e.status === 'adopted').length
  const steps: StepItem[] = [
    { key: 'draft', label: '草稿', state: live.length ? 'done' : 'now', hint: '描述，抽几个候选' },
    { key: 'polish', label: '打磨', state: adoptedCount ? 'done' : live.length ? 'now' : 'todo', hint: '在一个上继续改' },
    { key: 'library', label: '入库', state: items.length ? 'done' : adoptedCount ? 'now' : 'todo', hint: '配色、大小，进项目' },
  ]
  const onStep = (k: string) => {
    if (k === 'draft') { toBrowse(); return }
    if (k === 'polish') {
      const id = focus ?? live.find(e => e.status === 'adopted')?.id ?? [...live].sort((a, b) => (b.at ?? 0) - (a.at ?? 0))[0]?.id
      if (id) toFocus(id); else notify.info('先描述一个特效，抽出候选')
      return
    }
    const id = detail?.fx ?? focus ?? live.find(e => e.status === 'adopted')?.id
    if (id) { setDetail({ fx: id }); setEditing(false) } else notify.info('先有一个特效才能入库')
  }

  if (!cat.data && cat.isError) return <ErrorState title="特效库没打开" error={cat.error} onRetry={() => cat.refetch()} retrying={cat.isFetching} />
  if (!cat.data) return <LoadingState label="正在读取特效目录…" className="h-full" />

  const libSprite = (it: FxItem): Sprite => ({ url: api.fxLibraryImage(pid, it.clip, it.rev), cell: it.cell, fps: it.fps, frames: it.frames.length, loop: it.loop })
  const focused = focus ? byId.get(focus) : undefined
  const detailFx = detail ? byId.get(detail.fx) : undefined
  const detailItem = detail?.slug ? items.find(i => i.clip === detail.slug) : undefined
  const submit = async () => {
    if (submitting || !genText.trim()) return
    setSubmitting(true)
    try {
      if (await generate(genText, undefined)) { setGenText(''); setCreating(false); toBrowse('mine') }
    } finally { setSubmitting(false) }
  }

  const card = (key: string, name: string, view: ReactNode, on: () => void, marks: { fav?: boolean; adopted?: number; status?: string }) => (
    <div key={key} className="relative min-w-0">
      <Press onClick={on} data-testid="fx-card" data-fx-id={key} title={name} className={cn(stack('xs'), 'group w-full min-w-0')}>
        <div className="relative aspect-square w-full overflow-hidden rounded-md bg-muted/30 transition-colors group-hover:bg-accent">{view}</div>
        <span className={cn(row('xs', { align: 'center' }), 'min-h-8 px-0.5 text-xs', marks.fav !== undefined && 'pr-9')}>
          <span className="flex-1 truncate">{name}</span>
          {marks.status === 'adopted' && <span className="shrink-0 text-pass">已采用</span>}
          {!!marks.adopted && <span className="shrink-0 text-muted-foreground">已入库</span>}
        </span>
      </Press>
      {lib.data && marks.fav !== undefined && <div className="absolute bottom-0 right-0">
        <EffectFavorite name={name} fav={marks.fav} onFav={on => void toggleFav(key, on)} />
      </div>}
    </div>
  )

  const running = jobList.filter(j => j.status === 'running' || j.status === 'failed')
  // jobs whose base is the focus appear under it on the canvas; browsing shows every job in the grid
  const gridJobs = !focus && !detail && (view === 'all' || view === 'mine') ? running : []

  const bar = (
    <div className={row('md', { align: 'center', wrap: true })}>
      <StepBar items={steps} shown={step} onPick={onStep} />
      <span className="ml-auto" />
      <PurgeRejected count={rejected} step="" busy={false} onConfirm={() => void purge()} />
      <Button size="sm" variant="outline" onClick={() => setCreating(true)}><PlusIcon data-icon="inline-start" />新建特效</Button>
      {items.length > 0 && <DownloadButton size="sm" variant="outline" href={api.fxPackUrl(pid)}><DownloadIcon data-icon="inline-start" />下载特效包</DownloadButton>}
    </div>
  )

  let body: ReactNode
  if (detail && detailFx) {
    body = (
      <div className={cn(stack('sm'), 'min-h-0 min-w-0 flex-1')}>
        <div className={row('xs', { align: 'center' })}>
          <LibraryBack canvas={!!focus} onBack={() => { setDetail(null); setEditing(false) }} />
          <span className="truncate text-sm font-medium">{detailFx.name}</span>
        </div>
        <div className="min-h-0 flex-1">
          <Detail key={`${detail.fx}/${detail.slug ?? ''}`} pid={pid} fx={detailFx} rev={revs[detailFx.id] ?? 0} item={detailItem} palettes={cat.data.palettes} fav={favs.has(detailFx.id)}
            onFav={on => toggleFav(detailFx.id, on)}
            editing={editing} onEdit={() => setEditing(v => !v)}
            editor={detailFx.slug ? <CodeEditor key={detailFx.slug} pid={pid} slug={detailFx.slug} onClose={() => setEditing(false)} onSaved={() => { bump(detailFx.id); refreshMine() }} /> : undefined}
            onDerive={() => createOwn(detailFx.id)}
            onRenamed={refreshMine}
            onDeleted={() => { setDetail(null); setEditing(false); if (focus === detailFx.id) setFocus(detailFx.base ?? null); refreshMine() }}
            onAdopted={it => { void qc.invalidateQueries({ queryKey: ['fx-lib', pid] }); setDetail({ fx: it.effect, slug: it.clip }) }}
            onRemoved={() => { void qc.invalidateQueries({ queryKey: ['fx-lib', pid] }); setDetail(null) }} />
        </div>
      </div>
    )
  } else if (focused) {
    body = (
      <div className={cn(stack('sm'), 'min-h-0 flex-1')}>
        <div><LibraryBack onBack={() => toBrowse()} /></div>
        <ScrollHint position={canvasPosition} positionKey={focused.id} className="min-h-0 flex-1" innerClassName="pb-6" data-testid="fx-canvas">
          <EffectsCanvas focus={focused} all={all} jobs={running} revs={revs} onFocus={toFocus} onDetail={id => { setDetail({ fx: id }); setEditing(false) }}
            onStatus={(fx, s) => void setStatus(fx, s)} onGenerate={generate}
            onRetry={j => { void generate(j.request, j.base ?? undefined, 1); void dismiss(j.id) }} onDismiss={id => void dismiss(id)} />
        </ScrollHint>
      </div>
    )
  } else {
    const shown = view === 'lib' ? shownLib.length : shownFx.length
    body = (
      <div className={cn(stack('sm'), 'min-h-0 min-w-0 flex-1')}>
        <div className={row('xs', { align: 'center', wrap: true })}>
          <LibrarySearch label="搜索特效" placeholder="名称、描述或标签" value={q} onChange={setQ} />
          <LibraryFilter label="播放方式" options={[{ id: 'all', label: '全部' }, { id: 'loop', label: '循环' }, { id: 'once', label: '单次' }]} value={kind} onChange={setKind} />
          <Muted>显示 {shown} 个</Muted>
        </div>
        <div className="relative flex min-h-0 min-w-0 flex-1">
          {shown === 0 && gridJobs.length === 0
            ? <EmptyState title={q.trim() || kind !== 'all' ? '没有符合条件的特效'
                : view === 'lib' ? '暂无入库特效' : view === 'fav' ? '暂无收藏' : view === 'mine' ? '暂无自制特效' : '暂无特效'}
                action={q.trim() || kind !== 'all' ? <Button variant="outline" size="sm" onClick={() => { setQ(''); setKind('all') }}>清除筛选</Button> : undefined} />
            : (
              <ScrollHint position={gridPosition} positionKey={JSON.stringify([view, kind, q])} className="flex-1" innerClassName="pb-6" data-testid="fx-grid">
                <div className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] content-start gap-3">
                  {gridJobs.map(j => <JobCard key={j.id} job={j} className="aspect-square" onRetry={() => { void generate(j.request, j.base ?? undefined, 1); void dismiss(j.id) }} onDismiss={() => void dismiss(j.id)} />)}
                  {view === 'lib'
                    ? shownLib.map(it => card(`l-${it.clip}`, it.name, <SheetPlayer sprite={libSprite(it)} />, () => setDetail({ fx: it.effect, slug: it.clip }), {}))
                    : shownFx.map((e, i) => card(e.id, e.name, <EffectPreview fx={e} rev={revs[e.id] ?? 0} small eager={i < 4} />, () => toFocus(e.id), { fav: favs.has(e.id), adopted: adoptedOf.get(e.id), status: e.status }))}
                </div>
              </ScrollHint>
            )}
        </div>
      </div>
    )
  }

  return (
    <div className="-mb-6 -mr-6 grid h-[calc(100%+1.5rem)] min-h-0 gap-4 lg:grid-cols-[11rem_minmax(0,1fr)]">
      <ScrollHint innerClassName="pb-6">
        <EffectsTree smart={[{ id: 'all', label: '全部', count: effects.length }, { id: 'fav', label: '收藏', count: favs.size }, { id: 'lib', label: '已入库', count: items.length }]}
          folders={folders} view={view} picked={focus ?? undefined} onView={v => toBrowse(v)} onPick={pickLeaf} />
      </ScrollHint>
      <div className={cn(stack('sm'), 'min-h-0 min-w-0 pr-6')}>
        {bar}
        {lib.isError && <InlineState>收藏与入库记录加载失败
          <Button variant="outline" size="xs" disabled={lib.isFetching} onClick={() => lib.refetch()}>重试</Button>
        </InlineState>}
        {body}
      </div>
      <Dialog open={creating} onOpenChange={setCreating}>
        <DialogContent className="max-w-xl sm:max-w-xl" data-testid="fx-generate">
          <DialogHeader><DialogTitle>新建特效</DialogTitle></DialogHeader>
          <div className={stack('sm')}>
            <Textarea value={genText} disabled={submitting} onChange={e => setGenText(e.target.value)} rows={4} aria-label="想要的特效" autoFocus
              placeholder="描述想要的特效。比如：一团绿色毒雾在地面扩散，带上升的气泡，循环播放"
              onKeyDown={e => { if ((e.ctrlKey || e.metaKey) && e.key === 'Enter' && !e.nativeEvent.isComposing && genText.trim()) { e.preventDefault(); submit() } }} />
            <div className={row('xs', { align: 'center' })}>
              <Muted className="flex-1">每个候选调用一次 · 最高推理强度 · 自动归类（Ctrl+Enter）</Muted>
              <DrawControls n={n} step={stepN} unit="个" busy={submitting} disabled={!genText.trim()} onDraw={submit} />
            </div>
          </div>
        </DialogContent>
      </Dialog>
    </div>
  )
}
