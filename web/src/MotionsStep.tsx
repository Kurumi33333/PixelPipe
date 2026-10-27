// The motions step (handbook §59.61), same bones as the design step: a rail of clips on the left (each with four dots, one per
// direction), and the page is the picked clip — its four directions as big tiles (the picked one has the white border), and under
// them the candidates of the picked direction as big looping tiles with their actions on the corners. Drawing is the floating
// "抽 N 张" over the bottom-right corner; an adopted motion picks the next unfinished cell by itself.
import { Link } from '@tanstack/react-router'
import { CheckIcon, DicesIcon, ListOrderedIcon, RotateCwIcon, XIcon } from 'lucide-react'
import { Fragment, useEffect, useMemo, useState, type ReactNode } from 'react'
import { DrawProgress } from '@/components/draw-progress'
import { DrawControls, useDrawCount } from '@/components/draw-controls'
import { Muted, row, stack } from '@/components/layout'
import { Branchable, EditBranches, branchFrom, useBranching } from '@/components/branching'
import { EditPanel, EditToggle } from '@/components/edit-change'
import { Links } from '@/components/links'
import { OriginButton } from '@/components/origin-button'
import { CHIP, Ring } from '@/components/tile'
import { DeleteOne, PurgeRejected } from '@/components/delete-rejected'
import { Workspace } from '@/components/workspace'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { CELL_LABEL, DIR_SHORT, ENGINE_LABEL, GATE_LABEL, type Candidate, type Cell, type CellStatus, type CharacterDetail, type Verdict, api } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { PixelPlayer, frameBust, useFrames, useFramesById } from './pixel'
import { currentEngine, useBulkDraw, useCandidates, useGenerations, useSpec, useSpecMutations, useDeleteRejected, useStatus } from './queries'
import { rank } from './SpecView'
import { useNavigate } from '@tanstack/react-router'

const DIR_ORDER = ['s', 'w', 'e', 'n']
// the game-camera views are named 3/4 (正面3/4) so they are never taken for the flat four views (正面)
const dirLabel = (d: string, threeQuarter: boolean) => DIR_SHORT[d] + (threeQuarter ? '3/4' : '')
const STAGE_TILE = 'relative grid aspect-square w-full place-items-center overflow-hidden rounded-lg bg-stage'

const DOT: Record<CellStatus, string> = {
  empty: 'bg-muted-foreground/30', drawing: 'bg-primary animate-pulse', review: 'bg-warn', rework: 'bg-fail', approved: 'bg-pass',
}

/** The motions, and (scope 'gview') the game-camera views: both are a wall of pictures drawn from what the step before adopted, so they
 *  are one page. */
