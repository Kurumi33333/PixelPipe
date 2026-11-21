import {
  DndContext, DragOverlay, PointerSensor, closestCenter, pointerWithin, useDraggable, useDroppable, useSensor, useSensors,
  type CollisionDetection, type DragEndEvent, type DragStartEvent,
} from '@dnd-kit/core'
import { SortableContext, arrayMove, horizontalListSortingStrategy, useSortable } from '@dnd-kit/sortable'
import { CSS } from '@dnd-kit/utilities'
import {
  ChevronLeftIcon, ChevronRightIcon, EraserIcon, ListRestartIcon, PauseIcon, PlayIcon, Redo2Icon, SkipBackIcon, SkipForwardIcon,
  SparklesIcon, Undo2Icon, XIcon,
} from 'lucide-react'
import type * as React from 'react'
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { useConfirm } from '@/components/confirm'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Kbd } from '@/components/ui/kbd'
import { Label } from '@/components/ui/label'
import { Slider } from '@/components/ui/slider'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { cn } from '@/lib/utils'
import type { AnimationPayload, Candidate, Edits } from './api'
import { applyEdit, footRow, frameH, frameW, isEmptyEdit, type Frame } from './frameEdit'
import { FrameThumb, PixelPlayer, frameBust, useFrames, useFramesById } from './pixel'
import { FramePicker, FrameRetouch } from './FrameRetouch'
import { row, stack } from '@/components/layout'

type Slot = { id: string; frame: number; ms: number }
type Snap = { slots: Slot[]; edits: Edits }

/** Pointer first: the slot under the pointer, else the zone under it (an empty order
 *  zone loses to the big pool with closestCenter), else closest centre (keyboard). */
const collision: CollisionDetection = args => {
  const hits = pointerWithin(args)
  const slotHit = hits.find(h => h.id !== 'order' && h.id !== 'pool')
  if (slotHit) return [slotHit]
  if (hits.length) return hits
  // Keyboard drags have no pointer: compare slots only, or the zone centre always wins.
  const slotsOnly = args.droppableContainers.filter(c => c.id !== 'order' && c.id !== 'pool')
  return closestCenter(slotsOnly.length ? { ...args, droppableContainers: slotsOnly } : args)
}
let slotSeq = 0
const slot = (frame: number, ms: number): Slot => ({ id: `s${++slotSeq}`, frame, ms })
const isTyping = (t: EventTarget | null) => !!(t as HTMLElement | null)?.closest?.('input, textarea, [contenteditable=true]')

/**
 * Animation editor. Order: drag frames from the pool into the play order (or click to append), drag within it
 * to rearrange, drag out / press × to remove; each slot has its own duration. Retouch: shift, flip and erase
 * pixels per frame. Preview: pause, step, onion skin, foot / centre guides. Ctrl+Z / Ctrl+Shift+Z undo and redo.
 */
