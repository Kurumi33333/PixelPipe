// The four-views step (handbook §59.61), the design step's workbench again: the adopted four are the rail on the left (like the rail of
// sheets), the approved design sheet is the reference pinned top-left, and every drawn set (one draw = all four views, cut apart) is a
// row of four big tiles on the right, joined to the reference by a curve. Drawing is the floating "抽 N 组" over the bottom-right corner.
import { CheckIcon, ImageOffIcon, PencilIcon, RotateCwIcon, XIcon } from 'lucide-react'
import { EmptyState, ErrorState } from '@/components/states'
import { motion } from 'motion/react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Branchable, EditBranches, GLIDE, branchFrom, useBranching } from '@/components/branching'
import { EditPanel } from '@/components/edit-change'
import { DrawControls, useDrawCount } from '@/components/draw-controls'
import { InFlight } from '@/components/draw-progress'
import { Links } from '@/components/links'
import { OriginButton } from '@/components/origin-button'
import { Press } from '@/components/press'
import { Muted, row, stack } from '@/components/layout'
import { DropdownMenuItem } from '@/components/ui/dropdown-menu'
import { AdjustMenu, CandidateBar, CHIP, Ring, STAGE_TILE } from '@/components/tile'
import { DeleteOne, PurgeRejected } from '@/components/delete-rejected'
import { Workspace } from '@/components/workspace'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { DIR_SHORT, api, type Candidate, type Cell, type CharacterDetail, type ViewSet } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { Tip } from '@/components/tip'
import { PixelEditDialog } from './PixelEditPage'
import { PixelPlayer, frameBust, useFramesById } from './pixel'
import { useCharacterMutations, useDeleteRejected, useGenerations, useSpecMutations, useStatus, useViewSets } from './queries'

const VIEW_ORDER = ['s', 'w', 'n']   // left to right in a drawn row
const COLS = 'grid grid-cols-[repeat(auto-fit,minmax(7.5rem,1fr))] gap-4'
const DRAW_ERRORS: Partial<Record<string, string>> = {
  timeout: '生图等待超时，未收到图片',
  no_image: '生图工具没有返回图片',
  failed: '生成失败，未得到四面图',
  skipped: '生成任务未执行',
}