export function MotionsStep({ pid, ch, scope = 'motions' }: { pid: string; ch: CharacterDetail; scope?: 'motions' | 'gview' }) {
  const gv = scope === 'gview'
  const motions = useMemo(() => ch.cells.filter(c => gv ? c.clip === 'gview' : c.clip !== 'view' && c.clip !== 'gview'), [ch.cells, gv])
  const clips = useMemo(() => [...new Set(motions.map(c => c.clip))], [motions])
  const dirs = useMemo(() => DIR_ORDER.filter(d => motions.some(c => c.direction === d)), [motions])
  const firstOpen = (list: Cell[]) => list.find(c => c.status !== 'approved' && c.ready) ?? list.find(c => c.status !== 'approved')
  const [picked, setPicked] = useState<number | null>(null)
  const cell = motions.find(c => c.spec_id === picked) ?? firstOpen(motions) ?? motions[0] ?? null
  const clip = cell?.clip ?? clips[0]
  const row4 = motions.filter(c => c.clip === clip)

  const bulk = useBulkDraw(pid)
  const del = useDeleteRejected(pid, ch.id)
  const rejectedCount = motions.reduce((n, c) => n + c.rejected, 0)
  const purge = <PurgeRejected count={rejectedCount} step={gv ? '游戏视角' : '动作'} busy={del.purge.isPending} onConfirm={() => del.purge.mutate(gv ? 'gview' : 'motions')} />
  const [n, step] = useDrawCount('pixelpipe.cellDrawN')
  const engine = currentEngine()
  const { data: status } = useStatus()
  // what a bulk draw fills: cells that can be drawn now (their reference exists), have nothing adopted and nothing in flight
  const open = (list: Cell[]) => list.filter(c => c.ready && c.status !== 'approved' && c.pending_draws === 0).map(c => c.spec_id)
  const run = (list: Cell[]) => { const specs = open(list); if (specs.length) bulk.mutate({ specs, n }) }

  const afterAdopted = (from: Cell) => {
    const i = motions.findIndex(c => c.spec_id === from.spec_id)
    const next = firstOpen([...motions.slice(i + 1), ...motions.slice(0, i)])
    if (next) setPicked(next.spec_id)
  }

  const rail = (
    <div className={cn(stack('xs'), 'min-h-0 w-44 shrink-0 border-r pr-3')} data-testid="motion-rail">
      <div className={row('xs', { align: 'center' })}>
        <Muted size="sm" className="flex-1">{gv ? '游戏视角' : '动作'}</Muted>
        {purge}
        <Button size="icon-sm" variant="ghost" aria-label="抽全部可抽的格子" title={`抽全部可抽的格子（${open(motions).length} 格 × ${n} 张）`}
          disabled={!open(motions).length || bulk.isPending} onClick={() => run(motions)}><DicesIcon /></Button>
      </div>
      <div className={cn(stack('xs'), 'min-h-0 flex-1 overflow-y-auto pb-8 pt-1')}>
        {clips.map(k => {
          const cells = motions.filter(c => c.clip === k)
          const done = cells.filter(c => c.status === 'approved').length
          return (
            <button key={k} type="button" onClick={() => setPicked(firstOpen(cells)?.spec_id ?? cells[0].spec_id)} aria-pressed={k === clip}
              aria-label={`${ch.clip_labels[k] ?? k}：${done}/${cells.length}`}
              className={cn(stack('xs'), 'relative shrink-0 rounded-md px-2.5 py-2 text-left text-sm hover:bg-accent', k === clip && 'bg-accent')}>
              <span className={cn(row('xs', { align: 'center' }), 'justify-between')}>
                <span className={cn(k !== clip && 'text-muted-foreground')}>{ch.clip_labels[k] ?? k}</span>
                <span className="text-[11px] tabular-nums text-muted-foreground">{done}/{cells.length}</span>
              </span>
              <span className={row('xs')}>
                {DIR_ORDER.map(d => { const c = cells.find(x => x.direction === d); return c ? <span key={d} title={`${DIR_SHORT[d]}：${CELL_LABEL[c.status]}`} className={cn('size-1.5 rounded-full', DOT[c.status])} /> : null })}
              </span>
              <Ring className={k === clip ? 'ring-white' : 'ring-transparent'} />
            </button>
          )
        })}
      </div>
    </div>
  )

  // the game-camera views are four pictures like the four views: the rail holds the four directions (as the views step's rail holds the adopted four)
  const dirRail = (
    <div className={cn(stack('xs'), 'min-h-0 w-36 shrink-0 border-r pr-3')} data-testid="gview-rail">
      <div className={row('xs', { align: 'center' })}>
        <Muted size="sm" className="flex-1">游戏视角</Muted>
        <Muted className="tabular-nums">{motions.filter(c => c.status === 'approved').length}/{motions.length}</Muted>
        {purge}
        <Button size="icon-sm" variant="ghost" aria-label="四个方向都抽" title={`四个方向都抽（${open(motions).length} 格 × ${n} 张）`}
          disabled={!open(motions).length || bulk.isPending} onClick={() => run(motions)}><DicesIcon /></Button>
      </div>
      <div className={cn(stack('sm'), 'min-h-0 flex-1 overflow-y-auto pb-8 pt-1')}>
        {dirs.map(d => { const c = row4.find(x => x.direction === d); return c ? <DirTile key={d} pid={pid} cell={c} active={cell != null && c.spec_id === cell.spec_id} onPick={() => setPicked(c.spec_id)} /> : null })}
      </div>
    </div>
  )

  const why = cell && !cell.ready
    ? (gv ? `先采用「${DIR_SHORT[cell.direction]}」那一面的平面四面，游戏视角以它为底重画。` : `先采用「${dirLabel(cell.direction, ch.cells.some(c => c.clip === 'gview'))}」那一面，这个方向的动作以它为参考。`) : null
  const controls = cell && (
    <DrawControls n={n} step={step} unit="张" disabled={!cell.ready} hint={`${ENGINE_LABEL[engine]} · 队列 ${status?.queue ?? 0}`}
      onDraw={() => bulk.mutate({ specs: [cell.spec_id], n })} busy={bulk.isPending} />
  )

  return (
    <Workspace rail={gv ? dirRail : rail} floating={controls} data-testid="motions-step">
      {cell && (
        <Links className="grid grid-cols-[11rem_minmax(0,1fr)] items-start gap-x-16" data-testid="motions-family">
          <MotionRefs pid={pid} ch={ch} cell={cell} />
          <div className={cn(stack('lg'), 'min-w-0')}>
          {!gv && (
            <section className={stack('sm')} aria-label={`${ch.clip_labels[clip] ?? clip}的四个方向`}>
              <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
                <h2 className="text-sm font-medium" data-testid="active-cell">{ch.clip_labels[clip] ?? clip}</h2>
                <Button size="sm" variant="ghost" disabled={!open(row4).length || bulk.isPending} onClick={() => run(row4)}>
                  <DicesIcon data-icon="inline-start" />这个动作的四个方向都抽（{open(row4).length} 格 × {n} 张）
                </Button>
              </div>
              <div className="grid grid-cols-[repeat(auto-fit,minmax(7.5rem,1fr))] gap-4">
                {dirs.map(d => { const c = row4.find(x => x.direction === d); return c ? <DirTile key={d} pid={pid} cell={c} active={c.spec_id === cell.spec_id} onPick={() => setPicked(c.spec_id)} /> : null })}
              </div>
            </section>
          )}
          <Wall key={cell.spec_id} pid={pid} cell={cell} title={`${ch.clip_labels[clip] ?? clip} · ${dirLabel(cell.direction, gv)}`} why={why} onAdopted={() => afterAdopted(cell)} onDelete={id => del.one.mutate(id)} deleting={del.one.isPending} />
          </div>
        </Links>
      )}
    </Workspace>
  )
}

