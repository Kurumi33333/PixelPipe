import {
  DndContext, DragOverlay, PointerSensor, closestCenter, pointerWithin, useDraggable, useDroppable, useSensor, useSensors,
  type CollisionDetection, type DragEndEvent, type DragStartEvent,
} from '@dnd-kit/core'
import { SortableContext, arrayMove, horizontalListSortingStrategy, useSortable } from '@dnd-kit/sortable'
import { CSS } from '@dnd-kit/utilities'
import {
  ChevronLeftIcon, ChevronRightIcon, EraserIcon, ListRestartIcon, PauseIcon, PencilIcon, PlayIcon, Redo2Icon, SkipBackIcon,
  SkipForwardIcon, SparklesIcon, Undo2Icon, XIcon,
} from 'lucide-react'
import type * as React from 'react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Kbd } from '@/components/ui/kbd'
import { Label } from '@/components/ui/label'
import { Slider } from '@/components/ui/slider'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { cn } from '@/lib/utils'
import type { AnimationPayload, Candidate, Edits } from './api'
import { applyEdit, footRow, frameW, isEmptyEdit, type Frame } from './frameEdit'
import { FrameThumb, PixelPlayer, frameBust, useFrames } from './pixel'
import { FrameRetouch } from './FrameRetouch'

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
export function OrderEditor({ pid, cand, ms, open, onOpenChange, onSave, saving, nav }: {
  pid: string
  cand: Candidate
  ms: number
  open: boolean
  onOpenChange: (o: boolean) => void
  onSave: (p: AnimationPayload, then: 'close' | 'next') => void
  saving: boolean
  /** neighbouring candidates of the same cell: position label and go-to handlers */
  nav?: { label: string; onPrev?: () => void; onNext?: () => void }
}) {
  // Edits are applied here on top of the untouched originals (frames_orig/ once the candidate has been edited).
  const raw = useFrames(pid, cand, `${frameBust(cand)}-ed`, cand.edits ? 'frames_orig' : 'frames')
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
  const onPos = useCallback((p: number) => setCur(p), [])

  const { slots, edits } = snap
  const order = slots.map(s => s.frame)
  const total = raw.length || cand.report?.conversion?.native_sizes.length || 0
  const frames = useMemo<Frame[]>(() => raw.map((f, i) => applyEdit(f, edits[String(i + 1)])), [raw, edits])
  const baseline = useMemo(() => Math.max(-1, ...order.map(f => (frames[f - 1] ? footRow(frames[f - 1]) : -1))), [frames, order.join(',')]) // eslint-disable-line react-hooks/exhaustive-deps
  const dirty = JSON.stringify(snap) !== JSON.stringify(initial)

  // --- history ---------------------------------------------------------------------------
  const pushHistory = () => { setPast(p => [...p.slice(-99), snap]); setFuture([]) }
  const update = (fn: (s: Snap) => Snap) => setSnap(fn)
  const commit = (fn: (s: Snap) => Snap) => { pushHistory(); setSnap(fn) }
  const undo = () => { const prev = past[past.length - 1]; if (!prev) return; setPast(past.slice(0, -1)); setFuture(f => [snap, ...f]); setSnap(prev) }
  const redo = () => { const next = future[0]; if (!next) return; setFuture(future.slice(1)); setPast(p => [...p, snap]); setSnap(next) }

  const step = (d: number) => { setPlaying(false); setSeek((cur + d + order.length) % Math.max(order.length, 1)) }
  const requestClose = (o: boolean) => {
    if (!o && dirty && !window.confirm('有未保存的修改，确定关闭吗？')) return
    onOpenChange(o)
  }
  const go = (fn?: () => void) => { if (!fn) return; if (dirty && !window.confirm('有未保存的修改，确定切换吗？')) return; fn() }

  useEffect(() => {
    if (!open) return
    function onKey(e: KeyboardEvent) {
      if (isTyping(e.target)) return
      const k = e.key.toLowerCase()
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
      <DialogContent className="flex max-h-[calc(100%-2rem)] flex-col overflow-hidden sm:max-w-[min(72rem,calc(100%-2rem))]">
        <DialogHeader className="shrink-0">
          <DialogTitle className="flex flex-wrap items-center gap-2">
            候选 #{cand.id} · 动画编辑
            {nav && (
              <span className="flex items-center gap-1 text-sm font-normal text-muted-foreground">
                <Button size="icon-xs" variant="ghost" aria-label="上一张候选" disabled={!nav.onPrev} onClick={() => go(nav.onPrev)}><ChevronLeftIcon /></Button>
                {nav.label}
                <Button size="icon-xs" variant="ghost" aria-label="下一张候选" disabled={!nav.onNext} onClick={() => go(nav.onNext)}><ChevronRightIcon /></Button>
              </span>
            )}
          </DialogTitle>
          <DialogDescription>
            顺序里拖动调整，每帧可单独设时长；「像素修正」里平移、翻转、擦除杂点。撤销 <Kbd>Ctrl</Kbd><Kbd>Z</Kbd>，播放/暂停 <Kbd>Space</Kbd>，逐帧 <Kbd>,</Kbd><Kbd>.</Kbd>，切换候选 <Kbd>Alt</Kbd><Kbd>←</Kbd><Kbd>→</Kbd>。
          </DialogDescription>
        </DialogHeader>

        <DndContext sensors={sensors} collisionDetection={collision} onDragStart={onDragStart} onDragEnd={onDragEnd}
          onDragCancel={() => setDragging(null)}>
          {/* Only this middle part scrolls; title and the save bar stay visible. The preview column stays put too. */}
          <div className="-mx-4 flex min-h-0 flex-1 gap-6 overflow-hidden px-4">
            <div className="flex w-[330px] shrink-0 flex-col items-center gap-3 overflow-y-auto">
              <PixelPlayer frames={frames} order={order.length ? order : [1]} ms={Math.round(ms / speed)} durations={order.length ? scaled : undefined}
                zoom={5} onion={onion} highlight={onPos} playing={playing} seek={seek} guides={guides ? { baseline, centerX: frameW(frames[0]) / 2 } : null} />
              <div className="flex items-center gap-1">
                <Button size="icon-sm" variant="secondary" aria-label="上一帧" onClick={() => step(-1)}><SkipBackIcon /></Button>
                <Button size="icon-sm" aria-label={playing ? '暂停' : '播放'} onClick={() => setPlaying(p => !p)}>{playing ? <PauseIcon /> : <PlayIcon />}</Button>
                <Button size="icon-sm" variant="secondary" aria-label="下一帧" onClick={() => step(1)}><SkipForwardIcon /></Button>
                <span className="ml-2 text-xs text-muted-foreground tabular-nums">第 {order.length ? cur + 1 : 0} / {order.length} 位 · 帧 {order[cur] ?? '—'} · {slots[cur]?.ms ?? '—'}ms</span>
              </div>
              <div className="flex w-full flex-col gap-2">
                <Label className="text-xs text-muted-foreground">预览速度 ×{speed.toFixed(2)}（只影响预览）</Label>
                <Slider min={0.25} max={2} step={0.05} value={speed} onValueChange={v => setSpeed(Array.isArray(v) ? v[0] : v)} aria-label="预览速度" />
              </div>
              <div className="relative flex flex-wrap items-center gap-x-4 gap-y-1 self-start overflow-hidden p-0.5">
                <span className="flex items-center gap-2">
                  <Checkbox id="onion" checked={onion} onCheckedChange={v => setOnion(v === true)} />
                  <Label htmlFor="onion" className="text-xs text-muted-foreground">洋葱皮</Label>
                </span>
                <span className="flex items-center gap-2">
                  <Checkbox id="guides" checked={guides} onCheckedChange={v => setGuides(v === true)} />
                  <Label htmlFor="guides" className="text-xs text-muted-foreground"><span className="text-fail">脚底线</span> / <span className="text-primary">中线</span></Label>
                </span>
              </div>
            </div>

            <Tabs value={tab} onValueChange={setTab} className="min-h-0 min-w-0 flex-1 overflow-y-auto overscroll-contain pb-1">
              <TabsList>
                <TabsTrigger value="order">顺序与时长</TabsTrigger>
                <TabsTrigger value="retouch">像素修正{Object.values(edits).some(e => !isEmptyEdit(e)) ? ' ●' : ''}</TabsTrigger>
              </TabsList>
              <TabsContent value="order" className="flex flex-col gap-4">
                <OrderZone slots={slots} frames={frames} playPos={cur}
                  onRemove={id => setSlots(s => s.filter(x => x.id !== id))}
                  onMove={(i, d) => setSlots(s => (i + d < 0 || i + d >= s.length ? s : arrayMove(s, i, i + d)))}
                  onMsFocus={pushHistory} onMs={(id, v) => update(s => ({ ...s, slots: s.slots.map(x => (x.id === id ? { ...x, ms: v } : x)) }))} />
                <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
                  统一时长
                  <input type="number" min={20} max={5000} step={10} value={allMs} onChange={e => setAllMs(+e.target.value || ms)}
                    className="h-7 w-16 rounded-md border bg-background px-1.5 text-foreground" aria-label="统一时长" />
                  ms
                  <Button size="sm" variant="secondary" onClick={() => setSlots(s => s.map(x => ({ ...x, ms: Math.max(20, Math.min(5000, allMs)) })))}>应用到全部</Button>
                  <Button size="sm" variant="ghost" onClick={() => setSlots(s => s.map(x => ({ ...x, ms })))}>恢复默认 {ms}ms</Button>
                </div>
                <PoolZone total={total} frames={frames} used={used} onAppend={f => setSlots(s => [...s, slot(f, ms)])}
                  onRetouch={f => { setRetouchFrame(f); setTab('retouch') }} />
              </TabsContent>
              <TabsContent value="retouch">
                <FrameRetouch frames={frames} total={total} edits={edits} frame={retouchFrame} onFrame={setRetouchFrame}
                  onStroke={pushHistory} onEdits={fn => update(s => ({ ...s, edits: fn(s.edits) }))}
                  onCommit={fn => commit(s => ({ ...s, edits: fn(s.edits) }))} />
              </TabsContent>
            </Tabs>
          </div>
          <DragOverlay>{dragging != null && <FrameThumb img={frames[dragging - 1]} label={String(dragging)} active />}</DragOverlay>
        </DndContext>

        <DialogFooter className="shrink-0 flex-wrap gap-2 sm:justify-between">
          <div className="flex flex-wrap gap-2">
            <Button variant="ghost" size="icon" aria-label="撤销" title="撤销 (Ctrl+Z)" disabled={!past.length} onClick={undo}><Undo2Icon /></Button>
            <Button variant="ghost" size="icon" aria-label="重做" title="重做 (Ctrl+Shift+Z)" disabled={!future.length} onClick={redo}><Redo2Icon /></Button>
            <Button variant="secondary" onClick={() => setSlots(() => suggested.map(f => slot(f, ms)))}><SparklesIcon data-icon="inline-start" />建议帧序 {suggested.join(',')}</Button>
            <Button variant="secondary" onClick={() => setSlots(() => Array.from({ length: total }, (_, i) => slot(i + 1, ms)))}><ListRestartIcon data-icon="inline-start" />原始顺序</Button>
            <Button variant="ghost" onClick={() => setSlots(() => [])}><EraserIcon data-icon="inline-start" />清空</Button>
          </div>
          <div className="flex flex-wrap gap-2">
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

function OrderZone({ slots, frames, playPos, onRemove, onMove, onMs, onMsFocus }: {
  slots: Slot[]; frames: Frame[]; playPos: number; onRemove: (id: string) => void; onMove: (i: number, delta: -1 | 1) => void
  onMs: (id: string, ms: number) => void; onMsFocus: () => void
}) {
  const { setNodeRef, isOver } = useDroppable({ id: 'order' })
  const total = slots.reduce((a, s) => a + s.ms, 0)
  return (
    <section className="flex flex-col gap-1.5">
      <h3 className="text-xs text-muted-foreground">播放顺序（{slots.length} 帧 · 共 {total}ms）</h3>
      <div ref={setNodeRef} data-testid="order-zone"
        className={cn('flex min-h-[116px] flex-wrap gap-2 rounded-md border border-dashed p-2', isOver && 'border-primary bg-primary/5')}>
        <SortableContext items={slots.map(s => s.id)} strategy={horizontalListSortingStrategy}>
          {slots.map((s, i) => (
            <SortableFrame key={s.id} s={s} img={frames[s.frame - 1]} playing={i === playPos} index={i} count={slots.length}
              onRemove={() => onRemove(s.id)} onMove={d => onMove(i, d)} onMs={v => onMs(s.id, v)} onMsFocus={onMsFocus} />
          ))}
        </SortableContext>
        {slots.length === 0 && <span className="self-center text-xs text-muted-foreground">把帧拖到这里</span>}
      </div>
    </section>
  )
}

function SortableFrame({ s, img, playing, index, count, onRemove, onMove, onMs, onMsFocus }: {
  s: Slot; img?: Frame; playing: boolean; index: number; count: number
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
      <div className={cn('absolute inset-x-0 top-0 z-10 flex justify-center gap-0.5', tool)}>
        <Button size="icon-xs" variant="secondary" aria-label={`左移第 ${index + 1} 位（帧 ${s.frame}）`} disabled={index === 0}
          onPointerDown={stop} onClick={() => onMove(-1)}><ChevronLeftIcon /></Button>
        <Button size="icon-xs" variant="secondary" aria-label={`删除第 ${s.frame} 帧`} onPointerDown={stop} onClick={onRemove}><XIcon /></Button>
        <Button size="icon-xs" variant="secondary" aria-label={`右移第 ${index + 1} 位（帧 ${s.frame}）`} disabled={index === count - 1}
          onPointerDown={stop} onClick={() => onMove(1)}><ChevronRightIcon /></Button>
      </div>
      <FrameThumb img={img} label={String(s.frame)} active={playing} />
      <input type="number" min={20} max={5000} step={10} value={s.ms} aria-label={`第 ${index + 1} 位（帧 ${s.frame}）时长 ms`}
        onPointerDown={stop} onFocus={onMsFocus} onChange={e => onMs(Math.max(20, Math.min(5000, +e.target.value || 20)))}
        className="mt-1 h-6 w-full rounded border bg-background px-1 text-center text-[11px] tabular-nums" />
    </div>
  )
}

function PoolZone({ total, frames, used, onAppend, onRetouch }: {
  total: number; frames: Frame[]; used: (f: number) => number; onAppend: (f: number) => void; onRetouch: (f: number) => void
}) {
  const { setNodeRef, isOver } = useDroppable({ id: 'pool' })
  return (
    <section className="flex flex-col gap-1.5">
      <h3 className="text-xs text-muted-foreground">全部帧（生成顺序；拖进上方或点击追加到末尾；悬停后点铅笔去修正这一帧）</h3>
      <div ref={setNodeRef} className={cn('flex flex-wrap gap-2 rounded-md p-2', isOver && 'bg-fail/10')} data-testid="pool-zone">
        {Array.from({ length: total }, (_, i) => <PoolFrame key={i} f={i + 1} img={frames[i]} used={used(i + 1)} onAppend={onAppend} onRetouch={onRetouch} />)}
      </div>
    </section>
  )
}

function PoolFrame({ f, img, used, onAppend, onRetouch }: {
  f: number; img?: Frame; used: number; onAppend: (f: number) => void; onRetouch: (f: number) => void
}) {
  const { attributes, listeners, setNodeRef, isDragging } = useDraggable({ id: `pool-${f}` })
  const stop = (e: React.PointerEvent) => e.stopPropagation()
  return (
    <div ref={setNodeRef} className={cn('group relative touch-none', isDragging && 'opacity-40', used === 0 && 'opacity-50')} {...attributes} {...listeners}
      data-testid="pool-frame" data-frame={f} data-used={used}>
      <FrameThumb img={img} label={String(f)} onClick={() => onAppend(f)} />
      <div className="absolute top-1 right-1 opacity-0 group-hover:opacity-100 group-focus-within:opacity-100">
        <Button size="icon-xs" variant="secondary" aria-label={`修正第 ${f} 帧`} onPointerDown={stop} onClick={() => onRetouch(f)}><PencilIcon /></Button>
      </div>
      <span className={cn('absolute right-1 bottom-1 rounded px-1 text-[10px]', used === 0 ? 'bg-warn/80 text-black' : 'bg-background/80 text-muted-foreground')}>
        {used === 0 ? '未用' : `×${used}`}
      </span>
    </div>
  )
}