export function ViewsStep({ pid, ch, focusTarget, onAdopted, onGoSheet }: { pid: string; ch: CharacterDetail; focusTarget?: string; onAdopted: () => void; onGoSheet: () => void }) {
  const views = VIEW_ORDER.map(d => ch.cells.find(c => c.clip === 'view' && c.direction === d)).filter((c): c is Cell => !!c)
  const ready = views.some(c => c.ready)
  // what is being drawn: whole rows (hung on the first view) and one-picture edits (each knows the cut it was drawn from)
  const { data: gens = [] } = useGenerations(pid)
  const specIds = new Set(views.map(c => c.spec_id))
  const viewJobs = gens.filter(g => specIds.has(g.spec_id))
  const drawing = viewJobs.filter(g => g.status === 'queued' || g.status === 'running')
  const pending = drawing.filter(g => g.edit_of == null).length
  const { data: sets, refetch } = useViewSets(pid, ch.id, drawing.length > 0)
  const lastSet = Math.max(0, ...(sets ?? []).filter(s => s.edit_of == null).map(s => s.generation_id))
  const failedDraw = pending ? undefined : viewJobs.find(g =>
    g.id > lastSet && g.edit_of == null && DRAW_ERRORS[g.status] != null)
  // the generation turns "done" a moment before its cuts are written: look again just after the last one finishes
  const wasDrawing = useRef(false)
  useEffect(() => {
    if (wasDrawing.current && !drawing.length) { const t = [setTimeout(refetch, 800), setTimeout(refetch, 3000)]; return () => t.forEach(clearTimeout) }
    wasDrawing.current = drawing.length > 0
  }, [drawing.length, refetch])
  const cm = useCharacterMutations(pid, ch.id)
  const m = useSpecMutations(pid, views[0]?.spec_id ?? 0)   // any editable view draws the whole row
  const { data: status } = useStatus()
  const [n, step] = useDrawCount('pixelpipe.viewDrawN')
  // a direction that already has its face: the other sets' tiles for it step back (still clickable) so attention stays on what is open
  const done = new Set(views.filter(c => c.status === 'approved').map(c => c.direction))
  const br = useBranching()   // which cut's branch panel is open
  const del = useDeleteRejected(pid, ch.id)
  const rejectedCount = (sets ?? []).reduce((n, s) => n + Object.values(s.views).filter(c => c.status === 'rejected').length, 0)
  const [focus, setFocus] = useState<string | null>(focusTarget ?? null)   // the direction picked in the rail: it is marked in every drawn set
  useEffect(() => { if (focusTarget != null) setFocus(focusTarget) }, [focusTarget])

  const rejectSet = async (cuts: Candidate[]) => {
    const ids = cuts.filter(c => c.status === 'pending').map(c => c.id)
    await Promise.all(ids.map(cid => m.reject.mutateAsync({ cid, reasons: [], quiet: true })))
    m.withUndo(`已淘汰这组（${ids.length} 面）`, () => ids.forEach(cid => m.unreject.mutate(cid)))
  }

  const controls = (
    <DrawControls n={n} step={step} unit="组" busy={m.draw.isPending}
      reference={ch.sheet_id && <Muted size="sm">设计稿 #{ch.sheet_id}</Muted>} hint={status?.queue ? `队列 ${status.queue}` : null} onDraw={() => m.draw.mutate({ n })} />
  )

  const rail = (
    <div className={cn(stack('xs'), 'min-h-0 w-36 shrink-0 border-r pr-3')} data-testid="views-rail">
      <div className={row('xs', { align: 'baseline' })}>
        <Muted size="sm" className="flex-1">采用的四面</Muted>
        <Muted className="tabular-nums">{views.filter(c => c.status === 'approved').length}/{views.length}</Muted>
        <PurgeRejected count={rejectedCount} step="四面" busy={del.purge.isPending} onConfirm={() => del.purge.mutate('views')} />
      </div>
      <div className={cn(stack('sm'), 'min-h-0 flex-1 overflow-y-auto pb-8 pt-1')}>
        {views.map(c => <AdoptedTile key={c.spec_id} pid={pid} cell={c} active={focus === c.direction} onPick={() => setFocus(focus === c.direction ? null : c.direction)} />)}
      </div>
    </div>
  )

  const tile = (c: Candidate, d: string) => (
    <CutTile key={d} pid={pid} cand={c} dir={d} focus={focus} settled={done.has(d)} onApprove={() => m.approve.mutate(c.id)} busy={m.drawEdits.isPending} onDelete={() => del.one.mutate(c.id)} deleting={del.one.isPending}
      editing={br.isOpen(c.id)} onToggleEdit={() => br.toggle(c.id)} onCloseEdit={() => br.close(c.id)} onEdit={change => m.drawEdits.mutateAsync({ cid: c.id, change, n: 2 })} />
  )
  // what was made from one picture of a set hangs under that set (shared with the other steps: components/branching.tsx)
  const branch = (s: ViewSet): ReactNode => {
    const ids = Object.values(s.views).map(c => c.id)
    return (
      <EditBranches
        queued={drawing.filter(g => g.edit_of != null && ids.includes(g.edit_of)).map(g => ({ key: g.id, source: g.edit_of as number, gen: g }))}
        made={(sets ?? []).filter(x => x.edit_of != null && ids.includes(x.edit_of)).map(x => {
          const d = Object.keys(x.views)[0]
          const c = x.views[d]
          return {
            key: x.key, source: x.edit_of as number, below: branch(x),
            node: (
              <div className={stack('xs')}>
                {tile(c, d)}
                <div className={row('xs', { align: 'center' })}>
                  <Muted className="min-w-0 flex-1 truncate" title={x.edit_change ?? ''}>改：{x.edit_change}</Muted>
                  <Button size="icon-sm" variant="ghost" className="text-fail" aria-label="淘汰这张修改稿" disabled={c.status !== 'pending'} onClick={() => rejectSet([c])}><XIcon /></Button>
                </div>
              </div>
            ),
          }
        })} />
    )
  }

  return (
    <Workspace rail={ready ? rail : undefined} floating={ready ? controls : undefined} data-testid="views-step">
      {!ready
        ? <EmptyState title="先采用一张设计稿" hint="四面图使用已采用的设计稿作参考。"
            icon={<ImageOffIcon className="size-8 text-muted-foreground" />}
            action={<Button onClick={onGoSheet}>前往设计稿</Button>} />
        : (
          // the design sheet is the reference every set descends from: small, pinned top-left, joined to each set by a curve
          <Links className="grid grid-cols-[14rem_minmax(0,1fr)] items-start gap-x-16" data-testid="views-family">
            <div className={cn(stack('sm'), 'sticky top-0')}>
              <div data-from="down" style={{ backgroundColor: ch.sheets.find(s => s.id === ch.sheet_id)?.chroma_key }}
                className="relative aspect-[3/2] overflow-hidden rounded-md bg-sheet-key" data-testid="views-reference">
                {ch.sheet_id != null && <img src={api.sheetImage(pid, ch.sheet_id)} alt={`设计稿 #${ch.sheet_id}`} className="pixel size-full object-contain" />}
                <Ring className="ring-foreground" />
                <span className={cn(CHIP, 'left-1.5 top-1.5 px-1.5 text-xs')}>#{ch.sheet_id}</span>
                <span className={cn(CHIP, 'bottom-1.5 right-1.5 px-2 text-xs text-pass')}>已采用</span>
              </div>
              <Muted>每组生成正面、左侧和背面。右侧由左侧自动镜像。</Muted>
            </div>
            <div className={stack('xl')} aria-label="抽出的组">
              {drawing.filter(g => g.edit_of == null).map(g => <InFlight key={g.id} gens={[g]} data-to="down" className="min-h-40" />)}
              {failedDraw && (
                <ErrorState title={`四面图抽取未完成 #${failedDraw.id}`} error={failedDraw.error || DRAW_ERRORS[failedDraw.status]}
                  onRetry={() => m.draw.mutate({ n: 1 })} retrying={m.draw.isPending} />
              )}
              {sets && !sets.length && !pending && !failedDraw && (
                <EmptyState title="暂无四面图" hint="从右下角生成。" />
              )}
              {sets?.filter(s => s.edit_of == null).map((s, i, top) => {
                const cuts = VIEW_ORDER.map(d => s.views[d]).filter(Boolean)
                const all = cuts.length > 0 && cuts.every(c => c.status === 'approved')
                const dead = cuts.every(c => c.status === 'rejected' || c.status === 'error')
                return (
                  <motion.div key={s.key} layout="position" transition={GLIDE} className={stack('sm')} data-testid="view-set">
                    <div className={cn(stack('xs'), dead && 'opacity-50')}>
                      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
                        <div className={row('sm', { align: 'center' })}>
                          <span className="text-sm font-medium">第 {top.length - i} 组</span>
                          {s.engine === 'flow' && <Badge variant="outline" className="text-[10px] font-normal">Flow 生图</Badge>}
                          {all && <Badge variant="secondary" className="bg-pass/20 text-pass">已采用</Badge>}
                        </div>
                        <div className={row('xs')}>
                          <Button size="sm" disabled={all || dead || cm.approveSet.isPending} onClick={() => cm.approveSet.mutate(cuts[0].id, { onSuccess: onAdopted })}>
                            <CheckIcon data-icon="inline-start" />采用这组
                          </Button>
                          <Button size="sm" variant="ghost" disabled={m.draw.isPending} onClick={() => m.draw.mutate({ n: 1 })} title="按设计稿重新生成一组，消耗生成额度">
                            <RotateCwIcon data-icon="inline-start" />AI 重画一组
                          </Button>
                          <Button size="sm" variant="ghost" className="text-fail" disabled={!cuts.some(c => c.status === 'pending')} onClick={() => rejectSet(cuts)}>
                            <XIcon data-icon="inline-start" />淘汰这组
                          </Button>
                        </div>
                      </div>
                      <div data-to="down" className={COLS}>
                        {VIEW_ORDER.map(d => s.views[d] ? tile(s.views[d], d) : <div key={d} />)}
                      </div>
                    </div>
                    {branch(s)}
                  </motion.div>
                )
              })}
            </div>
          </Links>
        )}
    </Workspace>
  )
}

/** Hand pixel retouch (the pencil; the wand beside it is the AI "change one thing"). Costs no draws. */
function PixelEditLink({ pid, cand, editing, onToggleEdit }: { pid: string; cand: number; editing?: boolean; onToggleEdit?: () => void }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      {onToggleEdit ? (
        <AdjustMenu compact editing={!!editing} onToggleEdit={onToggleEdit}>
          <DropdownMenuItem data-testid="pixel-edit-link" onClick={() => setOpen(true)}><PencilIcon />像素精修</DropdownMenuItem>
        </AdjustMenu>
      ) : <Tip label="像素精修（手工，不花次数）" side="right"><Press onClick={() => setOpen(true)} aria-label="像素精修" data-testid="pixel-edit-link"
        className="inline-flex size-7 items-center justify-center rounded-md outline-none hover:bg-white/15 focus-visible:ring-2 focus-visible:ring-white [&_svg]:size-4"><PencilIcon /></Press></Tip>}
      <PixelEditDialog pid={pid} candId={cand} open={open} onClose={() => setOpen(false)} />
    </>
  )
}