/** What every draw of the picked cell is given: the adopted view of its direction and the pose guide (the frame sequence), pinned top-left
 *  and joined by curves to the candidates drawn from them (as the design sheet is in the views step). */
function MotionRefs({ pid, ch, cell }: { pid: string; ch: CharacterDetail; cell: Cell }) {
  const { data: spec } = useSpec(pid, cell.spec_id)
  // a motion is drawn from the game-camera view when the character has them, the game-camera view from the flat one
  const refClip = cell.clip === 'gview' ? 'view' : ch.cells.some(c => c.clip === 'gview') ? 'gview' : 'view'
  const view = ch.cells.find(c => c.clip === refClip && c.direction === cell.direction)
  const vc = view?.status === 'approved' ? view.show_candidate : null
  const frames = useFramesById(pid, vc?.id ?? null, 1)
  const n = spec?.clip_def?.frames ?? 0
  const ms = spec?.clip_def?.ms ?? 120
  const guideSrc = spec?.clip_def?.pose_guide ? api.poseGuideImage(pid, cell.spec_id) : null
  const guideFrames = useSheetFrames(guideSrc, n)
  const [open, setOpen] = useState<'view' | 'guide' | null>(null)
  const dir = DIR_SHORT[cell.direction]
  const refDir = dirLabel(cell.direction, refClip === 'gview')   // the picture every draw starts from: flat (正面) or game camera (正面3/4)
  const clickable = 'cursor-zoom-in focus-visible:outline-2 focus-visible:outline-ring'
  return (
    <div className={cn(stack('sm'), 'sticky top-0')} data-testid="motion-refs">
      <button type="button" data-from="mref" disabled={!vc} onClick={() => setOpen('view')} aria-label={`放大采用的${refDir}`} className={cn(STAGE_TILE, vc && clickable)}>
        {vc && frames.length
          ? <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={3} className="absolute inset-0 size-full object-contain p-1.5" />
          : <span className="px-2 text-center text-xs text-white/40">还没采用{refDir}</span>}
        <Ring className={vc ? 'ring-pass/60' : 'ring-transparent'} />
        <span className={cn(CHIP, 'left-2 top-2 px-2 text-xs')}>采用的{refDir}</span>
      </button>
      {guideSrc && (
        <>
          <button type="button" data-from="mref" onClick={() => setOpen('guide')} aria-label={`放大${dir}的引导图`} className={cn(STAGE_TILE, clickable)}>
            {guideFrames.length
              ? <PixelPlayer frames={guideFrames} order={guideFrames.map((_, i) => i + 1)} ms={ms} zoom={2} className="absolute inset-0 size-full object-contain p-1.5" />
              : <Spinner />}
            <Ring className="ring-foreground/30" />
            <span className={cn(CHIP, 'left-2 top-2 px-2 text-xs')}>引导图 · {n} 帧</span>
          </button>
          <button type="button" onClick={() => setOpen('guide')} aria-label={`放大${dir}的引导图序列`} className={cn('relative aspect-[3/2] overflow-hidden rounded-lg bg-stage', clickable)}>
            <img src={guideSrc} alt={`${dir}的引导图序列`} loading="lazy" className="pixel size-full object-contain" />
            <Ring className="ring-foreground/30" />
            <span className={cn(CHIP, 'left-2 top-2 px-2 text-xs')}>序列</span>
          </button>
        </>
      )}
      <Muted>{cell.clip === 'gview' ? '每次抽图都以这一面的平面图为底，按游戏相机重画。点开可放大。' : '每次抽图都以这两样为参考：这一面的样子，和逐帧的姿势顺序（左到右、上到下）。点开可放大。'}</Muted>
      <Dialog open={open != null} onOpenChange={o => { if (!o) setOpen(null) }}>
        <DialogContent className="max-w-4xl sm:max-w-4xl">
          <DialogHeader><DialogTitle>{open === 'view' ? `采用的${dir}${refClip === 'gview' ? ' · 游戏视角' : ''}` : `${dir}的引导图`}</DialogTitle></DialogHeader>
          {open === 'view' && vc && frames.length > 0 && <div className="relative aspect-square max-h-[75vh] w-full overflow-hidden rounded-md bg-stage"><PixelPlayer frames={frames} order={[1]} ms={1000} zoom={4} className="absolute inset-0 size-full object-contain p-4" /></div>}
          {open === 'guide' && guideSrc && (
            <div className={stack('sm')}>
              <div className="relative aspect-[3/2] max-h-[40vh] w-full overflow-hidden rounded-md bg-stage">
                {guideFrames.length > 0 && <PixelPlayer frames={guideFrames} order={guideFrames.map((_, i) => i + 1)} ms={ms} zoom={4} className="absolute inset-0 size-full object-contain p-2" />}
              </div>
              <img src={guideSrc} alt={`${dir}的引导图序列`} className="pixel max-h-[40vh] w-full rounded-md bg-stage object-contain" />
              <Muted>上：循环播放（每帧 {ms} ms）· 下：逐帧序列，左到右、上到下</Muted>
            </div>
          )}
        </DialogContent>
      </Dialog>
    </div>
  )
}

