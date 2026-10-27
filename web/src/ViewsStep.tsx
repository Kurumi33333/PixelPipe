// The four-views step (handbook §59.61), the design step's workbench again: the adopted four are the rail on the left (like the rail of
// sheets), the approved design sheet is the reference pinned top-left, and every drawn set (one draw = all four views, cut apart) is a
// row of four big tiles on the right, joined to the reference by a curve. Drawing is the floating "抽 N 组" over the bottom-right corner.
// The game-camera step (clip 'gview') is the same page: its reference is the four adopted flat views, drawn together into four 3/4 views.
import { CheckIcon, ImageOffIcon, PencilIcon, RotateCwIcon, XIcon } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Branchable, EditBranches, GLIDE, branchFrom, useBranching } from '@/components/branching'
import { EditPanel, EditToggle } from '@/components/edit-change'
import { DrawControls, useDrawCount } from '@/components/draw-controls'
import { Links } from '@/components/links'
import { OriginButton } from '@/components/origin-button'
import { Muted, row, stack } from '@/components/layout'
import { CHIP, Ring } from '@/components/tile'
import { DeleteOne, PurgeRejected } from '@/components/delete-rejected'
import { Workspace } from '@/components/workspace'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { DIR_SHORT, ENGINE_LABEL, api, type Candidate, type Cell, type CharacterDetail, type ViewSet } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { Tip } from '@/components/tip'
import { PixelEditDialog } from './PixelEditPage'
import { PixelPlayer, frameBust, useFramesById } from './pixel'
import { currentEngine, useCharacterMutations, useDeleteRejected, useGenerations, useSpecMutations, useStatus, useViewSets } from './queries'

const VIEW_ORDER = ['s', 'w', 'e', 'n']   // left to right in a drawn row, as on the design sheet
const COLS = 'grid grid-cols-[repeat(auto-fit,minmax(7.5rem,1fr))] gap-4'

const lab = (d: string, gv: boolean) => DIR_SHORT[d] + (gv ? '3/4' : '')   // the game-camera views are named 3/4 so they are never taken for the flat ones