function AdoptedTile({ pid, cell, active, onPick }: { pid: string; cell: Cell; active: boolean; onPick: () => void }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0, sc?.rev)
  const done = cell.status === 'approved'
  return (
    <div className="group relative shrink-0">
    <Press onClick={onPick} aria-pressed={active} aria-label={`${DIR_SHORT[cell.direction]}：${done ? '已采用' : '还没有'}，点一下在每组里标出这一面`}
      className={cn(STAGE_TILE, 'cursor-pointer', !done && 'border-2 border-dashed border-foreground/30')} data-testid="adopted-view" data-status={cell.status}>
      {sc?.play_order && frames.length
        ? <PixelPlayer frames={frames} order={sc.play_order} ms={1000} zoom={4} crop className="absolute inset-0 size-full object-contain p-1.5" />
        : <span className="text-xs text-white/40">还没有</span>}
      <Ring className={active ? 'ring-white' : done ? 'ring-pass/60' : 'ring-transparent'} />
      <span className={cn(CHIP, 'bottom-2 left-2 px-2 text-xs')}>{DIR_SHORT[cell.direction]}</span>
    </Press>
    {sc && done && <div className={cn(CHIP, 'right-2 top-2 opacity-0 transition-opacity focus-within:opacity-100 group-hover:opacity-100')}><PixelEditLink pid={pid} cand={sc.id} /></div>}
    </div>
  )
}