/** A frame-sheet image (the pose guide) cut into its n cells, so it can be played like a gif. Layout rule = Project.sheet_layout. */
function useSheetFrames(src: string | null, n: number) {
  const [cells, setCells] = useState<HTMLCanvasElement[]>([])
  useEffect(() => {
    if (!src || !n) { setCells([]); return }
    let alive = true
    const im = new Image()
    im.onload = () => {
      const rows = n === 8 ? 2 : n <= 3 ? 1 : 2
      const cols = Math.ceil(n / rows)
      const w = Math.floor(im.naturalWidth / cols), h = Math.floor(im.naturalHeight / rows)
      const out = Array.from({ length: n }, (_, i) => {
        const c = document.createElement('canvas')
        c.width = w; c.height = h
        c.getContext('2d')?.drawImage(im, (i % cols) * w, Math.floor(i / cols) * h, w, h, 0, 0, w, h)
        return c
      })
      if (alive) setCells(out)
    }
    im.onerror = () => alive && setCells([])
    im.src = src
    return () => { alive = false }
  }, [src, n])
  return cells
}

/** One direction of the picked clip: what is adopted there (or why not yet) — and the thing you click to work on it. */
function DirTile({ pid, cell, active, onPick }: { pid: string; cell: Cell; active: boolean; onPick: () => void }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0)
  const waiting = cell.status === 'empty' && !cell.ready
  return (
    <button type="button" onClick={onPick} aria-pressed={active} aria-label={`${dirLabel(cell.direction, cell.clip === 'gview')}：${CELL_LABEL[cell.status]}`}
      data-testid="matrix-cell" data-status={cell.status}
      className={cn(STAGE_TILE, 'cursor-pointer', cell.status === 'empty' && 'border-2 border-dashed border-foreground/30')}>
      {sc?.play_order && frames.length
        ? <PixelPlayer frames={frames} order={sc.play_order} ms={140} zoom={3} className="absolute inset-0 size-full object-contain p-1.5" />
        : cell.status === 'drawing' ? <Spinner className="text-white/70" />
          : <span className="px-2 text-center text-xs text-white/40">{waiting ? '先采用该方向的面' : '还没有'}</span>}
      <Ring className={active ? 'ring-white' : cell.status === 'approved' ? 'ring-pass/60' : 'ring-transparent'} />
      <span className={cn(CHIP, 'left-2 top-2 px-2 text-xs')}>{dirLabel(cell.direction, cell.clip === 'gview')}</span>
      <span className={cn(CHIP, 'bottom-2 left-2 px-2 text-xs', cell.status === 'approved' && 'text-pass', cell.status === 'review' && 'text-warn')}>
        {CELL_LABEL[cell.status]}{cell.status === 'review' && ` ${cell.to_review}`}{cell.status === 'drawing' && cell.pending_draws ? ` ${cell.pending_draws}` : ''}
      </span>
      {cell.is_anchor && <span className={cn(CHIP, 'bottom-2 right-2 px-2 text-xs')} title="锚点：其他片段以它为准保持同一人">锚点</span>}
    </button>
  )
}