export function OrderEditor({ pid, cand, viewCid, ms, guide, open, onOpenChange, onSave, saving, nav }: {
  pid: string
  cand: Candidate
  /** the adopted view of the same direction (candidate id): a see-through overlay while retouching */
  viewCid?: number
  ms: number
  /** the pose guide cut into one canvas per frame, shown under the frames to compare each drawn frame with its guide */
  guide?: HTMLCanvasElement[]
  open: boolean
  onOpenChange: (o: boolean) => void
  onSave: (p: AnimationPayload, then: 'close' | 'next') => void
  saving: boolean
  /** neighbouring candidates of the same cell: position label and go-to handlers */
  nav?: { label: string; onPrev?: () => void; onNext?: () => void }
}) {
  // Edits are applied here on top of the untouched originals (frames_orig/ once the candidate has been edited).
  const raw = useFrames(pid, cand, `${frameBust(cand)}-ed`, cand.edits ? 'frames_orig' : 'frames')
  const viewFrames = useFramesById(pid, viewCid ?? null, 1)
  const suggested = cand.report?.order?.order ?? []
  const initial = useMemo<Snap>(() => ({
    slots: (cand.play_order ?? suggested).map((f, i) => slot(f, cand.play_ms?.[i] ?? ms)),
    edits: cand.edits ?? {},
  }), []) // eslint-disable-line react-hooks/exhaustive-deps -- state is seeded once per candidate (the parent keys on cand.id)
  const [snap, setSnap] = useState<Snap>(initial)
  const [past, setPast] = useState<Snap[]>([])
  const [future, setFuture] = useState<Snap[]>([])
  const [speed, setSpeed] = useState(1)
  const [onion, setOnion] = useState(false)
  const [guides, setGuides] = useState(true)
  const [playing, setPlaying] = useState(true)
  const [cur, setCur] = useState(0)
  const [seek, setSeek] = useState<number | undefined>()
  const [dragging, setDragging] = useState<number | null>(null)
  const [tab, setTab] = useState('order')
  const [retouchFrame, setRetouchFrame] = useState(1)
  const [allMs, setAllMs] = useState(ms)
  // guide cell (1-based) -> the drawn frame bound to it; drawn by hand, then 'reorder by links' makes the play order from it
  const [links, setLinks] = useState<Record<number, number>>({})
  const onPos = useCallback((p: number) => setCur(p), [])
  const ask = useConfirm()

  const { slots, edits } = snap
  const order = slots.map(s => s.frame)
  const total = raw.length || cand.report?.conversion?.native_sizes.length || 0
  const frames = useMemo<Frame[]>(() => raw.map((f, i) => applyEdit(f, edits[String(i + 1)])), [raw, edits])
  const baseline = useMemo(() => Math.max(-1, ...order.map(f => (frames[f - 1] ? footRow(frames[f - 1]) : -1))), [frames, order.join(',')]) // eslint-disable-line react-hooks/exhaustive-deps
  const dirty = JSON.stringify(snap) !== JSON.stringify(initial)
  // Largest integer zoom that fits the preview column (280 wide, at most 300 tall, so the frame picker fits under it): frames range
  // from 64x64 to 96x144 and up.
  const thumbZoom = frames[0] ? Math.min(1, 96 / frameH(frames[0])) : 1   // thumbnails stay about 96 tall, so a 6-8 frame order fits one row
  const fitZoom = frames[0] ? Math.max(1, Math.min(5, Math.floor(Math.min(280 / frameW(frames[0]), 300 / frameH(frames[0]))))) : 3
  const pickZoom = frames[0] ? Math.min(1, 60 / frameH(frames[0])) : 0.5   // the picker's thumbnails: about 60 tall, four or five a row
  // the guide cells (pose guide, one per frame) scaled smoothly to the pool thumbnails' height, so frame N sits over guide N
  const guideThumbs = useMemo(() => {
    if (!frames[0] || !guide?.length) return []
    const h = Math.round(frameH(frames[0]) * thumbZoom)
    return guide.map(g => {
      const c = document.createElement('canvas')
      c.height = h; c.width = Math.round(g.width * h / g.height)
      const ctx = c.getContext('2d')!
      ctx.imageSmoothingEnabled = true; ctx.imageSmoothingQuality = 'high'
      ctx.drawImage(g, 0, 0, c.width, c.height)
      return c
    })
  }, [guide, frames[0], thumbZoom]) // eslint-disable-line react-hooks/exhaustive-deps

  // --- history ---------------------------------------------------------------------------
  const pushHistory = () => { setPast(p => [...p.slice(-99), snap]); setFuture([]) }
  const update = (fn: (s: Snap) => Snap) => setSnap(fn)
  const commit = (fn: (s: Snap) => Snap) => { pushHistory(); setSnap(fn) }
  const undo = () => { const prev = past[past.length - 1]; if (!prev) return; setPast(past.slice(0, -1)); setFuture(f => [snap, ...f]); setSnap(prev) }
  const redo = () => { const next = future[0]; if (!next) return; setFuture(future.slice(1)); setPast(p => [...p, snap]); setSnap(next) }

  const step = (d: number) => { setPlaying(false); setSeek((cur + d + order.length) % Math.max(order.length, 1)) }
  const requestClose = async (o: boolean) => {
    if (!o && dirty && !(await ask({ title: '有未保存的修改，确定关闭吗？' }))) return
    onOpenChange(o)
  }
  const go = async (fn?: () => void) => {
    if (!fn) return
    if (dirty && !(await ask({ title: '有未保存的修改，确定切换吗？' }))) return
    fn()
  }

  useEffect(() => {
    if (!open) return
    function onKey(e: KeyboardEvent) {
      if (isTyping(e.target)) return
      const k = e.key.toLowerCase()
      // the retouch workbench has its own keys (undo through the same history, Space to pan)
      if (tab === 'retouch' && ((e.ctrlKey || e.metaKey) || e.key === ' ')) return
      if ((e.ctrlKey || e.metaKey) && k === 'z') { e.preventDefault(); e.shiftKey ? redo() : undo() }
      else if ((e.ctrlKey || e.metaKey) && k === 'y') { e.preventDefault(); redo() }
      else if (e.ctrlKey || e.metaKey) return
      else if (e.altKey && e.key === 'ArrowLeft') { e.preventDefault(); go(nav?.onPrev) }
      else if (e.altKey && e.key === 'ArrowRight') { e.preventDefault(); go(nav?.onNext) }
      else if (e.altKey) return
      else if (k === ',') step(-1)
      else if (k === '.') step(1)
      else if (e.key === ' ' && !(e.target as HTMLElement).closest('button, [role=tab]')) { e.preventDefault(); setPlaying(p => !p) }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  // --- order / durations ---------------------------------------------------------------------
  const sensors = useSensors(useSensor(PointerSensor, { activationConstraint: { distance: 4 } }))

  function onDragStart(e: DragStartEvent) {
    const id = String(e.active.id)
    setDragging(id.startsWith('pool-') ? Number(id.slice(5)) : slots.find(s => s.id === id)?.frame ?? null)
  }

  function onDragEnd(e: DragEndEvent) {
    setDragging(null)
    const a = String(e.active.id)
    const over = e.over ? String(e.over.id) : null
    if (over?.startsWith('guide-')) {
      if (a.startsWith('pool-')) setLinks(l => ({ ...l, [Number(over.slice(6))]: Number(a.slice(5)) }))
      return
    }
    if (a.startsWith('pool-')) {
      if (!over || over === 'pool') return
      const f = Number(a.slice(5))
      commit(s => {
        const at = over === 'order' ? s.slots.length : s.slots.findIndex(x => x.id === over)
        const n = [...s.slots]
        n.splice(at < 0 ? s.slots.length : at, 0, slot(f, ms))
        return { ...s, slots: n }
      })
      return
    }
    if (over === 'pool') { commit(s => ({ ...s, slots: s.slots.filter(x => x.id !== a) })); return } // dragged back to the pool: remove
    if (!over || over === 'order' || over === a) return // dropped elsewhere: snap back, never delete by accident
    commit(s => ({ ...s, slots: arrayMove(s.slots, s.slots.findIndex(x => x.id === a), s.slots.findIndex(x => x.id === over)) }))
  }

  const setSlots = (fn: (s: Slot[]) => Slot[]) => commit(s => ({ ...s, slots: fn(s.slots) }))
  const used = (f: number) => slots.filter(s => s.frame === f).length
  const scaled = slots.map(s => Math.max(20, Math.round(s.ms / speed)))

  const payload = (): AnimationPayload => {
    const hadEdits = !!cand.edits
    const hasEdits = Object.values(edits).some(e => !isEmptyEdit(e))
    return { order, durations: slots.map(s => s.ms), edits: hasEdits ? edits : hadEdits ? {} : undefined }
  }

  return (
    <Dialog open={open} onOpenChange={requestClose}>
      {/* one fixed screen: the dialog never scrolls; only the play-order list scrolls inside its tab, and the workbench pans */}
      <DialogContent className={cn(stack('md'), 'h-[calc(100%-2rem)] overflow-hidden sm:max-w-[min(90rem,calc(100%-2rem))]')}>
        <DialogHeader>
          <DialogTitle className={row('sm', { align: 'center', wrap: true })}>
            候选 #{cand.id} · 动画编辑
            {nav && (
              <span className={cn(row('xs', { align: 'center' }), 'text-sm font-normal text-muted-foreground')}>
                <Button size="icon-xs" variant="ghost" aria-label="上一张候选" disabled={!nav.onPrev} onClick={() => go(nav.onPrev)}><ChevronLeftIcon /></Button>
                {nav.label}
                <Button size="icon-xs" variant="ghost" aria-label="下一张候选" disabled={!nav.onNext} onClick={() => go(nav.onNext)}><ChevronRightIcon /></Button>
              </span>
            )}
          </DialogTitle>
          <DialogDescription>
            撤销 <Kbd>Ctrl</Kbd><Kbd>Z</Kbd> · 播放/暂停 <Kbd>Space</Kbd> · 逐帧 <Kbd>,</Kbd><Kbd>.</Kbd> · 切换候选 <Kbd>Alt</Kbd><Kbd>←</Kbd><Kbd>→</Kbd>
          </DialogDescription>
        </DialogHeader>

        <DndContext sensors={sensors} collisionDetection={collision} onDragStart={onDragStart} onDragEnd={onDragEnd}
          onDragCancel={() => setDragging(null)}>
          <div className={cn(row('xl'), 'min-h-0 flex-1')}>
            <div className={cn(stack('md', 'center'), 'w-[280px] shrink-0')}>
              <PixelPlayer frames={frames} order={order.length ? order : [1]} ms={Math.round(ms / speed)} durations={order.length ? scaled : undefined}
                zoom={fitZoom} onion={onion} highlight={onPos} playing={playing} seek={seek} guides={guides ? { baseline, centerX: frameW(frames[0]) / 2 } : null} />
              <div className={row('xs', { align: 'center' })}>
                <Button size="icon-sm" variant="secondary" aria-label="上一帧" onClick={() => step(-1)}><SkipBackIcon /></Button>
                <Button size="icon-sm" aria-label={playing ? '暂停' : '播放'} onClick={() => setPlaying(p => !p)}>{playing ? <PauseIcon /> : <PlayIcon />}</Button>
                <Button size="icon-sm" variant="secondary" aria-label="下一帧" onClick={() => step(1)}><SkipForwardIcon /></Button>
                <span className="ml-1 text-xs text-muted-foreground tabular-nums">第 {order.length ? cur + 1 : 0} / {order.length} 位 · 帧 {order[cur] ?? '—'} · {slots[cur]?.ms ?? '—'}ms</span>
              </div>
              <div className={cn(stack('sm'), 'w-full')}>
                <Label className="text-xs text-muted-foreground">预览速度 ×{speed.toFixed(2)}（只影响预览）</Label>
                <Slider min={0.25} max={2} step={0.05} value={speed} onValueChange={v => setSpeed(Array.isArray(v) ? v[0] : v)} aria-label="预览速度" />
              </div>
              <div className={cn(row('md', { align: 'center', wrap: true }), 'self-start')}>
                <span className={row('sm', { align: 'center' })}>
                  <Checkbox id="onion" checked={onion} onCheckedChange={v => setOnion(v === true)} />
                  <Label htmlFor="onion" className="text-xs text-muted-foreground">洋葱皮</Label>
                </span>
                <span className={row('sm', { align: 'center' })}>
                  <Checkbox id="guides" checked={guides} onCheckedChange={v => setGuides(v === true)} />
                  <Label htmlFor="guides" className="text-xs text-muted-foreground"><span className="text-fail">脚底线</span> / <span className="text-primary">中线</span></Label>
                </span>
              </div>
              {tab === 'retouch' && <div className="w-full"><FramePicker frames={frames} total={total} edits={edits} frame={retouchFrame} onFrame={setRetouchFrame} zoom={pickZoom} /></div>}
            </div>

            <Tabs value={tab} onValueChange={setTab} className="min-h-0 min-w-0 flex-1">
              <TabsList>
                <TabsTrigger value="order">顺序与时长</TabsTrigger>
                <TabsTrigger value="retouch">像素修正{Object.values(edits).some(e => !isEmptyEdit(e)) ? ' ●' : ''}</TabsTrigger>
              </TabsList>
              {/* runs to the dialog's right edge (-mr-4 undoes its padding) so its scrollbar sits on that edge */}
              <TabsContent value="order" className={cn(stack('lg'), '-mr-4 min-h-0 overflow-y-auto pr-4 [scrollbar-gutter:stable]')}>
                <OrderZone slots={slots} frames={frames} playPos={cur} zoom={thumbZoom}
                  onRemove={id => setSlots(s => s.filter(x => x.id !== id))}
                  onMove={(i, d) => setSlots(s => (i + d < 0 || i + d >= s.length ? s : arrayMove(s, i, i + d)))}
                  onMsFocus={pushHistory} onMs={(id, v) => update(s => ({ ...s, slots: s.slots.map(x => (x.id === id ? { ...x, ms: v } : x)) }))} />
                <div className={cn(row('sm', { align: 'center', wrap: true }), 'text-xs text-muted-foreground')}>
                  统一时长
                  <Input type="number" min={20} max={5000} step={10} value={allMs} onChange={e => setAllMs(+e.target.value || ms)}
                    className="h-7 w-16 rounded-md border bg-background px-1.5 text-foreground" aria-label="统一时长" />
                  ms
                  <Button size="sm" variant="secondary" onClick={() => setSlots(s => s.map(x => ({ ...x, ms: Math.max(20, Math.min(5000, allMs)) })))}>应用到全部</Button>
                  <Button size="sm" variant="ghost" onClick={() => setSlots(s => s.map(x => ({ ...x, ms })))}>恢复默认 {ms}ms</Button>
                </div>
                <LinkBoard links={links}>
                  <PoolZone total={total} frames={frames} used={used} zoom={thumbZoom} onAppend={f => setSlots(s => [...s, slot(f, ms)])}
                    onRetouch={f => { setRetouchFrame(f); setTab('retouch') }} />
                  {guideThumbs.length > 0 && (
                    <GuideZone thumbs={guideThumbs} links={links}
                      onUnlink={i => setLinks(l => { const n = { ...l }; delete n[i]; return n })}
                      onClear={() => setLinks({})}
                      onApply={() => setSlots(() => Object.entries(links).sort((x, y) => +x[0] - +y[0]).map(([, f]) => slot(f, ms)))} />
                  )}
                </LinkBoard>
              </TabsContent>
              <TabsContent value="retouch" className={cn(stack('sm'), 'min-h-0')}>
                <FrameRetouch pid={pid} candId={cand.id} raw={raw} view={viewFrames[0]} total={total} edits={edits} frame={retouchFrame}
                  history={{ checkpoint: pushHistory, undo, redo, canUndo: past.length > 0, canRedo: future.length > 0 }}
                  onEdits={fn => update(s => ({ ...s, edits: fn(s.edits) }))}
                  onCommit={fn => commit(s => ({ ...s, edits: fn(s.edits) }))} />
              </TabsContent>
            </Tabs>
          </div>
          {/* on body: the dialog is centred with a transform, which makes the overlay's position:fixed relative to the dialog, not the screen */}
          {createPortal(<DragOverlay zIndex={100}>{dragging != null && <FrameThumb img={frames[dragging - 1]} label={String(dragging)} zoom={thumbZoom} active />}</DragOverlay>, document.body)}
        </DndContext>

        <DialogFooter className="flex-wrap gap-2 sm:justify-between">
          <div className={row('sm', { wrap: true })}>
            <Button variant="ghost" size="icon" aria-label="撤销" title="撤销 (Ctrl+Z)" disabled={!past.length} onClick={undo}><Undo2Icon /></Button>
            <Button variant="ghost" size="icon" aria-label="重做" title="重做 (Ctrl+Shift+Z)" disabled={!future.length} onClick={redo}><Redo2Icon /></Button>
            <Button variant="secondary" onClick={() => setSlots(() => suggested.map(f => slot(f, ms)))}><SparklesIcon data-icon="inline-start" />建议帧序 {suggested.join(',')}</Button>
            <Button variant="secondary" onClick={() => setSlots(() => Array.from({ length: total }, (_, i) => slot(i + 1, ms)))}><ListRestartIcon data-icon="inline-start" />原始顺序</Button>
            <Button variant="ghost" onClick={() => setSlots(() => [])}><EraserIcon data-icon="inline-start" />清空</Button>
          </div>
          <div className={row('sm', { wrap: true })}>
            {nav?.onNext && (
              <Button variant="secondary" disabled={!order.length || saving} onClick={() => onSave(payload(), 'next')}>保存并看下一张</Button>
            )}
            <Button disabled={!order.length || saving} onClick={() => onSave(payload(), 'close')}>
              {saving && <Spinner data-icon="inline-start" />}保存 {order.length} 帧{dirty ? ' ●' : ''}
            </Button>
          </div>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function OrderZone({ slots, frames, playPos, zoom, onRemove, onMove, onMs, onMsFocus }: {
  slots: Slot[]; frames: Frame[]; playPos: number; zoom: number; onRemove: (id: string) => void; onMove: (i: number, delta: -1 | 1) => void
  onMs: (id: string, ms: number) => void; onMsFocus: () => void
}) {
  const { setNodeRef, isOver } = useDroppable({ id: 'order' })
  const total = slots.reduce((a, s) => a + s.ms, 0)
  return (
    <section className={stack('xs')}>
      <h3 className="text-xs text-muted-foreground">播放顺序（{slots.length} 帧 · 共 {total}ms）</h3>
      <div ref={setNodeRef} data-testid="order-zone"
        className={cn(row('sm', { wrap: true }), 'min-h-[124px] rounded-md border border-dashed p-2', isOver && 'border-primary bg-primary/5')}>
        <SortableContext items={slots.map(s => s.id)} strategy={horizontalListSortingStrategy}>
          {slots.map((s, i) => (
            <SortableFrame key={s.id} s={s} img={frames[s.frame - 1]} zoom={zoom} playing={i === playPos} index={i} count={slots.length}
              onRemove={() => onRemove(s.id)} onMove={d => onMove(i, d)} onMs={v => onMs(s.id, v)} onMsFocus={onMsFocus} />
          ))}
        </SortableContext>
        {slots.length === 0 && <span className="self-center text-xs text-muted-foreground">把帧拖到这里</span>}
      </div>
    </section>
  )
}

function SortableFrame({ s, img, zoom, playing, index, count, onRemove, onMove, onMs, onMsFocus }: {
  s: Slot; img?: Frame; zoom: number; playing: boolean; index: number; count: number
  onRemove: () => void; onMove: (delta: -1 | 1) => void; onMs: (ms: number) => void; onMsFocus: () => void
}) {
  const { attributes, listeners, setNodeRef, transform, transition, isDragging } = useSortable({ id: s.id })
  // Hover / focus toolbar: the keyboard path (Tab to a button, Enter) next to mouse dragging.
  const tool = 'opacity-0 group-hover:opacity-100 group-focus-within:opacity-100 focus-visible:opacity-100'
  const stop = (e: React.PointerEvent) => e.stopPropagation()
  return (
    <div ref={setNodeRef} style={{ transform: CSS.Transform.toString(transform), transition }}
      className={cn('group relative touch-none pt-3', isDragging && 'opacity-30')} {...attributes} {...listeners} tabIndex={-1}
      data-testid="order-slot" data-frame={s.frame}>
      <div className={cn(row('xs'), 'absolute inset-x-0 top-0 z-10 justify-center', tool)}>
        <Button size="icon-xs" variant="secondary" aria-label={`左移第 ${index + 1} 位（帧 ${s.frame}）`} disabled={index === 0}
          onPointerDown={stop} onClick={() => onMove(-1)}><ChevronLeftIcon /></Button>
        <Button size="icon-xs" variant="secondary" aria-label={`删除第 ${s.frame} 帧`} onPointerDown={stop} onClick={onRemove}><XIcon /></Button>
        <Button size="icon-xs" variant="secondary" aria-label={`右移第 ${index + 1} 位（帧 ${s.frame}）`} disabled={index === count - 1}
          onPointerDown={stop} onClick={() => onMove(1)}><ChevronRightIcon /></Button>
      </div>
      <FrameThumb img={img} label={String(s.frame)} zoom={zoom} active={playing} />
      <Input type="number" min={20} max={5000} step={10} value={s.ms} aria-label={`第 ${index + 1} 位（帧 ${s.frame}）时长 ms`}
        onPointerDown={stop} onFocus={onMsFocus} onChange={e => onMs(Math.max(20, Math.min(5000, +e.target.value || 20)))}
        className="mt-1 h-6 w-0 min-w-full rounded border bg-background px-1 text-center text-[11px] tabular-nums" />
    </div>
  )
}

function PoolZone({ total, frames, used, zoom, onAppend, onRetouch }: {
  total: number; frames: Frame[]; zoom: number; used: (f: number) => number; onAppend: (f: number) => void; onRetouch: (f: number) => void
}) {
  const { setNodeRef, isOver } = useDroppable({ id: 'pool' })
  return (
    <section className={stack('xs')}>
      <h3 className="text-xs text-muted-foreground">全部帧（生成顺序；拖进上方，或点击追加到末尾；双击去修正）</h3>
      <div ref={setNodeRef} className={cn(row('sm', { wrap: true }), 'rounded-md p-2', isOver && 'bg-fail/10')} data-testid="pool-zone">
        {Array.from({ length: total }, (_, i) => <PoolFrame key={i} f={i + 1} img={frames[i]} zoom={zoom} used={used(i + 1)} onAppend={onAppend} onRetouch={onRetouch} />)}
      </div>
    </section>
  )
}

/** Wraps the pool and the guide row and draws a line from each linked drawn frame down to its guide cell. */
function LinkBoard({ links, children }: { links: Record<number, number>; children: React.ReactNode }) {
  const ref = useRef<HTMLDivElement>(null)
  const [lines, setLines] = useState<{ x1: number; y1: number; x2: number; y2: number }[]>([])
  const key = JSON.stringify(links)
  useLayoutEffect(() => {
    const el = ref.current
    if (!el) return
    const measure = () => {
      const o = el.getBoundingClientRect()
      const out: typeof lines = []
      for (const [g, f] of Object.entries(links)) {
        const a = el.querySelector(`[data-testid=pool-frame][data-frame="${f}"]`)?.getBoundingClientRect()
        const b = el.querySelector(`[data-guide="${g}"]`)?.getBoundingClientRect()
        if (a && b) out.push({ x1: a.left + a.width / 2 - o.left, y1: a.bottom - o.top, x2: b.left + b.width / 2 - o.left, y2: b.top - o.top })
      }
      setLines(out)
    }
    measure()
    const ro = new ResizeObserver(measure)
    ro.observe(el)
    return () => ro.disconnect()
  }, [key]) // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <div ref={ref} className={cn(stack('lg'), 'relative')} data-testid="link-board">
      {children}
      <svg className="pointer-events-none absolute inset-0 size-full overflow-visible text-primary" aria-hidden>
        {lines.map((l, i) => <line key={i} x1={l.x1} y1={l.y1} x2={l.x2} y2={l.y2} stroke="currentColor" strokeWidth={2} strokeLinecap="round" opacity={0.85} />)}
      </svg>
    </div>
  )
}

/** The pose guide's cells in frame order. Drag a drawn frame onto a guide cell to link them; reorder makes the play order from the links. */
function GuideZone({ thumbs, links, onUnlink, onClear, onApply }: {
  thumbs: HTMLCanvasElement[]; links: Record<number, number>; onUnlink: (i: number) => void; onClear: () => void; onApply: () => void
}) {
  const n = Object.keys(links).length
  return (
    <section className={stack('xs')}>
      <div className={row('sm', { align: 'center', wrap: true })}>
        <h3 className="text-xs text-muted-foreground">引导图序列（把上方画好的帧拖到最像的引导格上连线；点引导格取消连线）</h3>
        <Button size="sm" variant="secondary" disabled={!n} onClick={onApply} data-testid="link-apply">按连线重排（{n}/{thumbs.length}）</Button>
        <Button size="sm" variant="ghost" disabled={!n} onClick={onClear}>清除连线</Button>
      </div>
      <div className={cn(row('sm', { wrap: true }), 'p-2')} data-testid="guide-zone">
        {thumbs.map((t, i) => <GuideFrame key={i} i={i + 1} canvas={t} frame={links[i + 1]} onUnlink={() => onUnlink(i + 1)} />)}
      </div>
    </section>
  )
}

function GuideFrame({ i, canvas, frame, onUnlink }: { i: number; canvas: HTMLCanvasElement; frame?: number; onUnlink: () => void }) {
  const { setNodeRef, isOver } = useDroppable({ id: `guide-${i}` })
  return (
    <div ref={setNodeRef} data-testid="guide-frame" data-frame={i} data-guide={i} onClick={frame ? onUnlink : undefined}
      className={cn('relative shrink-0 overflow-hidden rounded-md border', isOver ? 'border-primary' : frame ? 'border-primary/60' : 'border-border', frame && 'cursor-pointer')}>
      <GuideCell canvas={canvas} />
      <span className="absolute top-0.5 left-1 text-[11px] text-muted-foreground">{i}</span>
      {frame && <span className="absolute right-1 bottom-1 rounded bg-primary px-1 text-[10px] text-primary-foreground">帧 {frame}</span>}
    </div>
  )
}

function GuideCell({ canvas }: { canvas: HTMLCanvasElement }) {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => { ref.current?.getContext('2d')?.drawImage(canvas, 0, 0) }, [canvas])
  return <canvas ref={ref} className="block" width={canvas.width} height={canvas.height} />
}

function PoolFrame({ f, img, zoom, used, onAppend, onRetouch }: {
  f: number; img?: Frame; zoom: number; used: number; onAppend: (f: number) => void; onRetouch: (f: number) => void
}) {
  const { attributes, listeners, setNodeRef, isDragging } = useDraggable({ id: `pool-${f}` })
  return (
    <div ref={setNodeRef} className={cn('relative touch-none', isDragging && 'opacity-40', used === 0 && 'opacity-50')} {...attributes} {...listeners}
      data-testid="pool-frame" data-frame={f} data-used={used} onDoubleClick={() => onRetouch(f)}>
      <FrameThumb img={img} label={String(f)} zoom={zoom} onClick={() => onAppend(f)} />
      <span className={cn('absolute right-1 bottom-1 rounded px-1 text-[10px]', used === 0 ? 'bg-warn/80 text-black' : 'bg-background/80 text-muted-foreground')}>
        {used === 0 ? '未用' : `×${used}`}
      </span>
    </div>
  )
}
