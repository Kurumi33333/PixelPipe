// The motions step (handbook §59.61), same bones as the design step: a rail of clips on the left (each with four dots, one per
// direction), and the page is the picked clip — its four directions as big tiles (the picked one has the white border), and under
// them the candidates of the picked direction as big looping tiles with their actions on the corners. Drawing is the floating
// "抽 N 张" over the bottom-right corner. Adopting stays on the cell; the user picks the next one.
import { CheckIcon, DicesIcon, Grid3x3Icon, HandIcon, ListOrderedIcon, RotateCwIcon, XIcon } from 'lucide-react'
import { Fragment, useEffect, useMemo, useState, type ReactNode } from 'react'
import { DrawProgress, VideoProgress } from '@/components/draw-progress'
import { VideoChip } from '@/components/video-preview'
import { DrawControls, DrawSourceSwitch, useDrawCount, type DrawSource } from '@/components/draw-controls'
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
import { Checkbox } from '@/components/ui/checkbox'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { CELL_LABEL, DIR_SHORT, ENGINE_LABEL, GATE_LABEL, type Candidate, type Cell, type CellStatus, type CharacterDetail, type Generation, type Verdict, api } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { PixelPlayer, frameBust, useFrames, useFramesById, useSheetFrames } from './pixel'
import { currentEngine, useCharacterMutations, useEngine, useBulkDraw, useBulkDrawVideo, useDrawVideo, useCandidates, useGenerations, useSpec, useSpecMutations, useDeleteRejected, useStatus } from './queries'
import { OrderDialog } from '@/components/order-dialog'

const DIR_ORDER = ['s', 'w', 'e', 'n']
const STAGE_TILE = 'relative grid aspect-square w-full place-items-center overflow-hidden rounded-lg bg-stage'

const DOT: Record<CellStatus, string> = {
  empty: 'bg-muted-foreground/30', drawing: 'bg-primary animate-pulse', review: 'bg-warn', rework: 'bg-fail', approved: 'bg-pass',
}