/** The candidates of the picked cell, best first, as big looping tiles. */
function Wall({ pid, cell, title, why, onAdopted, onDelete, deleting }: { pid: string; cell: Cell; title: string; why: string | null; onAdopted: () => void; onDelete: (cid: number) => void; deleting: boolean }) {
  const navigate = useNavigate()
  const { data: gens = [] } = useGenerations(pid)
  const pending = gens.filter(g => g.spec_id === cell.spec_id && (g.status === 'queued' || g.status === 'running'))
  const { data: cands } = useCandidates(pid, cell.spec_id, pending.length > 0)
  const { data: spec } = useSpec(pid, cell.spec_id)
  const { data: status } = useStatus()
  const m = useSpecMutations(pid, cell.spec_id, { onAdopted })
  const br = useBranching()   // which candidate's branch panel is open
  const sorted = [...(cands ?? [])].sort((a, b) => rank(a) - rank(b) || b.id - a.id)
  // a candidate drawn as one change to another hangs under that one (shared with the other steps: components/branching.tsx)
  const ids = new Set(sorted.map(c => c.id))
  const parentOf = (c: Candidate) => c.origin?.edit_of ?? null
  const roots = sorted.filter(c => !ids.has(parentOf(c) ?? -1))
  const tileOf = (c: Candidate) => (
    <CandidateTile key={c.id} pid={pid} cand={c} still={cell.clip === 'gview'} onDelete={() => onDelete(c.id)} deleting={deleting} editing={br.isOpen(c.id)} onToggleEdit={() => br.toggle(c.id)} ms={spec?.clip_def?.ms ?? 120} tags={status?.reject_tags ?? []} m={m}
      onEdit={() => navigate({ to: '/p/$pid/spec/$sid', params: { pid, sid: String(cell.spec_id) }, search: { edit: c.id } })} />
  )
  const branchOf = (c: Candidate, cls?: string): ReactNode => (
    <EditBranches className={cls}
      queued={pending.filter(g => g.edit_of === c.id).map(g => ({ key: g.id, source: c.id }))}
      made={sorted.filter(x => parentOf(x) === c.id).map(x => ({ key: x.id, source: c.id, node: tileOf(x), below: branchOf(x) }))} />
  )
  return (
    <section className={stack('sm')} aria-label={`${title}的候选`} data-testid="cell-candidates">
      <div data-to="mref" className={row('sm', { align: 'baseline' })}>
        <h2 className="text-sm font-medium">候选</h2>
        <Muted>{title}</Muted>
        {cell.clip !== 'gview' && <Link to="/p/$pid/spec/$sid" params={{ pid, sid: String(cell.spec_id) }} className="text-xs text-muted-foreground hover:text-foreground">完整候选墙</Link>}
      </div>
      {why && <Muted size="sm">{why}</Muted>}
      {cands && !sorted.length && !pending.length && !why && <Muted size="sm">还没有候选。点右下角「抽」。</Muted>}
      <Links className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,16rem),1fr))] gap-4">
        {pending.filter(g => g.edit_of == null).map(g => (
          <div key={g.id} className="relative grid aspect-square place-items-center rounded-lg border-2 border-dashed border-foreground/40 bg-stage text-white/70">
            <DrawProgress status={g.status} progress={g.progress} label={`#${g.id} · `} />
          </div>
        ))}
        {roots.map(c => (
          <Fragment key={c.id}>
            {tileOf(c)}
            {branchOf(c, 'col-span-full')}
          </Fragment>
        ))}
      </Links>
    </section>
  )
}

