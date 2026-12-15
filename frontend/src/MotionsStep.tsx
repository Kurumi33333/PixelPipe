// The motions step (handbook §59.61), same bones as the design step: a rail of clips on the left (with one dot per editable
// direction), a direction switcher, and the picked direction's looping candidates. Drawing is the floating
// "抽 N 张" over the bottom-right corner. Adopting stays on the cell; the user picks the next one.
import { ChevronDownIcon, DicesIcon, LockKeyholeIcon, HandIcon, RotateCwIcon } from 'lucide-react'
import { EmptyState } from '@/components/states'
import { Fragment, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { InFlight, groupInFlight } from '@/components/draw-progress'
import { VideoChip } from '@/components/video-preview'
import { DrawControls, DrawSourceSwitch, FlowImageSettings } from '@/components/draw-controls'
import { useMotionDraw } from '@/hooks/use-motion-draw'
import { Muted, row, stack } from '@/components/layout'
import { EditBranches, useBranching } from '@/components/branching'
import { Links } from '@/components/links'
import { Press } from '@/components/press'
import { Ring } from '@/components/tile'
import { PurgeRejected } from '@/components/delete-rejected'
import { Workspace } from '@/components/workspace'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { DropdownMenu, DropdownMenuContent, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { api, CELL_LABEL, DIR_SHORT, type Candidate, type Cell, type CellStatus, type CharacterDetail, type VideoResolution } from './api'
import { failReason } from './videoFail'
import { useConfirm } from '@/components/confirm'
import { notify } from '@/lib/notify'
import { adoptedView, MotionRefs } from './MotionRefs'
import { useCharacterMutations, useCandidates, useGenerations, useSpec, useSpecMutations, useDeleteRejected, useStatus } from './queries'
import { OrderDialog } from '@/components/order-dialog'
import { CandidateTile } from './MotionCandidate'

const DIR_ORDER = ['s', 'w', 'n']
const VIDEO_RESOLUTIONS = ['360p', '720p'] satisfies VideoResolution[]

const DOT: Record<CellStatus, string> = {
  empty: 'bg-muted-foreground/30', drawing: 'bg-primary animate-pulse', review: 'bg-warn', rework: 'bg-fail', approved: 'bg-pass', failed: 'bg-fail',
}

export function MotionsStep({ pid, ch, focusTarget, onGoViews, onGoSheet }: { pid: string; ch: CharacterDetail; focusTarget?: number; onGoViews: () => void; onGoSheet: () => void }) {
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
  const [picked, setPicked] = useState<number | null>(focusTarget ?? null)
  useEffect(() => { if (focusTarget != null) setPicked(focusTarget) }, [focusTarget])
  const cell = motions.find(c => c.spec_id === picked) ?? firstOpen(motions) ?? motions[0] ?? null
  const clip = cell?.clip ?? clips[0]
  const directions = motions.filter(c => c.clip === clip)
  const reference = cell && adoptedView(ch, cell)

  const del = useDeleteRejected(pid, ch.id)
  const rejectedCount = motions.reduce((n, c) => n + c.rejected, 0)
  const purge = <PurgeRejected count={rejectedCount} step="动作" busy={del.purge.isPending} onConfirm={() => del.purge.mutate('motions')} />
  const {
    vid, flowImage, needsSource, source, changeSource, resolution, setResolution, guide, changeGuide,
    flowImageOptions, setFlowImageOptions, status, singleCost, blocked, ready, all, others, controls: draw,
  } = useMotionDraw(pid, ch, motions, directions, cell)

  // the cell on screen stays put once shown: adopting a candidate never moves the page to another cell (§85)
  useEffect(() => { if (picked == null && cell) setPicked(cell.spec_id) }, [picked, cell])

  const rail = (
    <div className={cn(stack('xs'), 'min-h-0 w-44 shrink-0 border-r pr-3')} data-testid="motion-rail">
      <div className={row('xs', { align: 'center' })}>
        <Muted size="sm" className="flex-1">动作</Muted>
        {purge}
        <GripPicker pid={pid} ch={ch} />
        <Button size="icon-sm" variant="ghost" aria-label="批量生成可用动作" title={`批量生成可用动作（${all.label}）${all.lowBalance ? '：积分不够' : ''}`}
          disabled={all.disabled} onClick={all.submit}><DicesIcon /></Button>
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
  const prerequisite = cell && !ready ? (vid && start === 'view') || cell.still ? {
    title: '先采用一张设计稿',
    action: { label: '前往设计稿', go: onGoSheet },
  } : {
    title: start === 'view' ? `先采用${directionName}的${startName}` : `先采用${startName}的正面、左侧和背面`,
    action: startCell ? { label: `前往${startName}`, go: () => setPicked(startCell.spec_id) }
      : start === 'view' && ch.cells.some(c => c.clip === 'view' && c.direction === cell.direction)
        ? { label: '前往四面', go: onGoViews } : null,
  } : null
  const sourceRev = ch.cells.filter(c => c.clip === start).map(c => `${c.show_candidate?.id}-${c.show_candidate?.rev}`).join('_')
  const videoSheet = vid && cell && start !== 'view' && ready ? api.videoReference(pid, cell.spec_id, sourceRev)
    : (vid || cell?.still) && ch.sheet_id != null && start === 'view' ? api.sheetImage(pid, ch.sheet_id) : undefined
  const frameCount = cell?.flow_image_guide?.layout.reduce((cols, rows) => cols * rows)
  const controls = cell && (
    <DrawControls {...draw}
      reference={!prerequisite && !needsSource && <MotionRefs pid={pid} cell={cell} reference={reference} guide={guide} onGuide={changeGuide} video={vid} flowImage={flowImage} videoSheet={videoSheet}
        directionLabel={start === 'view' ? directionName : `${directionName}${startName}`} />}
      engine={cell.still ? 'Codex' : <DrawSourceSwitch flowImage={!!cell.flow_image_guide}
        value={source === 'image' ? 'codex' : source} onChange={changeSource} />}
      settings={!cell.still && (flowImage
        ? <FlowImageSettings value={flowImageOptions} onChange={setFlowImageOptions} catalog={status?.flow_image_catalog} />
        : vid ? (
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
        ) : null)}
      hint={blocked ? <span className="text-warn">{blocked}</span> : [
        vid ? `约 ${singleCost} 积分 · 三向` : cell.still ? '每组三面姿势' : flowImage ? `每张 ${frameCount} 帧` : null,
        status?.queue && `队列 ${status.queue}`,
      ].filter(Boolean).join(' · ')}
    />
  )

  return (
    <Workspace rail={rail} contentClassName="pb-32" floating={controls} data-testid="motions-step">
      {cell ? (
        <div className={cn(stack('md'), 'min-w-0 flex-1')} data-testid="motions-family">
          <section className={stack('xs')} aria-label={`${ch.clip_labels[clip] ?? clip}的方向`}>
            <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
              <h2 className="text-sm font-medium" data-testid="active-cell">{ch.clip_labels[clip] ?? clip}</h2>
              {others && <Button size="sm" variant="ghost" disabled={others.disabled} onClick={others.submit}>
                <DicesIcon data-icon="inline-start" />生成可用方向（{others.label}）
              </Button>}
            </div>
            <MotionDirections cells={directions} specId={cell.spec_id} onPick={setPicked} />
          </section>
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
    <CandidateTile key={c.id} pid={pid} cand={c} onDelete={() => onDelete(c.id)} deleting={deleting} editing={br.isOpen(c.id)} onToggleEdit={() => br.toggle(c.id)} onCloseEdit={() => br.close(c.id)} ms={spec?.clip_def?.ms ?? 120} tags={status?.reject_tags ?? []} m={m} refView={refView}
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

/** Wall order: approved first, then pass / warn / fail pending, errors, rejected last. */
function rank(c: Candidate) {
  if (c.status === 'approved') return 0
  if (c.status === 'rejected') return 9
  if (c.status === 'error') return 8
  return { pass: 1, warn: 2, fail: 3, skip: 4 }[c.report?.overall ?? 'skip'] ?? 5
}