export function CutTile({ onReject, deciding, pid, cand, dir, focus, settled, busy, onDelete, deleting, editing, onToggleEdit, onCloseEdit, onApprove, onEdit }: {
  pid: string; cand: Candidate; dir: string; focus: string | null; settled: boolean; busy: boolean; onDelete?: () => void; deleting?: boolean; editing: boolean; onToggleEdit: () => void
  onReject?: () => void; deciding?: boolean
  onCloseEdit: () => void; onApprove: () => void; onEdit: (change: string) => Promise<unknown>
}) {
  const frames = useFramesById(pid, cand.report ? cand.id : null, 1, frameBust(cand))
  const v = cand.report?.overall
  const approved = cand.status === 'approved'
  return (
    <Branchable open={editing} className={cn('transition-opacity', settled && !approved && 'opacity-45 grayscale hover:opacity-100 hover:grayscale-0')}
      panel={<EditPanel title={`在${DIR_SHORT[dir]} #${cand.id} 上继续`} placeholder="想改哪一处？如：背包上补上卷轴" hint="全新会话：只参考这一面和设计稿，重画会消耗生成额度。" busy={busy} onSubmit={onEdit} onClose={onCloseEdit} />}>
      <CandidateBar>
        <div className={row('xs', { align: 'center' })}>
          <span className="text-xs font-medium">{DIR_SHORT[dir]}</span>
          <OriginButton origin={cand.origin} title={`${DIR_SHORT[dir]} · 候选 #${cand.id}`} />
        </div>
        {v && !approved && <VerdictBadge v={v}>{VERDICT_TEXT[v]}</VerdictBadge>}
      </CandidateBar>
      <div {...branchFrom(cand.id)} className={cn(STAGE_TILE, cand.status === 'rejected' && 'opacity-40', focus && focus !== dir && 'opacity-40')}>
        {!cand.report ? <Spinner className="text-white/70" />
          : cand.status === 'error' ? <span className="px-2 text-center text-xs text-white/60">转换失败</span>
            : <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={4} crop className="absolute inset-0 size-full object-contain p-1.5" />}
        {(approved || editing || focus === dir) && <Ring className={approved ? 'ring-pass' : 'ring-white'} />}
      </div>
      <CandidateBar>
        {cand.report && cand.status !== 'error' && <PixelEditLink pid={pid} cand={cand.id} editing={editing} onToggleEdit={onToggleEdit} />}
        {cand.edits && <span className="text-xs text-pass" title="手工精修过">已精修</span>}
        {onReject && <Button data-review-action="reject" disabled={deciding} size="sm" variant="ghost" onClick={onReject}>淘汰</Button>}
        {approved
          ? <span className="text-xs text-pass">已采用</span>
          : cand.status === 'rejected' ? onDelete && <DeleteOne label={`${DIR_SHORT[dir]} #${cand.id}`} busy={!!deleting} onConfirm={onDelete} />
          : cand.status === 'pending' && <Button size="sm" data-review-action="approve" disabled={deciding} variant={onReject ? 'default' : 'secondary'} onClick={onApprove} aria-label={`只采用${DIR_SHORT[dir]}`}>只用这面</Button>}
      </CandidateBar>
      <GateIssues report={cand.report} />
    </Branchable>
  )
}
