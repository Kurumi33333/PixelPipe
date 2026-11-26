// The motions step (handbook §59.61), same bones as the design step: a rail of clips on the left (with one dot per editable
// direction), a direction switcher, and the picked direction's looping candidates. Drawing is the floating
// "抽 N 张" over the bottom-right corner. Adopting stays on the cell; the user picks the next one.
import { MoreHorizontalIcon, ArrowLeftIcon, ArrowRightIcon, CheckIcon, ChevronDownIcon, DicesIcon, FlipHorizontalIcon, LockKeyholeIcon, RulerIcon, Grid3x3Icon, HandIcon, ImageIcon, PencilIcon, RepeatIcon, RotateCwIcon, XIcon } from 'lucide-react'
import { EmptyState } from '@/components/states'
import { Fragment, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { InFlight, groupInFlight } from '@/components/draw-progress'
import { VideoChip } from '@/components/video-preview'
import { DrawControls, DrawSourceSwitch, FlowImageSettings, useDrawCount, useFlowImageOptions, type DrawSource } from '@/components/draw-controls'
import { Muted, row, stack } from '@/components/layout'
import { Branchable, EditBranches, branchFrom, useBranching } from '@/components/branching'
import { EditPanel, EditToggle } from '@/components/edit-change'
import { Links } from '@/components/links'
import { OriginButton } from '@/components/origin-button'
import { Press } from '@/components/press'
import { CHIP, Ring } from '@/components/tile'
import { DeleteOne, PurgeRejected } from '@/components/delete-rejected'
import { Workspace } from '@/components/workspace'
import { SizeCompareDialog } from '@/components/size-compare'
import { LoopPickerDialog } from '@/components/loop-picker'
import { ImageZoom } from '@/components/image-zoom'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { api, CELL_LABEL, DIR_SHORT, ENGINE_LABEL, GATE_LABEL, type Candidate, type Cell, type CellStatus, type CharacterDetail, type Verdict, type VideoResolution } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { failReason } from './videoFail'
import { useConfirm } from '@/components/confirm'
import { notify } from '@/lib/notify'
import { PixelPlayer, frameBust, useFrames, useFramesById, STAGE_FIGURE, opaqueBox, type Stage } from './pixel'
import { adoptedView, MotionRefs } from './MotionRefs'
import { ScaleControls } from './PixelEditPage'
import { EMPTY_EDIT, applyEdit, frameH, frameW, isEmptyEdit, rebaseMarks } from './frameEdit'
import { useCharacterMutations, useBulkDraw, useBulkDrawVideo, useCandidates, useGenerations, useSpec, useSpecMutations, useDeleteRejected, useStatus } from './queries'
import { OrderDialog } from '@/components/order-dialog'

const DIR_ORDER = ['s', 'w', 'n']
const STAGE_TILE = 'relative grid aspect-square w-full place-items-center overflow-hidden rounded-lg bg-stage'
const VIDEO_RESOLUTIONS = ['360p', '720p'] satisfies VideoResolution[]

const DOT: Record<CellStatus, string> = {
  empty: 'bg-muted-foreground/30', drawing: 'bg-primary animate-pulse', review: 'bg-warn', rework: 'bg-fail', approved: 'bg-pass', failed: 'bg-fail',
}

export function MotionsStep({ pid, ch, onGoViews, onGoSheet }: { pid: string; ch: CharacterDetail; onGoViews: () => void; onGoSheet: () => void }) {
  const motions = useMemo(() => ch.cells.filter(c => c.clip !== 'view'), [ch.cells])
  const clips = useMemo(() => [...new Set(motions.map(c => c.clip))], [motions])
  // the rail in groups (§165): the clips every grip shares, then one group per grip class the character uses (primary first)
  const groups = useMemo(() => {
    const gripOf = (k: string) => motions.find(c => c.clip === k)?.grip ?? null
    const perGrip = (k: string) => ch.per_grip.includes(k.split('@')[0])
    const label = (g: string) => ch.grip_classes.find(x => x.id === g)?.label ?? g
    // a clip that starts from a battle clip (hurt starts from the battle stance) is listed in the battle group, after it: it cannot be drawn
    // before that clip is adopted, and under 通用 nobody knew to look further down for it
    const fromBattle = (k: string) => !perGrip(k) && perGrip((motions.find(c => c.clip === k)?.start ?? '').split('@')[0])
    const after = clips.filter(fromBattle)
    return [
      { key: 'common', label: '通用', clips: clips.filter(k => !perGrip(k) && !fromBattle(k)) },
      ...(ch.grips.length
        ? ch.grips.map((g, i) => ({ key: g, label: `${label(g)}${i === 0 ? ' · 主' : ''}`, clips: [...clips.filter(k => gripOf(k) === g), ...(i === 0 ? after : [])] }))
        : [{ key: 'battle', label: '战斗（未设握法）', clips: [...clips.filter(perGrip), ...after] }]),
    ].filter(g => g.clips.length)
  }, [clips, motions, ch.per_grip, ch.grips, ch.grip_classes])
  const shortLabel = (k: string) => ch.clip_labels[k.split('@')[0]] ?? k   // inside a grip group the group says the grip
  const firstOpen = (list: Cell[]) => list.find(c => c.status !== 'approved' && c.ready) ?? list.find(c => c.status !== 'approved')
  const [picked, setPicked] = useState<number | null>(null)
  const cell = motions.find(c => c.spec_id === picked) ?? firstOpen(motions) ?? motions[0] ?? null
  const clip = cell?.clip ?? clips[0]
  const directions = motions.filter(c => c.clip === clip)
  const reference = cell && adoptedView(ch, cell)

  const bulk = useBulkDraw(pid)
  const del = useDeleteRejected(pid, ch.id)
  const rejectedCount = motions.reduce((n, c) => n + c.rejected, 0)
  const purge = <PurgeRejected count={rejectedCount} step="动作" busy={del.purge.isPending} onConfirm={() => del.purge.mutate('motions')} />
  const [n, step] = useDrawCount('pixelpipe.cellDrawN')
  const [source, setSource] = useState<'video' | 'flow_image' | 'image'>(() => {
    try {
      const saved = localStorage.getItem('pp.motionSource')
      return saved === 'image' || saved === 'flow_image' ? saved : 'video'
    } catch { return 'video' }
  })
  const flowImage = source === 'flow_image' && !!cell?.flow_image_guide
  const video = source === 'video' || (source === 'flow_image' && !flowImage)
  const changeSource = (v: DrawSource) => {
    const next = v === 'video' || v === 'flow_image' ? v : 'image'
    setSource(next)
    try { localStorage.setItem('pp.motionSource', next) } catch { /* not remembered */ }
  }
  const [vn, vstep] = useDrawCount('pixelpipe.videoDrawN', 1, 4)
  const [resolution, setResolution] = useState<VideoResolution>('360p')
  const [fn, fstep] = useDrawCount('pixelpipe.flowImageDrawN', 4, 4)
  const [flowImageOptions, setFlowImageOptions] = useFlowImageOptions()
  const [guide, setGuide] = useState(() => { try { return localStorage.getItem('pp.motionGuide') !== '0' } catch { return true } })   // draw with the pose-guide image + prompt line
  const changeGuide = (on: boolean) => { setGuide(on); try { localStorage.setItem('pp.motionGuide', on ? '1' : '0') } catch { /* not remembered */ } }
  const { data: status } = useStatus()
  const viaVideo = (c: Cell) => video && !c.still
  const canDraw = (c: Cell) => viaVideo(c) && (c.start ?? 'view') === 'view' ? ch.sheet_id != null : c.ready
  const drawable = (list: Cell[]) => list.filter(c => canDraw(c) && c.status !== 'approved' && c.pending_draws === 0)
  const vOpen = (list: Cell[]) => [...new Map(drawable(list).filter(viaVideo).map(c => [c.clip, c.spec_id])).values()]
  const iOpen = (list: Cell[]) => [...new Map(drawable(list)
    .filter(c => c.still || (flowImage ? c.flow_image_guide : !viaVideo(c)))
    .map(c => [c.still ? c.clip : c.spec_id, c.spec_id])).values()]
  // One Flow request per clip and sample, even when multiple directional cells need it.
  const bulkVideo = useBulkDrawVideo(pid)
  // Omni Flash 1.2, three seconds per grouped video.
  const perVideo = resolution === '720p' ? 9 : 3
  const cost = (list: Cell[]) => vOpen(list).length * vn * perVideo
  const affordable = (list: Cell[]) => status?.flow?.balance == null || cost(list) <= status.flow.balance
  const bulkBusy = bulkVideo.isPending || bulk.isPending
  const canRun = (list: Cell[]) => vOpen(list).length + iOpen(list).length > 0 && !bulkBusy && affordable(list)
  const runLabel = (list: Cell[]) => {
    const v = vOpen(list).length, i = iOpen(list).length
    const poses = iOpen(list).filter(sid => list.some(c => c.spec_id === sid && c.still)).length
    const images = i - poses
    const parts = [v && `${v} 个动作 × ${vn} 段，约 ${cost(list)} 积分`,
      poses && `${poses} 种姿势 × ${n} 组（三面）`, images && `${images} 格 × ${flowImage ? fn : n} 张`].filter(Boolean)
    return parts.join('；') || '0 格'
  }
  const drawImages = (specs: number[]) => {
    const poses = specs.filter(sid => motions.some(c => c.spec_id === sid && c.still))
    const images = specs.filter(sid => !poses.includes(sid))
    if (poses.length) bulk.mutate({ specs: poses, n })
    if (images.length) bulk.mutate(flowImage ? { specs: images, n: fn, engine: 'flow_image', flowImageOptions } : { specs: images, n, noGuide: !guide })
  }
  const run = (list: Cell[]) => {
    const vs = vOpen(list), is = iOpen(list)
    if (vs.length) bulkVideo.mutate({ specs: vs, n: vn, resolution })
    if (is.length) drawImages(is)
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
                <Press key={k} onClick={() => setPicked(firstOpen(cells)?.spec_id ?? cells[0].spec_id)} aria-pressed={k === clip}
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
                </Press>
              )
            })}
          </div>
        ))}
      </div>
    </div>
  )

  const start = cell?.start ?? 'view'
  const startName = start === 'view' ? '四面图' : ch.clip_labels[start] ?? start
  const directionName = cell ? DIR_SHORT[cell.direction] : ''
  const startCell = start === 'view' ? null : motions.find(c => c.clip === start && c.status !== 'approved')
    ?? motions.find(c => c.clip === start && c.direction === cell?.direction)
  const vid = cell != null && viaVideo(cell)
  const prerequisite = cell && !canDraw(cell) ? (vid && start === 'view') || cell.still ? {
    title: '先采用一张设计稿',
    action: { label: '前往设计稿', go: onGoSheet },
  } : {
    title: start === 'view' ? `先采用${directionName}的${startName}` : `先采用${startName}的正面、左侧和背面`,
    action: startCell ? { label: `前往${startName}`, go: () => setPicked(startCell.spec_id) }
      : start === 'view' && ch.cells.some(c => c.clip === 'view' && c.direction === cell.direction)
        ? { label: '前往四面', go: onGoViews } : null,
  } : null
  const sourceRev = ch.cells.filter(c => c.clip === start).map(c => `${c.show_candidate?.id}-${c.show_candidate?.rev}`).join('_')
  const videoSheet = vid && cell && start !== 'view' && canDraw(cell) ? api.videoReference(pid, cell.spec_id, sourceRev)
    : (vid || cell?.still) && ch.sheet_id != null && start === 'view' ? api.sheetImage(pid, ch.sheet_id) : undefined
  const frameCount = cell?.flow_image_guide?.layout.reduce((cols, rows) => cols * rows)
  const controls = cell && (
    <DrawControls n={vid ? vn : cell.still ? n : flowImage ? fn : n} step={vid ? vstep : cell.still ? step : flowImage ? fstep : step} unit={vid ? '段' : cell.still ? '组' : '张'} max={vid || (flowImage && !cell.still) ? 4 : 8} disabled={!canDraw(cell) || ((vid || cell.still) && cell.pending_draws > 0)}
      above={!cell.still && <div className={row('xs', { align: 'center' })}>
        <DrawSourceSwitch flowImage={!!cell.flow_image_guide} value={flowImage ? 'flow_image' : video ? 'video' : 'codex'} onChange={changeSource} />
        {flowImage && <FlowImageSettings value={flowImageOptions} onChange={setFlowImageOptions} />}
      </div>}
      hint={<span>
        {vid ? (
          <DropdownMenu>
            <DropdownMenuTrigger render={<Button size="xs" variant="ghost" aria-label={`Flow 视频分辨率，当前 ${resolution}`} />}>
              {resolution}<ChevronDownIcon data-icon="inline-end" />
            </DropdownMenuTrigger>
            <DropdownMenuContent side="top" align="start">
              <DropdownMenuRadioGroup value={resolution} onValueChange={value => {
                const next = VIDEO_RESOLUTIONS.find(option => option === value)
                if (next) setResolution(next)
              }}>
                {VIDEO_RESOLUTIONS.map(option => <DropdownMenuRadioItem key={option} value={option}>{option}</DropdownMenuRadioItem>)}
              </DropdownMenuRadioGroup>
            </DropdownMenuContent>
          </DropdownMenu>
        ) : cell.still ? 'Codex · 每组三面姿势 · ' : flowImage ? `每张 ${frameCount} 帧 · ` : `Codex · ${guide ? '带引导图 · ' : '不带引导图 · '}`}{vid && ' '}队列 <span className="inline-block min-w-[2ch] text-left">{status?.queue ?? 0}</span>
      </span>}
      onDraw={() => vid ? bulkVideo.mutate({ specs: [cell.spec_id], n: vn, resolution }) : drawImages([cell.spec_id])} busy={vid ? bulkVideo.isPending : bulk.isPending} />
  )

  return (
    <Workspace rail={rail} floating={controls} data-testid="motions-step">
      {cell ? (
        <div className={cn(stack('md'), 'min-w-0 flex-1')} data-testid="motions-family">
          <section className={stack('xs')} aria-label={`${ch.clip_labels[clip] ?? clip}的方向`}>
            <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
              <h2 className="text-sm font-medium" data-testid="active-cell">{ch.clip_labels[clip] ?? clip}</h2>
              <Button size="sm" variant="ghost" disabled={!canRun(directions)} title={video && !affordable(directions) ? '积分不够' : undefined} onClick={() => run(directions)}>
                <DicesIcon data-icon="inline-start" />{vid ? '生成动作' : cell.still ? '抽三面姿势' : '抽可生成的方向'}（{runLabel(directions)}）
              </Button>
            </div>
            <MotionDirections cells={directions} specId={cell.spec_id} onPick={setPicked} />
          </section>
          {!prerequisite && <MotionRefs pid={pid} cell={cell} reference={reference} guide={guide} onGuide={changeGuide} video={vid} flowImage={flowImage && !cell.still} videoSheet={videoSheet}
            directionLabel={start === 'view' ? directionName : `${directionName}${startName}`} />}
          <Wall key={cell.spec_id} pid={pid} cell={cell} refView={reference} title={`${ch.clip_labels[clip] ?? clip} · ${directionName}`}
            prerequisite={prerequisite} onDelete={id => del.one.mutate(id)} deleting={del.one.isPending} />
        </div>
      ) : <EmptyState title="暂无动作" />}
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

function MotionDirections({ cells, specId, onPick }: { cells: Cell[]; specId: number; onPick: (id: number) => void }) {
  return (
    <ToggleGroup variant="outline" size="sm" value={[String(specId)]}
      onValueChange={values => { if (values[0] != null) onPick(Number(values[0])) }}
      className="grid w-full max-w-xl grid-cols-[repeat(auto-fill,minmax(min(100%,8rem),1fr))]" aria-label="切换动作方向">
      {DIR_ORDER.map(direction => {
        const cell = cells.find(c => c.direction === direction)
        if (!cell) return null
        const label = DIR_SHORT[direction]
        const status = CELL_LABEL[cell.status]
        const count = cell.status === 'drawing' ? cell.pending_draws : cell.status === 'review' ? cell.to_review : 0
        const detail = `${status}${count ? ` ${count}` : ''}${cell.is_anchor ? ' · 锚点' : ''}`
        return (
          <ToggleGroupItem key={direction} value={String(cell.spec_id)} data-testid="matrix-cell" data-status={cell.status}
            className="min-w-0 justify-start gap-0.5 px-2" aria-label={`${label}：${detail}`} title={detail}>
            <span aria-hidden="true" className={cn('size-1.5 shrink-0 rounded-full', DOT[cell.status])} />
            <span className="shrink-0">{label}</span>
            <span className="min-w-0 flex-1 truncate text-left text-xs text-muted-foreground">{status}</span>
            <span className="w-[3ch] shrink-0 truncate text-right text-xs tabular-nums text-muted-foreground">{count || null}</span>
          </ToggleGroupItem>
        )
      })}
    </ToggleGroup>
  )
}

/** The candidates of the picked cell, best first, as big looping tiles. */
function Wall({ pid, cell, refView, title, prerequisite, onDelete, deleting }: {
  pid: string; cell: Cell; refView: { id: number; rev?: number | string } | null; title: string
  prerequisite: { title: string; action: { label: string; go: () => void } | null } | null
  onDelete: (cid: number) => void; deleting: boolean
}) {
  const [ordering, setOrdering] = useState<number | null>(null)   // the candidate whose frame order is being edited
  const { data: gens = [] } = useGenerations(pid)
  const cellGens = gens.filter(g => g.spec_ids?.includes(cell.spec_id) ?? g.spec_id === cell.spec_id)
  const pending = cellGens.filter(g => g.status === 'queued' || g.status === 'running')
  // a video job that failed stays on the wall (its error says which step and why) until a later draw of this cell finishes; drawn ones fail quietly as before
  const lastDone = Math.max(0, ...cellGens.filter(g => g.status === 'done').map(g => g.id))
  const failedFlow = cellGens.filter(g => g.status === 'failed' && g.progress?.stages && g.id > lastDone).slice(0, 3)
  const ask = useConfirm()
  // a retried conversion that fails again must say so, not quietly return to the same card
  const retried = useRef(new Map<number, boolean>())   // gen id -> seen running since the retry
  useEffect(() => {
    for (const [id, seen] of retried.current) {
      const g = gens.find(x => x.id === id)
      if (!g) continue
      if (g.status === 'queued' || g.status === 'running') retried.current.set(id, true)
      else if (seen && g.status === 'failed') { retried.current.delete(id); notify.fail(`#${id} 仍然失败`, failReason(g.error, !!g.has_video).long) }
      else if (seen) retried.current.delete(id)
    }
  }, [gens])
  const giveUp = async (id: number) => {
    if (await ask({ title: `放弃 #${id}？`, description: '这条失败记录会从列表移除；已下载的视频文件仍留在磁盘上。', confirmLabel: '放弃', danger: true })) m.dismissGen.mutate(id)
  }
  const { data: cands } = useCandidates(pid, cell.spec_id, pending.length > 0)
  const { data: spec } = useSpec(pid, cell.spec_id)
  const { data: status } = useStatus()
  const m = useSpecMutations(pid, cell.spec_id)
  const br = useBranching()   // which candidate's branch panel is open
  const sorted = [...(cands ?? [])].sort((a, b) => rank(a) - rank(b) || b.id - a.id)
  if (!sorted.length && !pending.length && !failedFlow.length) {
    if (prerequisite) {
      return <EmptyState title={prerequisite.title} icon={<LockKeyholeIcon className="size-8 text-muted-foreground" />}
        action={prerequisite.action && <Button onClick={prerequisite.action.go}>{prerequisite.action.label}</Button>} />
    }
    if (cands) return <EmptyState title="暂无候选" hint="从右下角生成。" />
  }
  // a candidate drawn as one change to another hangs under that one (shared with the other steps: components/branching.tsx)
  const ids = new Set(sorted.map(c => c.id))
  const parentOf = (c: Candidate) => c.origin?.edit_of ?? null
  const roots = sorted.filter(c => !ids.has(parentOf(c) ?? -1))
  const tileOf = (c: Candidate) => (
    <CandidateTile key={c.id} pid={pid} cand={c} onDelete={() => onDelete(c.id)} deleting={deleting} editing={br.isOpen(c.id)} onToggleEdit={() => br.toggle(c.id)} ms={spec?.clip_def?.ms ?? 120} tags={status?.reject_tags ?? []} m={m} refView={refView}
      onEdit={() => setOrdering(c.id)} />
  )
  const branchOf = (c: Candidate, cls?: string): ReactNode => (
    <EditBranches className={cls}
      queued={pending.filter(g => g.edit_of === c.id).map(g => ({ key: g.id, source: c.id, gen: g }))}
      made={sorted.filter(x => parentOf(x) === c.id).map(x => ({ key: x.id, source: c.id, node: tileOf(x), below: branchOf(x) }))} />
  )
  return (
    <section className={stack('sm')} aria-label={`${title}的候选`} data-testid="cell-candidates">
      <div className={row('sm', { align: 'baseline' })}>
        <h2 className="text-sm font-medium">候选</h2>
        <Muted>{title}</Muted>
      </div>
      <Links className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,16rem),1fr))] gap-4">
        {groupInFlight(pending.filter(g => g.edit_of == null)).map(set => <InFlight key={set[0].id} gens={set} className="aspect-square" />)}
        {failedFlow.map(g => (
          <div key={g.id} className={cn(stack('xs'), 'relative aspect-square justify-center rounded-lg border-2 border-dashed bg-stage p-3 text-xs text-white/80', g.has_video ? 'border-warn/60' : 'border-fail/60')} data-testid={g.engine === 'flow_image' ? 'flow-image-failed' : 'video-failed'}>
            <span className={cn('font-medium', g.has_video ? 'text-warn' : 'text-fail')}>#{g.id} · {g.engine === 'flow_image' ? 'Flow 生图失败' : g.has_video ? '视频已生成' : '视频没生成'}</span>
            <span>{failReason(g.error, !!g.has_video, g.engine === 'flow_image').long}</span>
            <span className="opacity-60">{g.engine === 'flow_image' ? g.recovery_mode === 'latest' ? '没有可用的图片清单，会取回 Flow 项目最新图片供你检查；不会再次生成。' : '从 Flow 项目重取这次生成的图片；不会再次生成，取回后放到候选区供你检查。' : g.has_video ? '可播放，或用现有视频继续处理；不会重新生成。' : `停在「${g.progress?.stages?.find(s => s.key === g.progress?.stage)?.label ?? '开始前'}」；再抽一次重试。`}</span>
            <div className={cn(row('xs', { align: 'center' }), 'flex-wrap')}>
              {g.has_video && <VideoChip pid={pid} gid={g.id} title={`任务 #${g.id}`} label="播放视频" />}
              {g.has_video && <Button size="sm" variant="outline" disabled={m.reprocessVideo.isPending} onClick={() => { retried.current.set(g.id, false); m.reprocessVideo.mutate(g.id) }}>
                {m.reprocessVideo.isPending && <Spinner className="mr-1.5" />}继续处理
              </Button>}
              {g.engine === 'flow_image' && g.recoverable && <Button size="sm" variant="outline" disabled={m.recoverFlowImage.isPending} onClick={() => m.recoverFlowImage.mutate(g.id)}>
                {m.recoverFlowImage.isPending ? <Spinner className="mr-1.5" /> : <RotateCwIcon data-icon="inline-start" />}重取结果
              </Button>}
              <Button size="sm" variant="ghost" disabled={m.dismissGen.isPending} onClick={() => giveUp(g.id)}>放弃</Button>
            </div>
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
function CandidateTile({ pid, cand, refView, onDelete, deleting, ms, tags, m, onEdit, editing, onToggleEdit }: {
  pid: string; refView: { id: number; rev?: number | string } | null; cand: Candidate; onDelete: () => void; deleting: boolean; editing: boolean; onToggleEdit: () => void; ms: number; tags: string[]; m: ReturnType<typeof useSpecMutations>; onEdit: () => void
}) {
  const shown = useFrames(pid, cand, frameBust(cand))
  const [comparing, setComparing] = useState(false)
  // quick size fix (the playtest step's 胖瘦 / 高矮 / 左右移动, here on the candidate): the same edit on every frame, kept in the candidate's per-frame edits
  const [fix, setFix] = useState<{ sw: number; sh: number; dx: number } | null>(null)
  const orig = useFrames(pid, fix ? cand : null, `${frameBust(cand)}-ed`, cand.edits ? 'frames_orig' : 'frames')   // the untouched frames: loaded only while the panel is open
  const fixEdits = useMemo(() => {
    if (!fix || !orig.length) return null
    const w = frameW(orig[0]), h = frameH(orig[0])
    const out: Record<string, typeof EMPTY_EDIT> = {}
    orig.forEach((_, i) => {
      const had = cand.edits?.[String(i + 1)] ?? EMPTY_EDIT
      const next = rebaseMarks(had, { ...had, sw: fix.sw, sh: fix.sh, dx: fix.dx }, w, h)
      if (next.sw === 100) delete next.sw
      if (next.sh === 100) delete next.sh
      if (!isEmptyEdit(next)) out[String(i + 1)] = next
    })
    return out
  }, [fix, orig, cand.edits])
  const frames = useMemo(() => (fixEdits ? orig.map((f, i) => applyEdit(f, fixEdits[String(i + 1)])) : shown), [fixEdits, orig, shown])
  const openFix = () => { const e = cand.edits?.['1']; setFix({ sw: e?.sw ?? 100, sh: e?.sh ?? 100, dx: e?.dx ?? 0 }) }
  const saveFix = () => {
    if (!fixEdits || !cand.play_order) return
    m.setOrder.mutate({ cid: cand.id, order: cand.play_order, durations: cand.play_ms ?? undefined, edits: Object.keys(fixEdits).length ? fixEdits : cand.edits ? {} : undefined }, { onSuccess: () => setFix(null) })
  }
  const mirrored = shown.length > 0 && shown.every((_, i) => cand.edits?.[String(i + 1)]?.flip)
  const mirrorFrames = () => {
    if (!cand.play_order || !shown.length) return
    const edits: NonNullable<Candidate['edits']> = {}
    shown.forEach((frame, i) => {
      const key = String(i + 1)
      const previous = cand.edits?.[key] ?? EMPTY_EDIT
      const width = frameW(frame)
      const next = {
        ...previous, flip: !previous.flip, dx: -previous.dx,
        erase: previous.erase.map(([x, y]): [number, number] => [width - 1 - x, y]),
        paint: previous.paint?.map(([x, y, color]): [number, number, string] => [width - 1 - x, y, color]),
      }
      if (!isEmptyEdit(next)) edits[key] = next
    })
    m.setOrder.mutate({ cid: cand.id, order: cand.play_order, durations: cand.play_ms ?? undefined, edits })
  }
  const refFrames = useFramesById(pid, refView ? refView.id : null, 1, String(refView?.rev ?? ''))
  const stage = useMemo<Stage>(() => ({ ...STAGE_FIGURE, mark: refFrames[0] ? opaqueBox(refFrames[0])?.height : undefined }), [refFrames])
  // one click: scale the whole clip in proportion so its tallest frame is as tall as the reference (the same two numbers the dialog's summary compares)
  const tallest = (fs: typeof frames) => Math.max(0, ...fs.map(f => opaqueBox(f)?.height ?? 0))
  const refH = useMemo(() => tallest(refFrames), [refFrames])
  const curH = useMemo(() => tallest(frames), [frames])
  const fitToRef = () => setFix(f => {
    if (!f || !refH || !curH) return f
    const k = refH / curH
    const cl = (v: number) => Math.min(150, Math.max(50, Math.round(v)))
    return { ...f, sw: cl(f.sw * k), sh: cl(f.sh * k) }
  })
  const [rejecting, setRejecting] = useState(false)
  const [reasons, setReasons] = useState<string[]>([])
  const [picking, setPicking] = useState(false)   // the hand loop picker
  const [showRaw, setShowRaw] = useState(false)
  const imageEngine = cand.engine === 'nanobanana' || cand.engine === 'flow_image' ? cand.engine : null
  const openRaw = () => setShowRaw(true)
  const reprocessing = !!cand.busy || m.reprocess.isPending || m.setLoop.isPending   // the conversion runs in the backend and its state is in the database: it survives a reload
  const wasBusy = useRef(false)
  useEffect(() => {
    if (wasBusy.current && !cand.busy) (cand.report?.overall === 'fail' || cand.status === 'error' ? notify.warn : notify.ok)(`#${cand.id} 转换完成`, cand.status === 'error' ? '转换出错，看卡片上的提示。' : cand.report?.overall === 'fail' ? '还有没通过的检查，看卡片下面的标签。' : '帧和检查结果都已更新。')
    wasBusy.current = !!cand.busy
  }, [cand.busy, cand.id, cand.report, cand.status])
  const r = cand.report
  const processing = !r
  const failed = cand.status === 'error'
  const approved = cand.status === 'approved'
  return (
    <Branchable open={editing} data-testid="candidate-tile" data-status={cand.status}
      panel={<EditPanel title={`在 #${cand.id} 上继续`} placeholder="想改哪一处？如：腰带换成红色" hint="全新会话：只以这一张为参考。" busy={m.drawEdits.isPending}
        onSubmit={change => m.drawEdits.mutate({ cid: cand.id, change, n: 2 })} onClose={onToggleEdit} />}>
      <div {...branchFrom(cand.id)} className={cn(STAGE_TILE, cand.status === 'rejected' && 'opacity-40')}>
        {processing && <span className="flex items-center text-xs text-white/60"><Spinner className="mr-1.5" />转换中</span>}
        {failed && <span className="px-3 text-center text-xs text-white/70">{r?.error}</span>}
        {!processing && !failed && cand.play_order && <PixelPlayer frames={frames} order={cand.play_order} ms={ms} durations={cand.play_ms} zoom={3} stage={stage} className="absolute inset-0 size-full object-contain p-1.5" />}
        {reprocessing && <span className="absolute inset-0 flex items-center justify-center bg-black/55 text-xs text-white"><Spinner className="mr-1.5" />{cand.engine === 'video' ? '正在从视频重新转帧…' : '正在重新转像素…'}</span>}
        {approved && <Ring className="ring-pass" />}
        <div className={cn(CHIP, 'left-2 top-2')}>
          <span className="px-1.5 text-xs">#{cand.id}</span>
          <OriginButton origin={cand.origin} title={`候选 #${cand.id}`} />
          {cand.engine === 'video' && <VideoChip pid={pid} gid={cand.generation_id} title={`候选 #${cand.id}`} />}
          {imageEngine && <Badge variant="outline" render={<Press onClick={openRaw} />}
            title="查看原始返图" aria-label={`${ENGINE_LABEL[imageEngine]} · 查看原始返图`}
            className="mr-1 border-white/40 text-[10px] font-normal text-white hover:button-surface hover:bg-white/15" data-testid="engine-badge">{ENGINE_LABEL[imageEngine]}</Badge>}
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
            {!failed && <Button size="icon-sm" variant="ghost" aria-label="对比尺寸" title="和采用的参考图放在同一条地平线上比大小，也可以在这里调胖瘦 / 高矮 / 左右" onClick={() => { setComparing(true); if (cand.play_order) openFix() }}><RulerIcon /></Button>}
            {!failed && <Button size="icon-sm" variant="ghost" aria-label="帧序" title="调帧序" onClick={onEdit}><PencilIcon /></Button>}
            {!failed && <Button size="icon-sm" variant={mirrored ? 'secondary' : 'ghost'} aria-label="水平镜像" aria-pressed={mirrored} title="水平镜像整组动画，再点一次翻回" disabled={!shown.length || reprocessing || m.setOrder.isPending || comparing} onClick={mirrorFrames}><FlipHorizontalIcon /></Button>}
            {!failed && <EditToggle active={editing} onClick={onToggleEdit} />}
            <DropdownMenu>
              <DropdownMenuTrigger render={<Button size="icon-sm" variant="ghost" aria-label="更多操作" title="更多操作" disabled={reprocessing} />}>{reprocessing ? <Spinner /> : <MoreHorizontalIcon />}</DropdownMenuTrigger>
              <DropdownMenuContent align="start" side="top" className="min-w-40">
                {!imageEngine && cand.engine !== 'video' && <DropdownMenuItem onClick={openRaw}><ImageIcon />查看原始返图</DropdownMenuItem>}
                <DropdownMenuItem title={cand.engine === 'video' ? '不重新生成视频，用当前算法把这段视频再转一次帧，不花点数' : '不重画，用当前算法把这张原图再转一次'} onClick={() => m.reprocess.mutate(cand.id)}>
                  <Grid3x3Icon />重新转像素
                </DropdownMenuItem>
                {!failed && cand.engine === 'video' && <DropdownMenuItem title="自动找的循环不对时，自己在视频里选一段" onClick={() => setPicking(true)}><RepeatIcon />手动选循环段</DropdownMenuItem>}
              </DropdownMenuContent>
            </DropdownMenu>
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
                onClick={() => m.redrawRow.mutate({ cid: cand.id, row: i })}>
                <RotateCwIcon data-icon="inline-start" />{empty ? `第 ${i + 1} 排没画出来，重画` : `重画第 ${i + 1} 排`}
              </Button>
            )
          })}
        </div>
      )}
      {r?.overall && (
        <div className={row('xs', { wrap: true, align: 'center' })}>
          <VerdictBadge v={r.overall}>{VERDICT_TEXT[r.overall]}</VerdictBadge>
          {r.gates && Object.entries(r.gates).filter(([, g]) => g.verdict !== 'pass' && g.verdict !== 'skip').map(([k, g]) => (
            <VerdictBadge key={k} v={g.verdict as Verdict} detail={JSON.stringify(g, null, 1)}>{GATE_LABEL[k] ?? k}</VerdictBadge>
          ))}
          <PassedGates gates={r.gates} />
        </div>
      )}
      <GateIssues report={r} />
      {showRaw && <ImageZoom zoom={{ src: api.file(pid, cand.id, 'raw.png'), title: `候选 #${cand.id} · 原始返图` }} onClose={() => setShowRaw(false)} />}
      {cand.engine === 'video' && <LoopPickerDialog open={picking} onClose={() => setPicking(false)} pid={pid} cid={cand.id} onApply={pick => m.setLoop.mutateAsync({ cid: cand.id, pick })} />}
      <SizeCompareDialog open={comparing} onClose={() => { setComparing(false); setFix(null) }} title={`#${cand.id} 和采用的参考图比大小`} band={(r?.gates?.G6_size?.band as [number, number] | undefined) ?? null}
        items={[{ label: '参考', frames: refFrames, color: '#7dd3fc' }, { label: `#${cand.id}`, frames, order: cand.play_order ?? undefined, ms, color: '#fbbf24' }].filter(i => i.frames.length)}
        footer={fix && (
          <div className={stack('xs')} data-testid="quick-fix">
            <ScaleControls sw={fix.sw} sh={fix.sh} label="胖瘦 / 高矮（所有帧一起，上面的图同步变化）" onChange={(k, v) => setFix(f => f && { ...f, [k]: v })} onChangePair={(sw, sh) => setFix(f => f && { ...f, sw, sh })} />
            <div className={row('xs', { align: 'center' })}>
              <span className="text-xs font-medium">左右移动</span>
              <Button size="icon-sm" variant="secondary" aria-label="左移 1 像素" onClick={() => setFix(f => f && { ...f, dx: Math.max(-40, f.dx - 1) })}><ArrowLeftIcon /></Button>
              <span className="w-16 text-center text-xs tabular-nums">{fix.dx > 0 ? '右' : fix.dx < 0 ? '左' : ''} {Math.abs(fix.dx)} px</span>
              <Button size="icon-sm" variant="secondary" aria-label="右移 1 像素" onClick={() => setFix(f => f && { ...f, dx: Math.min(40, f.dx + 1) })}><ArrowRightIcon /></Button>
              <Button size="sm" variant="outline" className="ml-auto" disabled={!refH || !curH || Math.abs(refH / curH - 1) < .02} onClick={fitToRef}
                title="宽和高一起按同一个比例缩，让最高的一帧和参考一样高">拉回参考高度</Button>
            </div>
          </div>
        )}
        actions={fix && <>
          <Button size="sm" variant="ghost" onClick={() => { setComparing(false); setFix(null) }}>取消</Button>
          <Button size="sm" disabled={!fixEdits || m.setOrder.isPending} onClick={() => { saveFix(); setComparing(false) }}>{m.setOrder.isPending && <Spinner className="mr-1.5" />}保存</Button>
        </>} />
      {cand.reject_reasons?.length ? <p className="text-[11px] text-fail">淘汰原因：{cand.reject_reasons.join('、')}</p> : null}
    </Branchable>
  )
}

/** The checks that passed, folded into one chip ("11 项通过"); a click lists them so nothing is hidden for good. */
function PassedGates({ gates }: { gates?: Record<string, { verdict: string }> }) {
  const [open, setOpen] = useState(false)
  const ok = Object.entries(gates ?? {}).filter(([, g]) => g.verdict === 'pass')
  if (!ok.length) return null
  return (
    <>
      <Button size="xs" variant="ghost" className="text-pass" aria-expanded={open} onClick={() => setOpen(o => !o)} title="点开看通过了哪些">{ok.length} 项通过{open ? ' ▴' : ' ▾'}</Button>
      {open && ok.map(([k, g]) => <VerdictBadge key={k} v={g.verdict as Verdict}>{GATE_LABEL[k] ?? k}</VerdictBadge>)}
    </>
  )
}

/** Wall order: approved first, then pass / warn / fail pending, errors, rejected last. */
function rank(c: Candidate) {
  if (c.status === 'approved') return 0
  if (c.status === 'rejected') return 9
  if (c.status === 'error') return 8
  return { pass: 1, warn: 2, fail: 3, skip: 4 }[c.report?.overall ?? 'skip'] ?? 5
}
