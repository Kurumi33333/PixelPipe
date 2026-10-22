import {
  DndContext, DragOverlay, PointerSensor, closestCenter, pointerWithin, useDraggable, useDroppable, useSensor, useSensors,
  type CollisionDetection, type DragEndEvent, type DragStartEvent,
} from '@dnd-kit/core'
import { SortableContext, arrayMove, horizontalListSortingStrategy, useSortable } from '@dnd-kit/sortable'
import { CSS } from '@dnd-kit/utilities'
import { ChevronLeftIcon, ChevronRightIcon, EraserIcon, ListRestartIcon, SparklesIcon, XIcon } from 'lucide-react'
import type * as React from 'react'
import { useCallback, useRef, useState } from 'react'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import { Slider } from '@/components/ui/slider'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import type { Candidate } from './api'
import { FrameThumb, PixelPlayer, useFrames } from './pixel'

type Slot = { id: string; frame: number }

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
const slot = (frame: number): Slot => ({ id: `s${++slotSeq}`, frame })

/**
 * Frame-order editor. Drag frames from the pool into the play order (or click to
 * append), drag within the order to rearrange, drag out / press x to remove.
 * Keyboard: focus a frame, Space to pick up, arrows to move, Space to drop.
 */
export function OrderEditor({ pid, cand, ms, open, onOpenChange, onSave, saving }: {
  pid: string
  cand: Candidate
  ms: number
  open: boolean
  onOpenChange: (o: boolean) => void
  onSave: (order: number[]) => void
  saving: boolean
}) {
  const frames = useFrames(pid, cand, 'editor')
  const suggested = cand.report?.order?.order ?? []
  const [slots, setSlots] = useState<Slot[]>(() => (cand.play_order ?? suggested).map(slot))
  const [speed, setSpeed] = useState(ms)
  const [onion, setOnion] = useState(false)
  const [playPos, setPlayPos] = useState(0)
  const [dragging, setDragging] = useState<number | null>(null)
  const onPos = useCallback((p: number) => setPlayPos(p), [])
  const order = slots.map(s => s.frame)
  const total = frames.length || cand.report?.conversion?.native_sizes.length || 0

  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 4 } }),
  )
  const lastOver = useRef<string | null>(null)

  function onDragStart(e: DragStartEvent) {
    const id = String(e.active.id)
    setDragging(id.startsWith('pool-') ? Number(id.slice(5)) : slots.find(s => s.id === id)?.frame ?? null)
  }

  function onDragEnd(e: DragEndEvent) {
    setDragging(null)
    const a = String(e.active.id)
    const over = e.over ? String(e.over.id) : null
    lastOver.current = over
    if (a.startsWith('pool-')) {
      if (!over || over === 'pool') return
      const f = Number(a.slice(5))
      setSlots(s => {
        const at = over === 'order' ? s.length : s.findIndex(x => x.id === over)
        const n = [...s]
        n.splice(at < 0 ? s.length : at, 0, slot(f))
        return n
      })
      return
    }
    if (over === 'pool') { setSlots(s => s.filter(x => x.id !== a)); return } // dragged back to the pool: remove
    if (!over || over === 'order' || over === a) return // dropped elsewhere: snap back, never delete by accident
    setSlots(s => arrayMove(s, s.findIndex(x => x.id === a), s.findIndex(x => x.id === over)))
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[calc(100%-2rem)] overflow-y-auto sm:max-w-[min(64rem,calc(100%-2rem))]">
        <DialogHeader>
          <DialogTitle>候选 #{cand.id} · 帧序</DialogTitle>
          <DialogDescription>从下方拖帧进播放顺序（或点击追加），在顺序里拖动调整，拖回下方或按 × 删除。可以重复同一帧。每帧悬停或聚焦时有 ← × → 按钮，键盘用 Tab 选到按钮后回车。</DialogDescription>
        </DialogHeader>

        <DndContext sensors={sensors} collisionDetection={collision} onDragStart={onDragStart} onDragEnd={onDragEnd}
          onDragCancel={() => setDragging(null)}>
          <div className="flex gap-6">
            <div className="flex w-[300px] shrink-0 flex-col items-center gap-3">
              <PixelPlayer frames={frames} order={order.length ? order : [1]} ms={speed} zoom={4} onion={onion} highlight={onPos} />
              <div className="flex w-full flex-col gap-2">
                <Label className="text-xs text-muted-foreground">预览：每帧 {speed}ms</Label>
                <Slider min={40} max={400} step={10} value={speed} onValueChange={v => setSpeed(Array.isArray(v) ? v[0] : v)} aria-label="预览速度" />
              </div>
              <div className="flex items-center gap-2 self-start">
                <Checkbox id="onion" checked={onion} onCheckedChange={v => setOnion(v === true)} />
                <Label htmlFor="onion" className="text-xs text-muted-foreground">洋葱皮（叠上一帧）</Label>
              </div>
              <p className="text-[11px] text-muted-foreground">速度只影响预览；正式时长取项目动作组的设置（{ms}ms）。</p>
            </div>

            <div className="flex min-w-0 flex-1 flex-col gap-4">
              <OrderZone slots={slots} frames={frames} playPos={playPos}
                onRemove={id => setSlots(s => s.filter(x => x.id !== id))}
                onMove={(i, d) => setSlots(s => (i + d < 0 || i + d >= s.length ? s : arrayMove(s, i, i + d)))} />
              <PoolZone total={total} frames={frames} onAppend={f => setSlots(s => [...s, slot(f)])} />
            </div>
          </div>
          <DragOverlay>{dragging != null && <FrameThumb img={frames[dragging - 1]} label={String(dragging)} active />}</DragOverlay>
        </DndContext>

        <DialogFooter className="flex-wrap gap-2 sm:justify-between">
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" onClick={() => setSlots(suggested.map(slot))}><SparklesIcon data-icon="inline-start" />建议帧序 {suggested.join(',')}</Button>
            <Button variant="secondary" onClick={() => setSlots(Array.from({ length: total }, (_, i) => slot(i + 1)))}><ListRestartIcon data-icon="inline-start" />原始顺序</Button>
            <Button variant="ghost" onClick={() => setSlots([])}><EraserIcon data-icon="inline-start" />清空</Button>
          </div>
          <Button disabled={!order.length || saving} onClick={() => onSave(order)}>
            {saving && <Spinner data-icon="inline-start" />}保存帧序 {order.join(',')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function OrderZone({ slots, frames, playPos, onRemove, onMove }: {
  slots: Slot[]; frames: HTMLImageElement[]; playPos: number; onRemove: (id: string) => void; onMove: (i: number, delta: -1 | 1) => void
}) {
  const { setNodeRef, isOver } = useDroppable({ id: 'order' })
  return (
    <section className="flex flex-col gap-1.5">
      <h3 className="text-xs text-muted-foreground">播放顺序（{slots.length} 帧）</h3>
      <div ref={setNodeRef} data-testid="order-zone"
        className={cn('flex min-h-[96px] flex-wrap gap-2 rounded-md border border-dashed p-2', isOver && 'border-primary bg-primary/5')}>
        <SortableContext items={slots.map(s => s.id)} strategy={horizontalListSortingStrategy}>
          {slots.map((s, i) => (
            <SortableFrame key={s.id} s={s} img={frames[s.frame - 1]} playing={i === playPos} index={i} count={slots.length}
              onRemove={() => onRemove(s.id)} onMove={d => onMove(i, d)} />
          ))}
        </SortableContext>
        {slots.length === 0 && <span className="self-center text-xs text-muted-foreground">把帧拖到这里</span>}
      </div>
    </section>
  )
}

function SortableFrame({ s, img, playing, index, count, onRemove, onMove }: {
  s: Slot; img?: HTMLImageElement; playing: boolean; index: number; count: number
  onRemove: () => void; onMove: (delta: -1 | 1) => void
}) {
  const { attributes, listeners, setNodeRef, transform, transition, isDragging } = useSortable({ id: s.id })
  // Hover / focus toolbar: the keyboard path (Tab to a button, Enter) next to mouse dragging.
  const tool = 'opacity-0 group-hover:opacity-100 group-focus-within:opacity-100 focus-visible:opacity-100'
  const stop = (e: React.PointerEvent) => e.stopPropagation()
  return (
    <div ref={setNodeRef} style={{ transform: CSS.Transform.toString(transform), transition }}
      className={cn('group relative touch-none', isDragging && 'opacity-30')} {...attributes} {...listeners} tabIndex={-1}
      data-testid="order-slot" data-frame={s.frame}>
      <FrameThumb img={img} label={String(s.frame)} active={playing} />
      <div className={cn('absolute inset-x-0 -bottom-3 flex justify-center gap-0.5', tool)}>
        <Button size="icon-xs" variant="secondary" aria-label={`左移第 ${index + 1} 位（帧 ${s.frame}）`} disabled={index === 0}
          onPointerDown={stop} onClick={() => onMove(-1)}><ChevronLeftIcon /></Button>
        <Button size="icon-xs" variant="secondary" aria-label={`删除第 ${s.frame} 帧`} onPointerDown={stop} onClick={onRemove}><XIcon /></Button>
        <Button size="icon-xs" variant="secondary" aria-label={`右移第 ${index + 1} 位（帧 ${s.frame}）`} disabled={index === count - 1}
          onPointerDown={stop} onClick={() => onMove(1)}><ChevronRightIcon /></Button>
      </div>
    </div>
  )
}

function PoolZone({ total, frames, onAppend }: { total: number; frames: HTMLImageElement[]; onAppend: (f: number) => void }) {
  const { setNodeRef, isOver } = useDroppable({ id: 'pool' })
  return (
    <section className="flex flex-col gap-1.5">
      <h3 className="text-xs text-muted-foreground">全部帧（生成顺序；拖进上方，或点击追加到末尾）</h3>
      <div ref={setNodeRef} className={cn('flex flex-wrap gap-2 rounded-md p-2', isOver && 'bg-fail/10')} data-testid="pool-zone">
        {Array.from({ length: total }, (_, i) => <PoolFrame key={i} f={i + 1} img={frames[i]} onAppend={onAppend} />)}
      </div>
    </section>
  )
}

function PoolFrame({ f, img, onAppend }: { f: number; img?: HTMLImageElement; onAppend: (f: number) => void }) {
  const { attributes, listeners, setNodeRef, isDragging } = useDraggable({ id: `pool-${f}` })
  return (
    <div ref={setNodeRef} className={cn('touch-none', isDragging && 'opacity-40')} {...attributes} {...listeners}
      data-testid="pool-frame" data-frame={f}>
      <FrameThumb img={img} label={String(f)} onClick={() => onAppend(f)} />
    </div>
  )
}