export function MotionsStep({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const motions = useMemo(() => ch.cells.filter(c => c.clip !== 'view'), [ch.cells])
  const clips = useMemo(() => [...new Set(motions.map(c => c.clip))], [motions])
  // the rail in groups (§165): the clips every grip shares, then one group per grip class the character uses (primary first)
  const groups = useMemo(() => {
    const gripOf = (k: string) => motions.find(c => c.clip === k)?.grip ?? null
    const perGrip = (k: string) => ch.per_grip.includes(k.split('@')[0])
    const label = (g: string) => ch.grip_classes.find(x => x.id === g)?.label ?? g
    return [
      { key: 'common', label: '通用', clips: clips.filter(k => !perGrip(k)) },
      ...(ch.grips.length
        ? ch.grips.map((g, i) => ({ key: g, label: `${label(g)}${i === 0 ? ' · 主' : ''}`, clips: clips.filter(k => gripOf(k) === g) }))
        : [{ key: 'battle', label: '战斗（未设握法）', clips: clips.filter(perGrip) }]),
    ].filter(g => g.clips.length)
  }, [clips, motions, ch.per_grip, ch.grips, ch.grip_classes])
  const shortLabel = (k: string) => ch.clip_labels[k.split('@')[0]] ?? k   // inside a grip group the group says the grip
  const dirs = useMemo(() => DIR_ORDER.filter(d => motions.some(c => c.direction === d)), [motions])
  const firstOpen = (list: Cell[]) => list.find(c => c.status !== 'approved' && c.ready) ?? list.find(c => c.status !== 'approved')
  const [picked, setPicked] = useState<number | null>(null)
  const cell = motions.find(c => c.spec_id === picked) ?? firstOpen(motions) ?? motions[0] ?? null
  const clip = cell?.clip ?? clips[0]
  const row4 = motions.filter(c => c.clip === clip)

  const bulk = useBulkDraw(pid)
  const del = useDeleteRejected(pid, ch.id)
  const rejectedCount = motions.reduce((n, c) => n + c.rejected, 0)
  const purge = <PurgeRejected count={rejectedCount} step="动作" busy={del.purge.isPending} onConfirm={() => del.purge.mutate('motions')} />
  const [n, step] = useDrawCount('pixelpipe.cellDrawN')
  const [engine, setEngine] = useEngine()
  // where candidates come from: a Flow video turned into pixel frames (default, §116) or a drawn sheet by Codex / Nano Banana; remembered per viewer
  const [video, setVideo] = useState(() => { try { return localStorage.getItem('pp.motionSource') !== 'image' } catch { return true } })
  const changeSource = (v: DrawSource) => {
    setVideo(v === 'video')
    try { localStorage.setItem('pp.motionSource', v === 'video' ? 'video' : 'image') } catch { /* not remembered */ }
    if (v !== 'video') setEngine(v)
  }
  const drawVideo = useDrawVideo(pid)
  const [vn, vstep] = useDrawCount('pixelpipe.videoDrawN', 1)
  const [guide, setGuide] = useState(() => { try { return localStorage.getItem('pp.motionGuide') !== '0' } catch { return true } })   // draw with the pose-guide image + prompt line
  const changeGuide = (on: boolean) => { setGuide(on); try { localStorage.setItem('pp.motionGuide', on ? '1' : '0') } catch { /* not remembered */ } }
  const { data: status } = useStatus()
  // what a bulk draw fills: cells that can be drawn now (their reference exists), have nothing adopted and nothing in flight
  // in video mode a single still (the stance, §156) is still drawn: a bulk draw splits the cells into videos and drawn pictures
  const viaVideo = (c: Cell) => video && !c.still
  const drawable = (list: Cell[]) => list.filter(c => c.ready && c.status !== 'approved' && c.pending_draws === 0)
  const vOpen = (list: Cell[]) => drawable(list).filter(viaVideo).map(c => c.spec_id)
  const iOpen = (list: Cell[]) => drawable(list).filter(c => !viaVideo(c)).map(c => c.spec_id)
  // a video bulk draw queues vn videos per cell (§153): they cost Flow points, so the label says how many and a draw the balance cannot pay is off
  const bulkVideo = useBulkDrawVideo(pid)
  const perVideo = status?.flow?.last_cost ?? 7
  const cost = (list: Cell[]) => vOpen(list).length * vn * perVideo
  const affordable = (list: Cell[]) => status?.flow?.balance == null || cost(list) <= status.flow.balance
  const bulkBusy = bulkVideo.isPending || bulk.isPending
  const canRun = (list: Cell[]) => vOpen(list).length + iOpen(list).length > 0 && !bulkBusy && affordable(list)
  const runLabel = (list: Cell[]) => {
    const v = vOpen(list).length, i = iOpen(list).length
    const parts = [v && `${v} 格 × ${vn} 段，约 ${cost(list)} 积分`, i && `${i} 格 × ${n} 张`].filter(Boolean)
    return parts.join('；') || '0 格'
  }
  const run = (list: Cell[]) => {
    const vs = vOpen(list), is = iOpen(list)
    if (vs.length) bulkVideo.mutate({ specs: vs, n: vn })
    if (is.length) bulk.mutate({ specs: is, n, noGuide: !guide })
  }

  // the cell on screen stays put once shown: adopting a candidate never moves the page to another cell (§85)
  useEffect(() => { if (picked == null && cell) setPicked(cell.spec_id) }, [picked, cell])

  const rail = (
    <div className={cn(stack('xs'), 'min-h-0 w-44 shrink-0 border-r pr-3')} data-testid="motion-rail">
      <div className={row('xs', { align: 'center' })}>
        <Muted size="sm" className="flex-1">动作</Muted>
        {purge}
        <GripPicker pid={pid} ch={ch} />
        <Button size="icon-sm" variant="ghost" aria-label="抽全部可抽的格子" title={`抽全部可抽的格子（${runLabel(motions)}）${video && !affordable(motions) ? '：积分不够' : ''}`}
          disabled={!canRun(motions)} onClick={() => run(motions)}><DicesIcon /></Button>
      </div>
      <div className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto pb-8 pt-1')}>
        {groups.map(g => (
          <div key={g.key} className={stack('xs')} role="group" aria-label={g.label} data-testid="motion-group">
            <Muted size="sm" className="px-2.5 text-[11px]">{g.label}</Muted>
            {g.clips.map(k => {
              const cells = motions.filter(c => c.clip === k)
              const done = cells.filter(c => c.status === 'approved').length
              return (
                <button key={k} type="button" onClick={() => setPicked(firstOpen(cells)?.spec_id ?? cells[0].spec_id)} aria-pressed={k === clip}
                  aria-label={`${ch.clip_labels[k] ?? k}：${done}/${cells.length}`}
                  className={cn(stack('xs'), 'relative shrink-0 rounded-md px-2.5 py-2 text-left text-sm hover:bg-accent', k === clip && 'bg-accent')}>
                  <span className={cn(row('xs', { align: 'center' }), 'justify-between')}>
                    <span className={cn(k !== clip && 'text-muted-foreground')}>{shortLabel(k)}</span>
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
        ))}
      </div>
    </div>
  )

  const startLabel = (c: Cell) => c.start && c.start !== 'view' ? `的${ch.clip_labels[c.start] ?? c.start}` : '那一面'
  const why = cell && !cell.ready ? `先采用「${DIR_SHORT[cell.direction]}」${startLabel(cell)}，这个方向的动作以它为参考。` : null
  const vid = video && !cell?.still   // a single still (the battle stance) is always drawn
  const controls = cell && (
    <DrawControls n={vid ? vn : n} step={vid ? vstep : step} unit={vid ? '段' : '张'} max={vid ? 4 : 8} disabled={!cell.ready}
      above={cell.still   // the stance is a single still: the same image-only switch as the views step
        ? <DrawSourceSwitch value={engine} onChange={s => s !== 'video' && setEngine(s)} />
        : <DrawSourceSwitch video value={video ? 'video' : engine} onChange={changeSource} />}
      hint={<span>
        {vid ? '约 1 分钟/段 · ' : `${ENGINE_LABEL[engine]} · ${cell.still ? '单张姿势 · ' : guide ? '带引导图 · ' : '不带引导图 · '}`}队列 <span className="inline-block min-w-[2ch] text-left">{status?.queue ?? 0}</span>
      </span>}
      onDraw={() => vid ? drawVideo.mutate({ sid: cell.spec_id, n: vn }) : bulk.mutate({ specs: [cell.spec_id], n, noGuide: !guide })} busy={vid ? drawVideo.isPending : bulk.isPending} />
  )

  return (
    <Workspace rail={rail} floating={controls} data-testid="motions-step">
      {cell && (
        <Links className="grid grid-cols-[11rem_minmax(0,1fr)] items-start gap-x-16" data-testid="motions-family">
          <MotionRefs pid={pid} ch={ch} cell={cell} guide={guide} onGuide={changeGuide} video={vid} />
          <div className={cn(stack('lg'), 'min-w-0')}>
            <section className={stack('sm')} aria-label={`${ch.clip_labels[clip] ?? clip}的四个方向`}>
              <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
                <h2 className="text-sm font-medium" data-testid="active-cell">{ch.clip_labels[clip] ?? clip}</h2>
                <Button size="sm" variant="ghost" disabled={!canRun(row4)} title={video && !affordable(row4) ? '积分不够' : undefined} onClick={() => run(row4)}>
                  <DicesIcon data-icon="inline-start" />这个动作的四个方向都抽（{runLabel(row4)}）
                </Button>
              </div>
              <div className="grid grid-cols-[repeat(auto-fit,minmax(7.5rem,1fr))] gap-4">
                {dirs.map(d => { const c = row4.find(x => x.direction === d); return c ? <DirTile key={d} pid={pid} cell={c} active={c.spec_id === cell.spec_id} onPick={() => setPicked(c.spec_id)}
                  waitText={`先采用该方向${c.start && c.start !== 'view' ? `的${ch.clip_labels[c.start] ?? c.start}` : '的面'}`} /> : null })}
              </div>
            </section>
          <Wall key={cell.spec_id} pid={pid} cell={cell} title={`${ch.clip_labels[clip] ?? clip} · ${DIR_SHORT[cell.direction]}`} why={why} onDelete={id => del.one.mutate(id)} deleting={del.one.isPending} />
          </div>
        </Links>
      )}
    </Workspace>
  )
}

/** Which grip classes the character fights with (§165). Each one has its own cells of the per-grip clips; the primary keeps the plain
 *  names (the battle clips drawn before grip classes). Taking one off only hides its cells: what was drawn stays. */
function GripPicker({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const [open, setOpen] = useState(false)
  const { updateBible } = useCharacterMutations(pid, ch.id)
  const save = (grips: string[]) => updateBible.mutate({ fields: { grips }, confirm: false })
  const toggle = (g: string) => save(ch.grips.includes(g) ? ch.grips.filter(x => x !== g) : [...ch.grips, g])
  const primary = (g: string) => save([g, ...ch.grips.filter(x => x !== g)])
  const clipLabel = (k: string) => ch.clip_labels[k] ?? k
  return (
    <>
      <Button size="icon-sm" variant="ghost" aria-label="握法大类" title="握法大类：这个角色用哪几种握法打（空手、单手近战、法杖…）" onClick={() => setOpen(true)}><HandIcon /></Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="max-w-md sm:max-w-md">
          <DialogHeader><DialogTitle>握法大类</DialogTitle></DialogHeader>
          <div className={stack('sm')} data-testid="grip-picker">
            {ch.grip_classes.map(g => {
              const on = ch.grips.includes(g.id), first = ch.grips[0] === g.id
              return (
                <div key={g.id} className={cn(row('sm', { align: 'center' }), 'rounded-md px-2 py-1.5 hover:bg-accent')}>
                  <label className={cn(row('sm', { align: 'center' }), 'flex-1 cursor-pointer text-sm')}>
                    <Checkbox checked={on} disabled={updateBible.isPending} onCheckedChange={() => toggle(g.id)} />
                    <span className={stack('xs')}>
                      <span>{g.label}</span>
                      <Muted size="sm" className="text-[11px]">{g.clips.map(clipLabel).join('、')}</Muted>
                    </span>
                  </label>
                  {first ? <Badge variant="outline">主</Badge>
                    : on && <Button size="sm" variant="ghost" disabled={updateBible.isPending} onClick={() => primary(g.id)}>设为主</Button>}
                </div>
              )
            })}
            <Muted size="sm">主握法的格子沿用不带后缀的名字（之前画的战斗动作都算它的）；其余每个握法多出一组格子，导出名如 attack_staff_s。取消勾选只隐藏格子，画过的保留。</Muted>
          </div>
        </DialogContent>
      </Dialog>
    </>
  )
}

/** What every draw of the picked cell is given: the adopted view of its direction and the pose guide (the frame sequence), pinned top-left
 *  and joined by curves to the candidates drawn from them (as the design sheet is in the views step). */
function MotionRefs({ pid, ch, cell, guide, onGuide, video }: { pid: string; ch: CharacterDetail; cell: Cell; guide: boolean; onGuide: (on: boolean) => void; video: boolean }) {
  const { data: spec } = useSpec(pid, cell.spec_id)
  // a motion is drawn from the adopted flat view of its direction (§77: HD-2D sprites are drawn eye-level); a battle clip from the
  // adopted stance of its direction (§156)
  const start = cell.start ?? 'view'
  const view = ch.cells.find(c => c.clip === start && c.direction === cell.direction)
  const vc = view?.status === 'approved' ? view.show_candidate : null
  const frames = useFramesById(pid, vc?.id ?? null, 1)
  const n = spec?.clip_def?.frames ?? 0
  const ms = spec?.clip_def?.ms ?? 120
  // the guide's name and file version are in the URL so a switched or redrawn guide is not hidden by the browser's cached copy
  const guideSrc = spec?.clip_def?.pose_guide ? `${api.poseGuideImage(pid, cell.spec_id)}?g=${spec.clip_def.pose_guide}&v=${spec.pose_guide_rev ?? 0}` : null
  const guideFrames = useSheetFrames(guideSrc, n)
  const [open, setOpen] = useState<'view' | 'guide' | null>(null)
  const dir = start === 'view' ? DIR_SHORT[cell.direction] : `${DIR_SHORT[cell.direction]}${ch.clip_labels[start] ?? start}`
  const clickable = 'cursor-zoom-in focus-visible:outline-2 focus-visible:outline-ring'
  return (
    <div className={cn(stack('sm'), 'sticky top-0')} data-testid="motion-refs">
      <button type="button" data-from="mref" disabled={!vc} onClick={() => setOpen('view')} aria-label={`放大采用的${dir}`} className={cn(STAGE_TILE, vc && clickable)}>
        {vc && frames.length
          ? <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={3} className="absolute inset-0 size-full object-contain p-1.5" />
          : <span className="px-2 text-center text-xs text-white/40">还没采用{dir}</span>}
        <Ring className={vc ? 'ring-pass/60' : 'ring-transparent'} />
        <span className={cn(CHIP, 'left-2 top-2 px-2 text-xs')}>采用的{dir}</span>
      </button>
      {guideSrc && !video && (   // the video route needs no pose guide: the model walks on its own
        <div className={stack('sm')}>
          <label className={cn(row('sm', { align: 'center' }), 'cursor-pointer text-xs')} title="勾选：姿势引导图作为最后一张参考图，提示词里说明每格的姿势；不勾：只给上面那张角色参考图，动作全靠文字">
            <Checkbox checked={guide} onCheckedChange={v => onGuide(v === true)} />用引导图抽卡
          </label>
          <div className={cn(stack('sm'), 'transition-[opacity,filter] duration-(--motion-base) ease-(--ease-out)', !guide && 'opacity-40 grayscale')}>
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
          </div>
        </div>
      )}
      <Muted>{cell.still ? '以这一面为参考，画同一个人摆出这个姿势（单张）。采用后，这个方向的战斗动作都从它出发。'
        : video ? (start === 'view' ? '视频从这一面出发，动作由模型自己做，不用引导图。' : `视频从${dir}出发（第一帧就是架势），不用引导图。`) : guide || !guideSrc ? '每次抽图都以这两样为参考：这一面的样子，和逐帧的姿势顺序（左到右、上到下）。点开可放大。' : '已关闭引导图：这次只以这一面的样子为参考。'}</Muted>
      <Dialog open={open != null} onOpenChange={o => { if (!o) setOpen(null) }}>
        <DialogContent className="max-w-4xl sm:max-w-4xl">
          <DialogHeader><DialogTitle>{open === 'view' ? `采用的${dir}` : `${dir}的引导图`}</DialogTitle></DialogHeader>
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

/** One direction of the picked clip: what is adopted there (or why not yet) — and the thing you click to work on it. */
function DirTile({ pid, cell, active, onPick, waitText }: { pid: string; cell: Cell; active: boolean; onPick: () => void; waitText: string }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0)
  const waiting = cell.status === 'empty' && !cell.ready
  return (
    <button type="button" onClick={onPick} aria-pressed={active} aria-label={`${DIR_SHORT[cell.direction]}：${CELL_LABEL[cell.status]}`}
      data-testid="matrix-cell" data-status={cell.status}
      className={cn(STAGE_TILE, 'cursor-pointer', cell.status === 'empty' && 'border-2 border-dashed border-foreground/30')}>
      {sc?.play_order && frames.length
        ? <PixelPlayer frames={frames} order={sc.play_order} ms={sc.ms ?? 120} durations={sc.play_ms ?? undefined} zoom={3} className="absolute inset-0 size-full object-contain p-1.5" />
        : cell.status === 'drawing' ? <Spinner className="text-white/70" />
          : <span className="px-2 text-center text-xs text-white/40">{waiting ? waitText : '还没有'}</span>}
      <Ring className={active ? 'ring-white' : cell.status === 'approved' ? 'ring-pass/60' : 'ring-transparent'} />
      <span className={cn(CHIP, 'left-2 top-2 px-2 text-xs')}>{DIR_SHORT[cell.direction]}</span>
      <span className={cn(CHIP, 'bottom-2 left-2 px-2 text-xs', cell.status === 'approved' && 'text-pass', cell.status === 'review' && 'text-warn')}>
        {CELL_LABEL[cell.status]}{cell.status === 'review' && ` ${cell.to_review}`}{cell.status === 'drawing' && cell.pending_draws ? ` ${cell.pending_draws}` : ''}
      </span>
      {cell.is_anchor && <span className={cn(CHIP, 'bottom-2 right-2 px-2 text-xs')} title="锚点：其他片段以它为准保持同一人">锚点</span>}
    </button>
  )
}

/** Draws still in flight, one entry per picture: the rows of a motion drawn row by row (§101) belong to one tile. */
function drawsInFlight(gens: Generation[]): Generation[][] {
  const sets = new Map<string, Generation[]>()
  for (const g of gens) sets.set(g.group ?? `#${g.id}`, [...(sets.get(g.group ?? `#${g.id}`) ?? []), g])
  return [...sets.values()]
}

/** The candidates of the picked cell, best first, as big looping tiles. */
function Wall({ pid, cell, title, why, onDelete, deleting }: { pid: string; cell: Cell; title: string; why: string | null; onDelete: (cid: number) => void; deleting: boolean }) {
  const [ordering, setOrdering] = useState<number | null>(null)   // the candidate whose frame order is being edited
  const { data: gens = [] } = useGenerations(pid)
  const pending = gens.filter(g => g.spec_id === cell.spec_id && (g.status === 'queued' || g.status === 'running'))
  // a video job that failed stays on the wall (its error says which step and why) until a later draw of this cell finishes; drawn ones fail quietly as before
  const lastDone = Math.max(0, ...gens.filter(g => g.spec_id === cell.spec_id && g.status === 'done').map(g => g.id))
  const failedVideos = gens.filter(g => g.spec_id === cell.spec_id && g.status === 'failed' && g.progress?.stages && g.id > lastDone).slice(0, 3)
  const { data: cands } = useCandidates(pid, cell.spec_id, pending.length > 0)
  const { data: spec } = useSpec(pid, cell.spec_id)
  const { data: status } = useStatus()
  const m = useSpecMutations(pid, cell.spec_id)
  const br = useBranching()   // which candidate's branch panel is open
  const sorted = [...(cands ?? [])].sort((a, b) => rank(a) - rank(b) || b.id - a.id)
  // a candidate drawn as one change to another hangs under that one (shared with the other steps: components/branching.tsx)
  const ids = new Set(sorted.map(c => c.id))
  const parentOf = (c: Candidate) => c.origin?.edit_of ?? null
  const roots = sorted.filter(c => !ids.has(parentOf(c) ?? -1))
  const tileOf = (c: Candidate) => (
    <CandidateTile key={c.id} pid={pid} cand={c} onDelete={() => onDelete(c.id)} deleting={deleting} editing={br.isOpen(c.id)} onToggleEdit={() => br.toggle(c.id)} ms={spec?.clip_def?.ms ?? 120} tags={status?.reject_tags ?? []} m={m}
      onEdit={() => setOrdering(c.id)} />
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
      </div>
      {why && <Muted size="sm">{why}</Muted>}
      {cands && !sorted.length && !pending.length && !why && <Muted size="sm">还没有候选。点右下角「抽」。</Muted>}
      <Links className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,16rem),1fr))] gap-4">
        {drawsInFlight(pending.filter(g => g.edit_of == null)).map(set => (
          <div key={set[0].id} className={cn(stack('sm'), 'relative aspect-square justify-center rounded-lg border-2 border-dashed border-foreground/40 bg-stage p-3 text-white/70')}>
            {set.map(g => g.progress?.stages
              ? <VideoProgress key={g.id} status={g.status} progress={g.progress} label={`#${g.id} · `} />
              : <DrawProgress key={g.id} status={g.status} progress={g.progress} label={`#${g.id} · ${g.row != null ? `第 ${g.row + 1} 排 · ` : ''}`} />)}
          </div>
        ))}
        {failedVideos.map(g => (
          <div key={g.id} className={cn(stack('xs'), 'relative aspect-square justify-center rounded-lg border-2 border-dashed border-fail/60 bg-stage p-3 text-xs text-white/80')} data-testid="video-failed">
            <span className="font-medium text-fail">#{g.id} · 视频失败</span>
            <span>{g.error}</span>
            <span className="opacity-60">停在「{g.progress?.stages?.find(s => s.key === g.progress?.stage)?.label ?? '开始前'}」；再点右下角「抽」重试。</span>
          </div>
        ))}
        {roots.map(c => (
          <Fragment key={c.id}>
            {tileOf(c)}
            {branchOf(c, 'col-span-full')}
          </Fragment>
        ))}
      </Links>
      {ordering && <OrderDialog pid={pid} sid={cell.spec_id} cid={ordering} onClose={() => setOrdering(null)} />}
    </section>
  )
}

/** One candidate: the looping picture is the tile, its actions sit on the four corners (id / origin, reject, frame order, adopt). */
function CandidateTile({ pid, cand, onDelete, deleting, ms, tags, m, onEdit, editing, onToggleEdit }: {
  pid: string; cand: Candidate; onDelete: () => void; deleting: boolean; editing: boolean; onToggleEdit: () => void; ms: number; tags: string[]; m: ReturnType<typeof useSpecMutations>; onEdit: () => void
}) {
  const frames = useFrames(pid, cand, frameBust(cand))
  const [rejecting, setRejecting] = useState(false)
  const [reasons, setReasons] = useState<string[]>([])
  const [reprocessing, setReprocessing] = useState(false)   // the request runs the whole conversion (a video takes ~15 s)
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
        {reprocessing && <span className="absolute inset-0 flex items-center justify-center bg-black/55 text-xs text-white"><Spinner className="mr-1.5" />{cand.engine === 'video' ? '正在从视频重新转帧…' : '正在重新转像素…'}</span>}
        {approved && <Ring className="ring-pass" />}
        <div className={cn(CHIP, 'left-2 top-2')}>
          <span className="px-1.5 text-xs">#{cand.id}</span>
          <OriginButton origin={cand.origin} title={`候选 #${cand.id}`} />
          {cand.engine === 'video' && <VideoChip pid={pid} gid={cand.generation_id} title={`候选 #${cand.id}`} />}
          {cand.engine === 'nanobanana' && <Badge variant="outline" className="mr-1 border-white/40 text-[10px] font-normal text-white" data-testid="engine-badge">{ENGINE_LABEL[cand.engine]}</Badge>}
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
            {!failed && <Button size="icon-sm" variant="ghost" aria-label="帧序" title="调帧序" onClick={onEdit}><ListOrderedIcon /></Button>}
            <Button size="icon-sm" variant="ghost" aria-label="重新转像素" title={cand.engine === 'video' ? '重新转像素：不重新生成视频，用当前算法把这段视频再转一次帧' : '重新转像素：不重画，用当前算法把这张原图再转一次'} disabled={reprocessing} onClick={() => { setReprocessing(true); m.reprocess.mutateAsync(cand.id).catch(() => {}).finally(() => setReprocessing(false)) }}>{reprocessing ? <Spinner /> : <Grid3x3Icon />}</Button>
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
      {!processing && (cand.origin?.rows_total ?? 0) > 1 && (
        <div className={row('xs', { wrap: true, align: 'center' })} data-testid="redraw-rows">
          {Array.from({ length: cand.origin!.rows_total! }, (_, i) => {
            const empty = cand.origin!.missing_rows?.includes(i)
            return (
              <Button key={i} size="sm" variant={empty ? 'destructive' : 'ghost'} disabled={m.redrawRow.isPending} title="只重画这一排，其余几排保留，结果是一张新候选"
                onClick={() => m.redrawRow.mutate({ cid: cand.id, row: i, engine: currentEngine() })}>
                <RotateCwIcon data-icon="inline-start" />{empty ? `第 ${i + 1} 排没画出来，重画` : `重画第 ${i + 1} 排`}
              </Button>
            )
          })}
        </div>
      )}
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

/** Wall order: approved first, then pass / warn / fail pending, errors, rejected last. */
function rank(c: Candidate) {
  if (c.status === 'approved') return 0
  if (c.status === 'rejected') return 9
  if (c.status === 'error') return 8
  return { pass: 1, warn: 2, fail: 3, skip: 4 }[c.report?.overall ?? 'skip'] ?? 5
}
