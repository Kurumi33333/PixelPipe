import { ArrowDownIcon, ArrowLeftIcon, ArrowRightIcon, ArrowUpIcon, EraserIcon, FlipHorizontal2Icon, RotateCcwIcon, Undo2Icon } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Button } from '@/components/ui/button'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import type { Edits, FrameEdit } from './api'
import { EMPTY_EDIT, frameH, frameW, isEmptyEdit, type Frame } from './frameEdit'
import { FrameThumb } from './pixel'
import { row, stack } from '@/components/layout'

const ZOOM = 6
const key = (f: number) => String(f)

/**
 * Per-frame pixel touch-ups: shift by whole pixels, flip, and erase (or restore) single pixels by painting
 * on the enlarged frame. Edits belong to the frame number, so every slot that plays it changes together.
 * The original frames are kept on the server, so any edit can be taken back.
 */
export function FrameRetouch({ frames, total, edits, frame, onFrame, onStroke, onEdits, onCommit }: {
  frames: Frame[]
  total: number
  edits: Edits
  frame: number
  onFrame: (f: number) => void
  /** called once when a paint stroke starts (history checkpoint) */
  onStroke: () => void
  /** edit change without history (used while painting) */
  onEdits: (fn: (e: Edits) => Edits) => void
  /** edit change as its own undo step */
  onCommit: (fn: (e: Edits) => Edits) => void
}) {
  const [tool, setTool] = useState<'erase' | 'restore'>('erase')
  const [grid, setGrid] = useState(true)
  const ref = useRef<HTMLCanvasElement>(null)
  const painting = useRef(false)
  const img = frames[frame - 1]
  const w = frameW(img), h = frameH(img)
  const edit: FrameEdit = edits[key(frame)] ?? EMPTY_EDIT
  const change = (fn: (e: FrameEdit) => FrameEdit) => (all: Edits): Edits => {
    const next = fn(all[key(frame)] ?? EMPTY_EDIT)
    const out = { ...all }
    if (isEmptyEdit(next)) delete out[key(frame)]
    else out[key(frame)] = next
    return out
  }

  useEffect(() => {
    const c = ref.current
    if (!c || !img) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    // checkerboard so transparent (erased) pixels are visible
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      ctx.fillStyle = (x + y) % 2 ? '#454c55' : '#3a4048'
      ctx.fillRect(x * ZOOM, y * ZOOM, ZOOM, ZOOM)
    }
    ctx.drawImage(img, 0, 0, w * ZOOM, h * ZOOM)
    if (grid) {
      ctx.fillStyle = 'rgba(255,255,255,0.07)'
      for (let x = 0; x <= w; x++) ctx.fillRect(x * ZOOM, 0, 1, h * ZOOM)
      for (let y = 0; y <= h; y++) ctx.fillRect(0, y * ZOOM, w * ZOOM, 1)
    }
  }, [img, w, h, grid])

  function paint(e: React.PointerEvent<HTMLCanvasElement>) {
    const r = e.currentTarget.getBoundingClientRect()
    const x = Math.floor((e.clientX - r.left) / (r.width / w)), y = Math.floor((e.clientY - r.top) / (r.height / h))
    if (x < 0 || y < 0 || x >= w || y >= h) return
    onEdits(change(ed => {
      const has = ed.erase.some(([ex, ey]) => ex === x && ey === y)
      if (tool === 'erase') return has ? ed : { ...ed, erase: [...ed.erase, [x, y]] }
      return has ? { ...ed, erase: ed.erase.filter(([ex, ey]) => !(ex === x && ey === y)) } : ed
    }))
  }

  const shift = (dx: number, dy: number) => onCommit(change(ed => ({ ...ed, dx: ed.dx + dx, dy: ed.dy + dy })))
  const allFlipped = total > 0 && Array.from({ length: total }, (_, i) => edits[key(i + 1)]?.flip).every(Boolean)

  return (
    <div className={stack('md')} data-testid="retouch">
      <div className={row('xs', { wrap: true })} role="group" aria-label="选择要修正的帧">
        {Array.from({ length: total }, (_, i) => (
          <div key={i} className={cn('relative', !isEmptyEdit(edits[key(i + 1)]) && 'after:absolute after:top-0.5 after:right-0.5 after:size-2 after:rounded-full after:bg-primary')}>
            <FrameThumb img={frames[i]} label={String(i + 1)} active={i + 1 === frame} zoom={0.75} onClick={() => onFrame(i + 1)} />
          </div>
        ))}
      </div>

      <div className={row('lg')}>
        <canvas ref={ref} width={w * ZOOM} height={h * ZOOM} style={{ width: w * ZOOM, height: h * ZOOM }}
          className="pixel max-w-none shrink-0 cursor-crosshair touch-none rounded-md" data-testid="retouch-canvas"
          onPointerDown={e => { e.currentTarget.setPointerCapture(e.pointerId); painting.current = true; onStroke(); paint(e) }}
          onPointerMove={e => painting.current && paint(e)}
          onPointerUp={() => { painting.current = false }} onPointerCancel={() => { painting.current = false }} />

        <div className={cn(stack('md'), 'min-w-0 text-sm')}>
          <div className={stack('xs')}>
            <span className="text-xs text-muted-foreground">画笔（在左边的大图上按住拖动）</span>
            <ToggleGroup variant="outline" size="sm" value={[tool]} onValueChange={v => v[0] && setTool(v[0] as 'erase' | 'restore')} aria-label="画笔">
              <ToggleGroupItem value="erase"><EraserIcon />擦除</ToggleGroupItem>
              <ToggleGroupItem value="restore"><Undo2Icon />还原</ToggleGroupItem>
            </ToggleGroup>
            <label className={cn(row('sm', { align: 'center' }), 'text-xs text-muted-foreground')}>
              <input type="checkbox" checked={grid} onChange={e => setGrid(e.target.checked)} />像素网格
            </label>
          </div>

          <div className={stack('xs')}>
            <span className="text-xs text-muted-foreground">平移整帧（每次 1 像素，当前 {edit.dx}, {edit.dy}）</span>
            <div className="grid w-fit grid-cols-3 gap-1">
              <span /><Button size="icon-sm" variant="secondary" aria-label="上移 1 像素" onClick={() => shift(0, -1)}><ArrowUpIcon /></Button><span />
              <Button size="icon-sm" variant="secondary" aria-label="左移 1 像素" onClick={() => shift(-1, 0)}><ArrowLeftIcon /></Button>
              <span />
              <Button size="icon-sm" variant="secondary" aria-label="右移 1 像素" onClick={() => shift(1, 0)}><ArrowRightIcon /></Button>
              <span /><Button size="icon-sm" variant="secondary" aria-label="下移 1 像素" onClick={() => shift(0, 1)}><ArrowDownIcon /></Button><span />
            </div>
          </div>

          <div className={row('xs', { wrap: true })}>
            <Button size="sm" variant={edit.flip ? 'default' : 'secondary'} onClick={() => onCommit(change(ed => ({ ...ed, flip: !ed.flip })))}>
              <FlipHorizontal2Icon data-icon="inline-start" />水平翻转此帧
            </Button>
            <Button size="sm" variant={allFlipped ? 'default' : 'secondary'}
              onClick={() => onCommit(all => {
                const out = { ...all }
                for (let f = 1; f <= total; f++) {
                  const next = { ...(all[key(f)] ?? EMPTY_EDIT), flip: !allFlipped }
                  if (isEmptyEdit(next)) delete out[key(f)]
                  else out[key(f)] = next
                }
                return out
              })}>
              <FlipHorizontal2Icon data-icon="inline-start" />翻转全部帧
            </Button>
            <Button size="sm" variant="ghost" disabled={isEmptyEdit(edits[key(frame)])} onClick={() => onCommit(change(() => EMPTY_EDIT))}>
              <RotateCcwIcon data-icon="inline-start" />复原此帧
            </Button>
          </div>
          <p className="max-w-[260px] text-[11px] text-muted-foreground">
            顺序是：先翻转，再平移，最后擦除；擦除的位置按你看到的画面记。修正不会重新跑 Gate，改完请自己确认脚底和轮廓。
          </p>
        </div>
      </div>
    </div>
  )
}