/** One candidate: the looping picture is the tile, its actions sit on the four corners (id / origin, reject, frame order, adopt). */
function CandidateTile({ pid, cand, still, onDelete, deleting, ms, tags, m, onEdit, editing, onToggleEdit }: {
  pid: string; cand: Candidate; still: boolean; onDelete: () => void; deleting: boolean; editing: boolean; onToggleEdit: () => void; ms: number; tags: string[]; m: ReturnType<typeof useSpecMutations>; onEdit: () => void
}) {
  const frames = useFrames(pid, cand, frameBust(cand))
  const [rejecting, setRejecting] = useState(false)
  const [reasons, setReasons] = useState<string[]>([])
  const r = cand.report
  const processing = !r
  const failed = cand.status === 'error'
  const approved = cand.status === 'approved'
  return (
    <Branchable open={editing} data-testid="candidate-tile" data-status={cand.status}
      panel={<EditPanel title={`＋ 以 #${cand.id} 为基础`} placeholder="只改一处，如：腰带换成红色" hint="全新会话：只以这一张为参考。" busy={m.drawEdits.isPending}
        onSubmit={change => m.drawEdits.mutate({ cid: cand.id, change, n: 2, engine: currentEngine() })} onClose={onToggleEdit} />}>
      <div {...branchFrom(cand.id)} className={cn(STAGE_TILE, cand.status === 'rejected' && 'opacity-40')}>
        {processing && <span className="flex items-center text-xs text-white/60"><Spinner className="mr-1.5" />转换中</span>}
        {failed && <span className="px-3 text-center text-xs text-white/70">{r?.error}</span>}
        {!processing && !failed && cand.play_order && <PixelPlayer frames={frames} order={cand.play_order} ms={ms} durations={cand.play_ms} zoom={3} className="absolute inset-0 size-full object-contain p-1.5" />}
        {approved && <Ring className="ring-pass" />}
        <div className={cn(CHIP, 'left-2 top-2')}>
          <span className="px-1.5 text-xs">#{cand.id}</span>
          <OriginButton origin={cand.origin} title={`候选 #${cand.id}`} />
          {cand.engine === 'nanobanana' && <Badge variant="outline" className="mr-1 border-white/40 text-[10px] font-normal text-white" data-testid="engine-badge">Nano Banana</Badge>}
        </div>
        {!processing && cand.status !== 'rejected' && (
          <div className={cn(CHIP, 'right-2 top-2')}>
            <Button size="icon-sm" variant="ghost" aria-label={`淘汰 #${cand.id}`} title="淘汰这张" onClick={() => setRejecting(true)}><XIcon /></Button>
          </div>
        )}
        {cand.status === 'rejected' && (
          <div className={cn(CHIP, 'right-2 top-2')}><DeleteOne label={` #${cand.id}`} busy={deleting} onConfirm={onDelete} /></div>
        )}
        {!processing && (
          <div className={cn(CHIP, 'bottom-2 left-2')}>
            {!failed && !still && <Button size="icon-sm" variant="ghost" aria-label="帧序" title="调帧序" onClick={onEdit}><ListOrderedIcon /></Button>}
            <Button size="icon-sm" variant="ghost" aria-label="重新转换" title="用当前算法从原图重新转换" onClick={() => m.reprocess.mutate(cand.id)}><RotateCwIcon /></Button>
            {!failed && <EditToggle active={editing} onClick={onToggleEdit} />}
          </div>
        )}
        {!processing && !failed && (
          <div className={cn(CHIP, 'bottom-2 right-2')}>
            {approved
              ? <span className={cn(row('xs', { align: 'center' }), 'px-2 text-xs text-pass')}><CheckIcon className="size-3.5" />已采用</span>
              : <Button size="sm" variant="ghost" disabled={m.approve.isPending} onClick={() => m.approve.mutate(cand.id)}><CheckIcon data-icon="inline-start" />采用</Button>}
          </div>
        )}
        {rejecting && (
          <div className={cn(stack('sm'), 'absolute inset-0 z-30 animate-in overflow-auto bg-black/85 p-3 text-white duration-150 fade-in')}>
              <span className="text-xs">淘汰 #{cand.id}，原因（可不选）</span>
              <ToggleGroup multiple variant="outline" size="sm" spacing={1} value={reasons} onValueChange={v => setReasons(v as string[])} className="flex-wrap" aria-label="淘汰原因">
                {tags.map(t => <ToggleGroupItem key={t} value={t}>{t}</ToggleGroupItem>)}
              </ToggleGroup>
              <div className={row('xs')}>
                <Button size="sm" variant="destructive" onClick={() => m.reject.mutate({ cid: cand.id, reasons }, { onSuccess: () => setRejecting(false) })}>确认淘汰</Button>
                <Button size="sm" variant="ghost" className="text-white" onClick={() => setRejecting(false)}>取消</Button>
              </div>
          </div>
        )}
      </div>
      {r?.overall && (
        <div className={row('xs', { wrap: true, align: 'center' })}>
          <VerdictBadge v={r.overall}>{VERDICT_TEXT[r.overall]}</VerdictBadge>
          {r.gates && Object.entries(r.gates).map(([k, g]) => (
            <VerdictBadge key={k} v={g.verdict as Verdict} detail={JSON.stringify(g, null, 1)}>{GATE_LABEL[k] ?? k}</VerdictBadge>
          ))}
        </div>
      )}
      <GateIssues report={r} />
      {cand.reject_reasons?.length ? <p className="text-[11px] text-fail">淘汰原因：{cand.reject_reasons.join('、')}</p> : null}
    </Branchable>
  )
}