export function ViewsStep({ pid, ch, clip = 'view', onAdopted, onGoSheet }: { pid: string; ch: CharacterDetail; clip?: 'view' | 'gview'; onAdopted: () => void; onGoSheet: () => void }) {
  const gv = clip === 'gview'
  const views = VIEW_ORDER.map(d => ch.cells.find(c => c.clip === clip && c.direction === d)).filter((c): c is Cell => !!c)
  const flats = VIEW_ORDER.map(d => ch.cells.find(c => c.clip === 'view' && c.direction === d)).filter((c): c is Cell => !!c)
  const ready = gv ? flats.length > 0 && flats.every(c => c.status === 'approved') : views.some(c => c.ready)   // the 3/4 set is drawn from all four flat views
  // what is being drawn: whole rows (hung on the first view) and one-picture edits (each knows the cut it was drawn from)
  const { data: gens = [] } = useGenerations(pid)
  const specIds = new Set(views.map(c => c.spec_id))
  const drawing = gens.filter(g => specIds.has(g.spec_id) && (g.status === 'queued' || g.status === 'running'))
  const pending = drawing.filter(g => g.edit_of == null).length
  const { data: sets, refetch } = useViewSets(pid, ch.id, drawing.length > 0, clip)
  // the generation turns "done" a moment before its cuts are written: look again just after the last one finishes
  const wasDrawing = useRef(false)
  useEffect(() => {
    if (wasDrawing.current && !drawing.length) { const t = [setTimeout(refetch, 800), setTimeout(refetch, 3000)]; return () => t.forEach(clearTimeout) }
    wasDrawing.current = drawing.length > 0
  }, [drawing.length, refetch])
  const cm = useCharacterMutations(pid, ch.id)
  const m = useSpecMutations(pid, views[0]?.spec_id ?? 0)   // any of the four cells draws the whole row
  const { data: status } = useStatus()
  const [n, step] = useDrawCount('pixelpipe.viewDrawN')
  const engine = currentEngine()
  // a direction that already has its face: the other sets' tiles for it step back (still clickable) so attention stays on what is open
  const done = new Set(views.filter(c => c.status === 'approved').map(c => c.direction))
  const br = useBranching()   // which cut's branch panel is open
  const del = useDeleteRejected(pid, ch.id)
  const rejectedCount = (sets ?? []).reduce((n, s) => n + Object.values(s.views).filter(c => c.status === 'rejected').length, 0)
  const [focus, setFocus] = useState<string | null>(null)   // the direction picked in the rail: it is marked in every drawn set

  const rejectSet = async (cuts: Candidate[]) => {
    const ids = cuts.filter(c => c.status === 'pending').map(c => c.id)
    await Promise.all(ids.map(cid => m.reject.mutateAsync({ cid, reasons: [], quiet: true })))
    m.withUndo(`已淘汰这组（${ids.length} 面）`, () => ids.forEach(cid => m.unreject.mutate(cid)))
  }

  const controls = (
    <DrawControls n={n} step={step} unit="组" busy={m.draw.isPending}
      hint={`${ENGINE_LABEL[engine]} · 队列 ${status?.queue ?? 0}`} onDraw={() => m.draw.mutate({ n, engine })} />
  )

  const rail = (
    <div className={cn(stack('xs'), 'min-h-0 w-36 shrink-0 border-r pr-3')} data-testid="views-rail">
      <div className={row('xs', { align: 'baseline' })}>
        <Muted size="sm" className="flex-1">{gv ? '采用的3/4' : '采用的四面'}</Muted>
        <Muted className="tabular-nums">{views.filter(c => c.status === 'approved').length}/{views.length}</Muted>
        <PurgeRejected count={rejectedCount} step={gv ? '游戏视角' : '四面'} busy={del.purge.isPending} onConfirm={() => del.purge.mutate(gv ? 'gview' : 'views')} />
      </div>
      <div className={cn(stack('sm'), 'min-h-0 flex-1 overflow-y-auto pb-8 pt-1')}>
        {views.map(c => <AdoptedTile key={c.spec_id} pid={pid} cell={c} gv={gv} active={focus === c.direction} onPick={() => setFocus(focus === c.direction ? null : c.direction)} />)}
      </div>
    </div>
  )

  const tile = (c: Candidate, d: string) => (
    <CutTile key={d} pid={pid} cand={c} dir={d} gv={gv} focus={focus} settled={!gv && done.has(d)} onApprove={() => m.approve.mutate(c.id)} busy={m.drawEdits.isPending} onDelete={() => del.one.mutate(c.id)} deleting={del.one.isPending}
      editing={br.isOpen(c.id)} onToggleEdit={() => br.toggle(c.id)} onEdit={change => m.drawEdits.mutate({ cid: c.id, change, n: 2, engine })} />
  )
  // what was made from one picture of a set hangs under that set (shared with the other steps: components/branching.tsx)
  const branch = (s: ViewSet): ReactNode => {
    const ids = Object.values(s.views).map(c => c.id)
    return (
      <EditBranches
        queued={drawing.filter(g => g.edit_of != null && ids.includes(g.edit_of)).map(g => ({ key: g.id, source: g.edit_of as number }))}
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
    <Workspace rail={rail} floating={ready ? controls : undefined} data-testid="views-step">
      {!ready
        ? (
          <Empty className="border">
            <EmptyHeader>
              <EmptyMedia variant="icon"><ImageOffIcon /></EmptyMedia>
              <EmptyTitle>{gv ? '先采用四面' : '先定稿设计稿'}</EmptyTitle>
              <EmptyDescription>{gv ? '游戏视角把采用的四张平面图一起重画成 3/4，四面都采用了才能抽。' : '四面从定稿的设计稿一次抽出、自动裁切，没有定稿就没有参考。'}</EmptyDescription>
            </EmptyHeader>
            <Button variant="outline" onClick={onGoSheet}>{gv ? '去四面' : '去设计稿'}</Button>
          </Empty>
        )
        : (
          // the design sheet is the reference every set descends from: small, pinned top-left, joined to each set by a curve
          <Links className="grid grid-cols-[14rem_minmax(0,1fr)] items-start gap-x-16" data-testid="views-family">
            <div className={cn(stack('sm'), 'sticky top-0')}>
              {gv
                ? <FlatRefs pid={pid} cells={focus ? flats.filter(c => c.direction === focus) : flats} />
                : (
                  <div data-from="down" className="relative aspect-[3/2] overflow-hidden rounded-md bg-sheet-key" data-testid="views-reference">
                    {ch.sheet_id != null && <img src={api.sheetImage(pid, ch.sheet_id)} alt={`设计稿 #${ch.sheet_id}`} className="pixel size-full object-contain" />}
                    <Ring className="ring-foreground" />
                    <span className={cn(CHIP, 'left-1.5 top-1.5 px-1.5 text-xs')}>#{ch.sheet_id}</span>
                    <span className={cn(CHIP, 'bottom-1.5 right-1.5 px-2 text-xs text-pass')}>已定稿</span>
                  </div>
                )}
              <Muted>{gv ? '这四张平面图（和设计稿）是参考，右边是把它们一起重画出的四个 3/4。' : '这张设计稿是参考，右边是从它一次抽出的四面。'}</Muted>
            </div>
            <div className={stack('xl')} aria-label="抽出的组">
              {Array.from({ length: pending }, (_, i) => (
                <div key={i} data-to="down" className={COLS}>
                  {VIEW_ORDER.map(d => (
                    <div key={d} className="relative grid aspect-square place-items-center rounded-lg border-2 border-dashed border-foreground/40 bg-stage text-white/70">
                      <span className={row('sm', { align: 'center' })}><Spinner />生成中</span>
                    </div>
                  ))}
                </div>
              ))}
              {sets && !sets.length && !pending && (
                <Muted size="sm">还没有抽过。点右下角「抽 {n} 组」，{gv ? '一次得到正、左、右、背四个 3/4，四面同一手笔。' : '一次得到正、左、右、背四面。'}单独一面不满意，可以只采用其余几面，再抽一组补那一面。</Muted>
              )}
              {/* the old one-direction game-camera draws (a row with a single cut) are not shown: the adopted ones are in the rail */}
              {sets?.filter(s => s.edit_of == null && !(gv && Object.keys(s.views).length < VIEW_ORDER.length)).map((s, i, top) => {
                const cuts = VIEW_ORDER.map(d => s.views[d]).filter(Boolean)
                const all = cuts.length > 0 && cuts.every(c => c.status === 'approved')
                const dead = cuts.every(c => c.status === 'rejected' || c.status === 'error')
                return (
                  <motion.div key={s.key} layout="position" transition={GLIDE} className={stack('sm')} data-testid="view-set">
                    <div className={cn(stack('xs'), dead && 'opacity-50')}>
                      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
                        <div className={row('sm', { align: 'center' })}>
                          <span className="text-sm font-medium">第 {top.length - i} 组</span>
                          {s.engine === 'nanobanana' && <Badge variant="outline" className="text-[10px] font-normal">Nano Banana</Badge>}
                          {all && <Badge variant="secondary" className="bg-pass/20 text-pass">已采用</Badge>}
                        </div>
                        <div className={row('xs')}>
                          <Button size="sm" disabled={all || dead || cm.approveSet.isPending} onClick={() => cm.approveSet.mutate(cuts[0].id, { onSuccess: onAdopted })}>
                            <CheckIcon data-icon="inline-start" />采用这组
                          </Button>
                          <Button size="sm" variant="ghost" disabled={m.draw.isPending} onClick={() => m.draw.mutate({ n: 1, engine })} title="整组按设计稿重新抽一组">
                            <RotateCwIcon data-icon="inline-start" />重抽这组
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

const STAGE_TILE = 'relative grid aspect-square w-full place-items-center overflow-hidden rounded-lg bg-stage'

/** The four adopted flat views, small: the picture the 3/4 set is drawn from. */
function FlatRefs({ pid, cells }: { pid: string; cells: Cell[] }) {
  return (
    <div data-from="down" className={cn('grid gap-1.5', cells.length > 1 ? 'grid-cols-2' : 'grid-cols-1')} data-testid="views-reference">
      {cells.map(c => <FlatRef key={c.spec_id} pid={pid} cell={c} />)}
    </div>
  )
}

function FlatRef({ pid, cell }: { pid: string; cell: Cell }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0)
  return (
    <div className={STAGE_TILE}>
      {sc?.play_order && frames.length > 0 && <PixelPlayer frames={frames} order={sc.play_order} ms={1000} zoom={4} className="absolute inset-0 size-full object-contain p-1" />}
      <Ring className="ring-pass/60" />
      <span className={cn(CHIP, 'bottom-1 left-1 px-1.5 text-[10px]')}>{DIR_SHORT[cell.direction]}</span>
    </div>
  )
}

/** Hand pixel retouch (the pencil; the wand beside it is the AI "change one thing"). Costs no draws. */
function PixelEditLink({ pid, cand, className }: { pid: string; cand: number; className?: string }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <Tip label="像素精修（手工，不花次数）" side="right"><button type="button" onClick={() => setOpen(true)} aria-label="像素精修" data-testid="pixel-edit-link"
        className={cn('inline-flex size-7 items-center justify-center rounded-md outline-none hover:bg-white/15 focus-visible:ring-2 focus-visible:ring-white [&_svg]:size-4', className)}><PencilIcon /></button></Tip>
      <PixelEditDialog pid={pid} candId={cand} open={open} onClose={() => setOpen(false)} />
    </>
  )
}

function AdoptedTile({ pid, cell, gv, active, onPick }: { pid: string; cell: Cell; gv: boolean; active: boolean; onPick: () => void }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0)
  const done = cell.status === 'approved'
  return (
    <div className="group relative shrink-0">
    <button type="button" onClick={onPick} aria-pressed={active} aria-label={`${lab(cell.direction, gv)}：${done ? '已采用' : '还没有'}，点一下在每组里标出这一面`}
      className={cn(STAGE_TILE, 'cursor-pointer', !done && 'border-2 border-dashed border-foreground/30')} data-testid="adopted-view" data-status={cell.status}>
      {sc?.play_order && frames.length
        ? <PixelPlayer frames={frames} order={sc.play_order} ms={1000} zoom={4} className="absolute inset-0 size-full object-contain p-1.5" />
        : <span className="text-xs text-white/40">还没有</span>}
      <Ring className={active ? 'ring-white' : done ? 'ring-pass/60' : 'ring-transparent'} />
      <span className={cn(CHIP, 'bottom-2 left-2 px-2 text-xs')}>{lab(cell.direction, gv)}</span>
    </button>
    {sc && done && <div className={cn(CHIP, 'right-2 top-2 opacity-0 transition-opacity focus-within:opacity-100 group-hover:opacity-100')}><PixelEditLink pid={pid} cand={sc.id} /></div>}
    </div>
  )
}

function CutTile({ pid, cand, dir, gv, focus, settled, busy, onDelete, deleting, editing, onToggleEdit, onApprove, onEdit }: {
  pid: string; cand: Candidate; dir: string; gv: boolean; focus: string | null; settled: boolean; busy: boolean; onDelete: () => void; deleting: boolean; editing: boolean; onToggleEdit: () => void
  onApprove: () => void; onEdit: (change: string) => void
}) {
  const frames = useFramesById(pid, cand.report ? cand.id : null, 1, frameBust(cand))
  const v = cand.report?.overall
  const approved = cand.status === 'approved'
  return (
    <Branchable open={editing} className={cn('transition-opacity', settled && !approved && 'opacity-45 grayscale hover:opacity-100 hover:grayscale-0')}
      panel={<EditPanel title={`＋ 以${lab(dir, gv)} #${cand.id} 为基础`} placeholder="只改一处，如：背包上补上卷轴" hint="全新会话：只以这一面（和设计稿）为参考。" busy={busy} onSubmit={onEdit} onClose={onToggleEdit} />}>
    <div {...branchFrom(cand.id)} className={cn(STAGE_TILE, cand.status === 'rejected' && 'opacity-40', focus && focus !== dir && 'opacity-40')}>
      {!cand.report ? <Spinner className="text-white/70" />
        : cand.status === 'error' ? <span className="px-2 text-center text-xs text-white/60">转换失败</span>
          : <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={4} className="absolute inset-0 size-full object-contain p-1.5" />}
      {(approved || editing || focus === dir) && <Ring className={approved ? 'ring-pass' : 'ring-white'} />}
      <div className={cn(CHIP, 'left-2 top-2')}>
        <span className="px-2 text-xs">{lab(dir, gv)}</span>
        {cand.edits && <span className="pr-2 text-xs text-pass" title="手工精修过">已精修</span>}
        <OriginButton origin={cand.origin} title={`${lab(dir, gv)} · 候选 #${cand.id}`} />
      </div>
      {cand.report && cand.status !== 'error' && (
        <div className={cn(CHIP, 'bottom-2 left-2 flex-col', editing && 'bg-white [&_button]:text-black [&_button:hover]:bg-black/10')}>
          <PixelEditLink pid={pid} cand={cand.id} />
          <EditToggle active={editing} onClick={onToggleEdit} />
        </div>
      )}
      {v && !approved && <span className="absolute right-2 top-2 z-10"><VerdictBadge v={v}>{VERDICT_TEXT[v]}</VerdictBadge></span>}
      <div className={cn(CHIP, 'bottom-2 right-2')}>
        {approved
          ? <span className="px-2 text-xs text-pass">已采用</span>
          : cand.status === 'rejected' ? <DeleteOne label={`${lab(dir, gv)} #${cand.id}`} busy={deleting} onConfirm={onDelete} />
          : cand.status === 'pending' && <Button size="sm" variant="ghost" onClick={onApprove} aria-label={`只采用${lab(dir, gv)}`}><CheckIcon data-icon="inline-start" />只用这面</Button>}
      </div>
    </div>
    {/* why it did not pass, in words: one line per gate */}
    <GateIssues report={cand.report} />
    </Branchable>
  )
}
