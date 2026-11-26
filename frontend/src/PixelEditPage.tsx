// Pixel retouch workbench (handbook §67, §84): hand-edit one frame pixel by pixel. The four-view popup
// below edits a view's single still; the animation editor puts the same workbench on any frame of a motion (OrderEditor).
// Edits are stored as `candidates.edits[frame]` (paint + erase on top of the untouched `frames_orig`), so any retouch can be taken back.
// Costs no draw credits: this is the hand tool, unlike "改一处重抽" which asks the model.
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { BrushIcon, EraserIcon, GridIcon, HandIcon, LinkIcon, UnlinkIcon, MinusIcon, PaintBucketIcon, PlusIcon, PipetteIcon, Redo2Icon, RotateCcwIcon, SaveIcon, Undo2Icon, ZoomInIcon, ZoomOutIcon } from 'lucide-react'
import type * as React from 'react'
import { Fragment, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Slider } from '@/components/ui/slider'
import { Toggle } from '@/components/ui/toggle'
import { Tip } from '@/components/tip'
import { useConfirm } from '@/components/confirm'
import { Dialog, DialogContent, DialogTitle } from '@/components/ui/dialog'
import { notify } from '@/lib/notify'
import { Muted, row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { cn } from '@/lib/utils'
import { api, type FrameEdit } from './api'
import { applyEdit, EMPTY_EDIT, frameH, frameW, isEmptyEdit, opaqueBox, type Frame } from './frameEdit'
import { useFramesById } from './pixel'

const MAX_PIXELS = 8192
const MAX_BRUSH = 48   // brush side in picture pixels, [ and ] step it faster as it grows
const ORIGINAL_KEY = 'O'
// The cursor hotspot is the pipette tip at (2, 22) in the 24px SVG.
const PIPETTE_CURSOR = 'url("/pipette-cursor.svg") 2 22, crosshair'
type Tool = 'hand' | 'brush' | 'erase' | 'pick' | 'fill'
const TOOLS: { id: Tool; label: string; key: string; icon: typeof BrushIcon }[] = [
  { id: 'hand', label: '抓手（拖动画布）', key: 'H', icon: HandIcon },
  { id: 'brush', label: '画笔', key: 'B', icon: BrushIcon },
  { id: 'erase', label: '橡皮', key: 'E', icon: EraserIcon },
  { id: 'pick', label: '吸管', key: 'I', icon: PipetteIcon },
  { id: 'fill', label: '填充', key: 'G', icon: PaintBucketIcon },
]

const hex = (r: number, g: number, b: number) => '#' + [r, g, b].map(v => v.toString(16).padStart(2, '0')).join('')
const same = (e: FrameEdit, f: FrameEdit) => JSON.stringify(e) === JSON.stringify(f)

function pixelsOf(f: Frame): ImageData {
  const c = document.createElement('canvas')
  c.width = frameW(f); c.height = frameH(f)
  const ctx = c.getContext('2d', { willReadFrequently: true })!
  ctx.drawImage(f, 0, 0)
  return ctx.getImageData(0, 0, c.width, c.height)
}

/** Integer cells on the line between two pixels, so a fast stroke leaves no gaps. */
function line(x0: number, y0: number, x1: number, y1: number): [number, number][] {
  const out: [number, number][] = []
  const dx = Math.abs(x1 - x0), dy = -Math.abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1
  let err = dx + dy
  for (;;) {
    out.push([x0, y0])
    if (x0 === x1 && y0 === y1) break
    const e2 = 2 * err
    if (e2 >= dy) { err += dy; x0 += sx }
    if (e2 <= dx) { err += dx; y0 += sy }
  }
  return out
}

/** Undo history the workbench drives (the owner keeps it: the popup per still, the animation editor together with the play order). */
export type EditHistory = { checkpoint: () => void; undo: () => void; redo: () => void; canUndo: boolean; canRedo: boolean }

/** Width / height in percent (§144): − / + by 2 %, 50–150 %, a reset when changed. The caller decides which frames it applies to. */
/** 胖瘦 / 高矮: a slider and ± steps for each axis; the chain button links them so either one scales both by the same factor. */
export function ScaleControls({ sw, sh, label, onChange, onChangePair }: {
  sw: number; sh: number; label: string; onChange: (k: 'sw' | 'sh', v: number) => void
  /** one undo step for a linked change; without it a linked change is two onChange calls */
  onChangePair?: (sw: number, sh: number) => void
}) {
  const [linked, setLinked] = useState(false)
  const clamp = (v: number) => Math.min(150, Math.max(50, Math.round(v)))
  const set = (k: 'sw' | 'sh', v: number) => {
    const to = clamp(v)
    if (!linked) return onChange(k, to)
    // linked: both axes take the same factor; stop where either would leave 50-150
    const from = k === 'sw' ? sw : sh
    let f = to / from
    f = Math.min(f, 150 / Math.max(sw, sh)); f = Math.max(f, 50 / Math.min(sw, sh))
    const nw = clamp(sw * f), nh = clamp(sh * f)
    if (onChangePair) onChangePair(nw, nh)
    else { if (nw !== sw) onChange('sw', nw); if (nh !== sh) onChange('sh', nh) }
  }
  const reset = () => { if (onChangePair) onChangePair(100, 100); else { if (sw !== 100) onChange('sw', 100); if (sh !== 100) onChange('sh', 100) } }
  return (
    <div className={stack('xs')}>
      <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
        <span className="text-xs font-medium">{label}</span>
        <Button size="sm" variant="ghost" disabled={sw === 100 && sh === 100} onClick={reset}>还原</Button>
      </div>
      {([['sw', '宽', sw, '变瘦', '变胖'], ['sh', '高', sh, '变矮', '变高']] as const).map(([k, name, v, less, more]) => (
        <Fragment key={k}>
        {k === 'sh' && (
          <div className="flex justify-center" data-testid="scale-link">
            <Toggle size="sm" pressed={linked} onPressedChange={setLinked} aria-label="宽高等比" title={linked ? '宽和高已锁在一起，一起等比缩放；点一下解除' : '点一下把宽和高锁在一起，等比缩放'}>
              {linked ? <LinkIcon /> : <UnlinkIcon />}
            </Toggle>
          </div>
        )}
        <div className={row('xs', { align: 'center' })}>
          <span className="w-4 text-xs">{name}</span>
          <Button size="icon-sm" variant="secondary" aria-label={less} title={`${less} 2%`} disabled={v <= 50} onClick={() => set(k, v - 2)}><MinusIcon /></Button>
          <Slider className="min-w-24 flex-1" min={50} max={150} step={1} value={[v]} onValueChange={x => set(k, Array.isArray(x) ? x[0] : x)} aria-label={`${name}缩放`} />
          <Button size="icon-sm" variant="secondary" aria-label={more} title={`${more} 2%`} disabled={v >= 150} onClick={() => set(k, v + 2)}><PlusIcon /></Button>
          <span className="w-10 text-right text-xs tabular-nums">{v}%</span>
        </div>
        </Fragment>
      ))}
    </div>
  )
}

/** The popup: opened from a tile, it loads the candidate when shown. */
export function PixelEditDialog({ pid, candId, open, onClose }: { pid: string; candId: number; open: boolean; onClose: () => void }) {
  return open ? <PixelEditor key={`${pid}:${candId}`} pid={pid} candId={candId} onClose={onClose} /> : null
}

function PixelEditor({ pid, candId, onClose }: { pid: string; candId: number; onClose: () => void }) {
  const ask = useConfirm()
  const qc = useQueryClient()
  const candQ = useQuery({ queryKey: ['project', pid, 'candidate', candId], queryFn: () => api.candidate(pid, candId) })
  const palQ = useQuery({ queryKey: ['project', pid, 'candidate', candId, 'palette'], queryFn: () => api.palette(pid, candId), staleTime: Infinity })
  const cand = candQ.data
  const colors = useMemo(() => palQ.data?.colors ?? [], [palQ.data])
  // the untouched converted picture: frames_orig once a retouch exists, else the live frame
  const orig = useFramesById(pid, cand?.report ? candId : null, 1, '', cand?.edits ? 'frames_orig' : 'frames')[0] as Frame | undefined

  const saved: FrameEdit = cand?.edits?.['1'] ?? EMPTY_EDIT
  const [edit, setEdit] = useState<FrameEdit>(EMPTY_EDIT)
  const [past, setPast] = useState<FrameEdit[]>([])
  const [future, setFuture] = useState<FrameEdit[]>([])
  const [saving, setSaving] = useState(false)
  const saveInFlight = useRef(false)
  const closePending = useRef(false)
  const loaded = useRef(false)
  useEffect(() => {
    if (cand && !loaded.current) { loaded.current = true; setEdit({ ...EMPTY_EDIT, ...saved }) }
  }, [cand, saved])
  const history: EditHistory = {
    checkpoint: () => { setPast(p => [...p, edit]); setFuture([]) },
    undo: () => { if (!past.length) return; setFuture(f => [edit, ...f]); setEdit(past[past.length - 1]); setPast(past.slice(0, -1)) },
    redo: () => { if (!future.length) return; setPast(p => [...p, edit]); setEdit(future[0]); setFuture(future.slice(1)) },
    canUndo: past.length > 0, canRedo: future.length > 0,
  }

  const dirty = !same(isEmptyEdit(edit) ? EMPTY_EDIT : edit, isEmptyEdit(saved) ? EMPTY_EDIT : { ...EMPTY_EDIT, ...saved })
  const requestClose = async (open: boolean) => {
    if (open || saveInFlight.current || closePending.current) return
    if (dirty) {
      closePending.current = true
      const discard = await ask({
        title: '放弃未保存的精修？',
        cancelLabel: '继续编辑',
        confirmLabel: '放弃修改',
      })
      closePending.current = false
      if (!discard) return
    }
    onClose()
  }
  const save = async () => {
    if (!cand || !dirty || saveInFlight.current || closePending.current) return
    const next = edit
    const clearing = isEmptyEdit(next)
    saveInFlight.current = true
    setSaving(true)
    try {
      const r = await api.setOrder(pid, candId, { order: cand.play_order?.length ? cand.play_order : [1], edits: clearing ? {} : { '1': next } })
      qc.setQueryData(['project', pid, 'candidate', candId], r)
      setEdit(current => current === next ? { ...EMPTY_EDIT, ...r.edits?.['1'] } : current)
      await qc.invalidateQueries({ queryKey: ['project', pid] })
      notify.ok(clearing ? '已清除精修' : '精修已保存')
    } catch (e) {
      notify.fail('保存失败', e)
    } finally {
      saveInFlight.current = false
      setSaving(false)
    }
  }

  return (
    <Dialog open onOpenChange={requestClose}>
      <DialogContent className={cn(stack('sm'), 'h-[calc(100%-2rem)] overflow-hidden sm:max-w-[min(80rem,calc(100%-2rem))]')} data-testid="pixel-edit-dialog">
        {candQ.isError ? <DialogTitle>找不到这张图。</DialogTitle> : (
          <PixelWorkbench orig={orig} colors={colors} edit={edit} onEdit={setEdit} history={history} headerClassName="pr-8" onSave={save}
            title={<DialogTitle className="text-sm">像素精修 · #{candId}{isEmptyEdit(saved) ? '' : '（已精修）'}</DialogTitle>}
            actions={<>
              <Muted size="sm" role="status">{saving ? '正在保存…' : dirty ? '有未保存修改' : ''}</Muted>
              <Tip label="清除后可撤销，点击保存后生效" side="bottom">
                <Button size="sm" variant="outline" disabled={saving || isEmptyEdit(edit)} onClick={() => { history.checkpoint(); setEdit(EMPTY_EDIT) }}>
                  <RotateCcwIcon data-icon="inline-start" />清除精修
                </Button>
              </Tip>
              <Tip label="保存精修" kbd="Ctrl+S" side="bottom">
                <Button size="sm" disabled={!cand || !dirty || saving} onClick={save} aria-keyshortcuts="Control+S Meta+S" data-testid="pixel-save">
                  <SaveIcon data-icon="inline-start" />保存
                </Button>
              </Tip>
            </>}
            aside={<>
              <ScaleControls sw={edit.sw ?? 100} sh={edit.sh ?? 100} label="胖瘦 / 高矮" onChange={(k, v) => {
                history.checkpoint()
                setEdit(e => { const next = { ...e, [k]: v }; if (v === 100) delete next[k]; return next })
              }} onChangePair={(w, h) => {
                history.checkpoint()
                setEdit(e => { const next: FrameEdit = { ...e }; if (w === 100) delete next.sw; else next.sw = w; if (h === 100) delete next.sh; else next.sh = h; return next })
              }} />
              <Muted>变瘦以中线为轴，变高变矮脚底不动；先改体型再画，画过的点不会跟着缩放。</Muted>
              {cand?.status === 'approved' && <Muted>这张已采用：保存会同步改掉已采用的图；以它为底画出的图（3/4、动作）可能需要重抽。</Muted>}
              <Muted>手工修改不花生图次数。想让 AI 改一处，点图块上的魔棒。</Muted>
            </>} />
        )}
      </DialogContent>
    </Dialog>
  )
}

/**
 * The workbench itself: tools on the left, the zoomable canvas, palette and notes on the right. Controlled: `orig` is the untouched
 * frame, `edit` the hand edit drawn on top of it, and every change goes out through `onEdit`.
 */
export function PixelWorkbench({ orig, overlay, colors, edit, onEdit, history, title, actions, aside, headerClassName, className, onSave }: {
  orig?: Frame
  /** a picture laid see-through over the frame, feet on its feet and centred on it (the adopted view, to compare proportions) */
  overlay?: { img: Frame; opacity: number }
  colors: string[]
  edit: FrameEdit
  onEdit: (e: FrameEdit) => void
  history: EditHistory
  title: React.ReactNode
  /** right end of the options bar (save / restore) */
  actions?: React.ReactNode
  onSave?: () => void
  /** extra controls and notes under the palette */
  aside?: React.ReactNode
  headerClassName?: string
  className?: string
}) {
  // a stroke changes the edit several times between renders, so the latest one is kept here too
  const editRef = useRef(edit)
  useLayoutEffect(() => { editRef.current = edit }, [edit])
  const setEdit = useCallback((e: FrameEdit) => { editRef.current = e; onEdit(e) }, [onEdit])
  const { checkpoint, undo, redo } = history
  const [tool, setTool] = useState<Tool>('brush')
  const [selectedColor, setSelectedColor] = useState('')
  const [customColor, setCustomColor] = useState('')
  const color = selectedColor || colors[0] || ''
  const selectPaintColor = (next: string) => {
    setSelectedColor(next)
    if (tool === 'erase' || tool === 'pick') setTool('brush')
  }
  const [grid, setGrid] = useState(true)
  const [size, setSize] = useState(1)   // square brush, [ and ] change it
  const hover = useRef<[number, number] | null>(null)   // the cell under the pointer; a ref, so moving never re-renders
  const ring = useRef<HTMLCanvasElement>(null)   // the brush footprint, on its own canvas above the picture
  const [space, setSpace] = useState(false)   // hold Space to pan, like Photoshop
  const [panning, setPanning] = useState(false)   // the middle button is down
  const [alt, setAlt] = useState(false)
  const shownTool: Tool = space || panning ? 'hand' : alt ? 'pick' : tool
  const pan = useRef<{ x: number; y: number; l: number; t: number } | null>(null)
  const anchor = useRef<{ px: number; py: number; cx: number; cy: number } | null>(null)
  const lastEnd = useRef<[number, number] | null>(null)   // Shift+click draws a line from here
  const [previewByKey, setPreviewByKey] = useState(false)
  const [previewByButton, setPreviewByButton] = useState(false)
  const showOrig = previewByKey || previewByButton
  const workbench = useRef<HTMLDivElement>(null)

  const w = frameW(orig), h = frameH(orig)
  // zoom is the viewer's (wheel, +/-, fit)
  const stage = useRef<HTMLDivElement>(null)
  const [zoomV, setZoomV] = useState(0)
  const fit = useCallback(() => {
    // clientWidth, not getBoundingClientRect: the dialog opens with a zoom-in transform, which shrinks the measured box
    const el = stage.current
    if (el && w) setZoomV(Math.max(2, Math.min(40, Math.floor(Math.min((el.clientWidth - 48) / w, (el.clientHeight - 48) / h)))))
  }, [w, h])
  // until the user zooms by hand, the picture keeps fitting the stage as the dialog around it settles (pictures, palette and the
  // side columns load one after another, so the first measurement is often too small)
  const fitted = useRef(true)
  useEffect(() => {
    const el = stage.current
    if (!el || !w) return
    if (fitted.current) fit()
    const ro = new ResizeObserver(() => { if (fitted.current) fit() })
    ro.observe(el)
    return () => ro.disconnect()
  }, [w, fit])
  const zoom = zoomV || 8
  const zoomBy = (d: number, at?: { clientX: number; clientY: number }) => {
    fitted.current = false
    const r = canvas.current?.getBoundingClientRect()
    // the picture pixel under the cursor, measured on the canvas as it is drawn right now (never from a captured zoom value)
    if (at && r && w) anchor.current = { px: ((at.clientX - r.left) / r.width) * w, py: ((at.clientY - r.top) / r.height) * h, cx: at.clientX, cy: at.clientY }
    setZoomV(z => Math.max(1, Math.min(48, (z || 8) + d)))
  }
  // keep the pixel under the cursor where it was when zooming
  useLayoutEffect(() => {
    const a = anchor.current, el = stage.current, r = canvas.current?.getBoundingClientRect()
    anchor.current = null
    if (!a || !el || !r) return
    el.scrollLeft += r.left + (a.px / w) * r.width - a.cx
    el.scrollTop += r.top + (a.py / h) * r.height - a.cy
  }, [zoomV])  // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    const el = stage.current
    if (!el) return
    const wheel = (ev: WheelEvent) => { if (ev.shiftKey) return; ev.preventDefault(); zoomByRef.current(ev.deltaY < 0 ? 1 : -1, ev) }
    el.addEventListener('wheel', wheel, { passive: false })
    return () => el.removeEventListener('wheel', wheel)
  }, [w])
  const zoomByRef = useRef(zoomBy)
  useEffect(() => { zoomByRef.current = zoomBy })
  const shown = useMemo(() => (orig ? applyEdit(orig, showOrig ? undefined : edit) : undefined), [orig, edit, showOrig])
  // where the overlay's top-left lands in frame pixels: its feet on the frame's feet, its middle on the frame's middle
  const overlayImg = overlay?.img
  const overlayAt = useMemo(() => {
    const a = shown && opaqueBox(shown), b = overlayImg && opaqueBox(overlayImg)
    if (!a || !b) return null
    return [Math.round((a[0] + a[2]) / 2 - (b[0] + b[2]) / 2), a[3] - b[3]] as const
  }, [shown, overlayImg])

  const canvas = useRef<HTMLCanvasElement>(null)
  // layout effect: resizing a canvas clears it, so the redraw must land before the browser paints (an effect left one blank frame per zoom step)
  useLayoutEffect(() => {
    const c = canvas.current
    if (!c || !shown) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    ctx.clearRect(0, 0, c.width, c.height)   // the checkerboard is CSS now, so nothing else wipes the previous brush outline
    ctx.drawImage(shown, 0, 0, w * zoom, h * zoom)
    if (overlayAt && overlay) {
      ctx.globalAlpha = overlay.opacity
      ctx.drawImage(overlay.img, overlayAt[0] * zoom, overlayAt[1] * zoom, frameW(overlay.img) * zoom, frameH(overlay.img) * zoom)
      ctx.globalAlpha = 1
    }
    if (grid && zoom >= 6) {
      ctx.fillStyle = 'rgba(255,255,255,0.10)'
      for (let x = 1; x < w; x++) ctx.fillRect(x * zoom, 0, 1, h * zoom)
      for (let y = 1; y < h; y++) ctx.fillRect(0, y * zoom, w * zoom, 1)
    }
  }, [shown, overlay, overlayAt, w, h, zoom, grid])

  // Draw the tool footprint directly from the pointer events so it follows the cursor without lag.
  const drawRing = useCallback(() => {
    const c = ring.current
    if (!c) return
    const ctx = c.getContext('2d')!
    ctx.clearRect(0, 0, c.width, c.height)
    const at = hover.current
    if (!at) return
    const picking = shownTool === 'pick'
    if (picking ? zoom < 3 : showOrig || (shownTool !== 'brush' && shownTool !== 'erase')) return
    const footprint = picking ? 1 : size
    const o = Math.floor(footprint / 2)
    ctx.strokeStyle = shownTool === 'erase' ? '#ff6b6b' : '#ffffff'
    ctx.lineWidth = 1
    ctx.strokeRect((at[0] - o) * zoom + 0.5, (at[1] - o) * zoom + 0.5, footprint * zoom - 1, footprint * zoom - 1)
  }, [showOrig, shownTool, size, zoom])
  useLayoutEffect(drawRing, [drawRing, w, h])

  const put = (e: FrameEdit, x: number, y: number, mode: 'paint' | 'erase'): FrameEdit => {
    const paint = (e.paint ?? []).filter(([px, py]) => px !== x || py !== y)
    const erase = e.erase.filter(([px, py]) => px !== x || py !== y)
    return mode === 'paint' ? { ...e, paint: [...paint, [x, y, color]], erase } : { ...e, paint, erase: [...erase, [x, y]] }
  }
  const cellAt = (ev: React.PointerEvent): [number, number] | null => {
    const r = canvas.current!.getBoundingClientRect()
    const x = Math.floor(((ev.clientX - r.left) / r.width) * w), y = Math.floor(((ev.clientY - r.top) / r.height) * h)
    return x >= 0 && y >= 0 && x < w && y < h ? [x, y] : null
  }
  const last = useRef<[number, number] | null>(null)
  const stroke = (cells: [number, number][]) => {
    let e = editRef.current
    const o = Math.floor(size / 2)
    for (const [cx, cy] of cells) for (let dy = 0; dy < size; dy++) for (let dx = 0; dx < size; dx++) {
      const x = cx - o + dx, y = cy - o + dy
      if (x >= 0 && y >= 0 && x < w && y < h) e = put(e, x, y, tool === 'erase' ? 'erase' : 'paint')
    }
    if ((e.paint?.length ?? 0) > MAX_PIXELS || e.erase.length > MAX_PIXELS) { notify.fail('改动的像素太多了'); return }
    setEdit(e)
  }
  const flood = (x: number, y: number) => {
    if (!shown || !color) return
    const d = pixelsOf(shown).data
    const at = (i: number) => (d[i * 4 + 3] === 0 ? 'clear' : hex(d[i * 4], d[i * 4 + 1], d[i * 4 + 2]))
    const target = at(y * w + x)
    if (target === color) return
    const seen = new Uint8Array(w * h), todo = [y * w + x], hit: [number, number][] = []
    while (todo.length) {
      const i = todo.pop()!
      if (seen[i]) continue
      seen[i] = 1
      if (at(i) !== target) continue
      hit.push([i % w, Math.floor(i / w)])
      if (hit.length > MAX_PIXELS) break
      const px = i % w
      if (px > 0) todo.push(i - 1)
      if (px < w - 1) todo.push(i + 1)
      if (i >= w) todo.push(i - w)
      if (i < w * (h - 1)) todo.push(i + w)
    }
    if (hit.length > 2000) { notify.fail('这块区域太大，不适合填充', '填充只用来补小块，请改用画笔'); return }
    checkpoint()
    setEdit(hit.reduce((e, [px, py]) => put(e, px, py, 'paint'), editRef.current))
  }
  const onDown = (ev: React.PointerEvent) => {
    const temporaryPick = alt || ev.altKey
    if (space || panning || (tool === 'hand' && !temporaryPick) || ev.button !== 0) return
    const c = cellAt(ev)
    if (!c || !shown) return
    ev.currentTarget.setPointerCapture(ev.pointerId)
    if (tool === 'pick' || temporaryPick) {
      const d = pixelsOf(shown).data, i = (c[1] * w + c[0]) * 4
      if (d[i + 3] === 0) return
      const got = hex(d[i], d[i + 1], d[i + 2])
      setSelectedColor(got)
      if (!colors.includes(got)) setCustomColor(got)
      if (!temporaryPick) setTool('brush')
      return
    }
    if (showOrig || (tool !== 'erase' && !color)) return
    if (tool === 'fill') { flood(c[0], c[1]); return }
    checkpoint()
    last.current = c
    stroke(ev.shiftKey && lastEnd.current ? line(lastEnd.current[0], lastEnd.current[1], c[0], c[1]) : [c])   // Shift = straight line from the last point
    lastEnd.current = c
  }
  const onMove = (ev: React.PointerEvent) => {
    const at = cellAt(ev)
    if (hover.current?.[0] !== at?.[0] || hover.current?.[1] !== at?.[1]) { hover.current = at; drawRing() }
    if (showOrig || ev.altKey || !last.current || (shownTool !== 'brush' && shownTool !== 'erase')) return
    const c = at
    if (!c || (c[0] === last.current[0] && c[1] === last.current[1])) return
    stroke(line(last.current[0], last.current[1], c[0], c[1]))
    last.current = c
    lastEnd.current = c
  }
  const onUp = () => { last.current = null }
  // pan with the middle button or Space + drag, anywhere on the stage (not only on the picture)
  const panDown = (ev: React.PointerEvent<HTMLDivElement>) => {
    if (!(space || (tool === 'hand' && !alt && !ev.altKey) || ev.button === 1)) return
    if (ev.button > 1) return
    ev.preventDefault()
    ev.currentTarget.setPointerCapture(ev.pointerId)
    setPanning(true)
    pan.current = { x: ev.clientX, y: ev.clientY, l: ev.currentTarget.scrollLeft, t: ev.currentTarget.scrollTop }
  }
  const panMove = (ev: React.PointerEvent<HTMLDivElement>) => {
    if (!pan.current) return
    ev.currentTarget.scrollLeft = pan.current.l - (ev.clientX - pan.current.x)
    ev.currentTarget.scrollTop = pan.current.t - (ev.clientY - pan.current.y)
  }

  useEffect(() => {
    const down = (ev: KeyboardEvent) => {
      const target = ev.target instanceof Element ? ev.target : null
      const dialog = target?.closest('[role="dialog"]')
      if (ev.defaultPrevented || target?.closest('input,textarea,select,[contenteditable="true"]') ||
        (dialog && !dialog.contains(workbench.current))) return
      const mod = ev.ctrlKey || ev.metaKey, key = ev.key.toLowerCase()
      if (key === 'alt' && !mod) {
        ev.preventDefault()
        onUp()
        setAlt(true)
        return
      }
      if (mod && key === 's' && onSave) { ev.preventDefault(); if (!ev.repeat) onSave(); return }
      if (mod && key === 'z') { ev.preventDefault(); if (ev.shiftKey) redo(); else undo(); return }
      if (mod && key === 'y') { ev.preventDefault(); redo(); return }
      if (mod && key === '0') { ev.preventDefault(); fitted.current = true; fit(); return }
      if (mod && key === '1') { ev.preventDefault(); fitted.current = false; setZoomV(8); return }
      if (mod && (key === '=' || key === '+')) { ev.preventDefault(); zoomBy(1); return }
      if (mod && key === '-') { ev.preventDefault(); zoomBy(-1); return }
      if (mod) return
      if (key === ORIGINAL_KEY.toLowerCase() && !ev.altKey) {
        ev.preventDefault()
        onUp()
        setPreviewByKey(true)
        return
      }
      if (ev.key === ' ') { ev.preventDefault(); setSpace(true); return }
      if (key === '[') { setSize(n => Math.max(1, n - (n > 16 ? 4 : n > 8 ? 2 : 1))); return }
      if (key === ']') { setSize(n => Math.min(MAX_BRUSH, n + (n >= 16 ? 4 : n >= 8 ? 2 : 1))); return }
      if (key === 'x') { setTool(t => (t === 'erase' ? 'brush' : 'erase')); return }
      const t = TOOLS.find(x => x.key.toLowerCase() === key)
      if (t) setTool(t.id)
    }
    const up = (ev: KeyboardEvent) => {
      if (ev.key === ' ') setSpace(false)
      if (ev.key === 'Alt') {
        if (alt) ev.preventDefault()
        setAlt(false)
      }
      if (ev.key.toLowerCase() === ORIGINAL_KEY.toLowerCase()) setPreviewByKey(false)
    }
    const resetHeldControls = () => {
      setSpace(false)
      setAlt(false)
      setPreviewByKey(false)
      setPreviewByButton(false)
    }
    window.addEventListener('keydown', down)
    window.addEventListener('keyup', up)
    window.addEventListener('blur', resetHeldControls)
    return () => {
      window.removeEventListener('keydown', down)
      window.removeEventListener('keyup', up)
      window.removeEventListener('blur', resetHeldControls)
    }
  })

  const painted = edit.paint?.length ?? 0
  const swatchClass = 'size-5 shrink-0 rounded-sm ring-1 ring-inset ring-foreground/25'
  const selectedSwatchClass = 'ring-2 ring-foreground ring-offset-1 ring-offset-popover'
  const tools = (
    <div className={cn(stack('xs'), 'w-9 shrink-0')} role="toolbar" aria-label="工具" aria-orientation="vertical">
      {TOOLS.map(t => (
        <Tip key={t.id} label={t.id === 'pick' ? '吸管（按住 Alt 临时切换）' : t.label} kbd={t.key} side="right"><Button size="icon-sm" variant={shownTool === t.id ? 'default' : 'ghost'} aria-pressed={shownTool === t.id} aria-label={t.label} onClick={() => setTool(t.id)}><t.icon /></Button></Tip>
      ))}
    </div>
  )
  return (
    <div ref={workbench} className={cn(stack('sm'), 'min-h-0 flex-1', className)}>
      {/* options bar, like Photoshop's: title on the left, view and history in the middle, save on the right */}
      <div className={cn(row('sm', { align: 'center', wrap: true }), headerClassName)}>
        {title}
        <div className={row('xs', { align: 'center' })}>
          <Tip label="撤销" kbd="Ctrl Z" side="bottom"><Button size="icon-sm" variant="ghost" aria-label="撤销" disabled={!history.canUndo} onClick={undo}><Undo2Icon /></Button></Tip>
          <Tip label="重做" kbd="Ctrl Y" side="bottom"><Button size="icon-sm" variant="ghost" aria-label="重做" disabled={!history.canRedo} onClick={redo}><Redo2Icon /></Button></Tip>
          <Tip label="缩小" kbd="滚轮" side="bottom"><Button size="icon-sm" variant="ghost" aria-label="缩小" onClick={() => zoomBy(-1)}><ZoomOutIcon /></Button></Tip>
          <Tip label="适合窗口" kbd="Ctrl 0" side="bottom"><Press className="w-12 text-center text-xs tabular-nums hover:underline" onClick={() => { fitted.current = true; fit() }}>{zoom * 100}%</Press></Tip>
          <Tip label="放大" kbd="滚轮" side="bottom"><Button size="icon-sm" variant="ghost" aria-label="放大" onClick={() => zoomBy(1)}><ZoomInIcon /></Button></Tip>
          <Tip label="画笔变小" kbd="[" side="bottom"><Button size="icon-sm" variant="ghost" aria-label="画笔变小" disabled={size <= 1} onClick={() => setSize(n => n - 1)}>−</Button></Tip>
          <Tip label="画笔大小" kbd="[ ]" side="bottom"><span className="w-10 text-center text-xs tabular-nums">{size}px</span></Tip>
          <Tip label="画笔变大" kbd="]" side="bottom"><Button size="icon-sm" variant="ghost" aria-label="画笔变大" disabled={size >= MAX_BRUSH} onClick={() => setSize(n => Math.min(MAX_BRUSH, n + 1))}>+</Button></Tip>
          <Tip label="像素网格" side="bottom"><Button size="icon-sm" variant={grid ? 'secondary' : 'ghost'} aria-pressed={grid} aria-label="网格" onClick={() => setGrid(g => !g)}><GridIcon /></Button></Tip>
          <Tip label="松开回到编辑画面" kbd={ORIGINAL_KEY} side="bottom">
            <Button size="sm" variant={showOrig ? 'secondary' : 'ghost'} aria-pressed={showOrig} aria-keyshortcuts={ORIGINAL_KEY}
              onPointerDown={e => { if (e.button === 0) setPreviewByButton(true) }}
              onPointerUp={() => setPreviewByButton(false)} onPointerLeave={() => setPreviewByButton(false)} onPointerCancel={() => setPreviewByButton(false)}
              onKeyDown={e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); setPreviewByButton(true) } }}
              onKeyUp={e => { if (e.key === ' ' || e.key === 'Enter') setPreviewByButton(false) }}
              onBlur={() => setPreviewByButton(false)}>按住看原图</Button>
          </Tip>
        </div>
        {actions && <div className={cn(row('xs', { align: 'center' }), 'ml-auto')}>{actions}</div>}
      </div>
      <div className={cn(row('sm'), 'min-h-0 flex-1')}>
        {tools}
        {/* w-0: the stage takes the room it is given and scrolls; the zoomed canvas must never widen the page or dialog around it */}
        <div ref={stage} onPointerDown={panDown} onPointerMove={panMove} onPointerUp={() => { pan.current = null; setPanning(false) }} onPointerCancel={() => { pan.current = null; setPanning(false) }} onMouseDown={ev => { if (ev.button === 1) ev.preventDefault() }} onAuxClick={ev => ev.preventDefault()}
          style={{ cursor: shownTool === 'hand' ? 'grab' : undefined }} className="grid min-h-0 w-0 min-w-0 flex-1 place-items-center overflow-auto rounded-lg bg-stage p-3 [scrollbar-gutter:stable]">
          <div className="relative m-auto" style={{ width: w * zoom, height: h * zoom }}>
          <canvas ref={canvas} width={w * zoom} height={h * zoom} style={{ width: w * zoom, height: h * zoom, touchAction: 'none', backgroundImage: 'repeating-conic-gradient(#3a4048 0% 25%, #2f343b 0% 50%)', backgroundSize: `${zoom * 2}px ${zoom * 2}px`, cursor: shownTool === 'hand' ? 'grab' : shownTool === 'pick' ? PIPETTE_CURSOR : 'crosshair' }}
            className="pixel block" data-testid="pixel-canvas" onPointerDown={onDown} onPointerMove={onMove} onPointerUp={onUp} onPointerCancel={onUp} onPointerLeave={() => { hover.current = null; drawRing() }} />
            <canvas ref={ring} width={w * zoom} height={h * zoom} aria-hidden className="pointer-events-none absolute inset-0" />
          </div>
        </div>
        {/* runs to the dialog's right edge (-mr-4 undoes its padding) so a scrollbar, if the notes ever need one, sits on that edge */}
        <div className={cn(stack('md'), '-mr-4 w-56 shrink-0 overflow-y-auto pr-4 [scrollbar-gutter:stable]')}>
          <div className={stack('xs')}>
            <div className={cn(row('xs', { align: 'center' }), 'justify-between text-xs')}>
              <span className="font-medium">调色板</span>
              {color && <Muted>当前色 {color.toUpperCase()}</Muted>}
            </div>
            <div className={row('xs', { align: 'center' })} role="group" aria-label="调色板">
              {colors.map(c => (
                <Tip key={c} label={c.toUpperCase()} side="bottom"><Press aria-pressed={c === color} aria-label={c} data-testid="swatch"
                  onClick={() => selectPaintColor(c)} style={{ background: c }}
                  className={cn(swatchClass, c === color && selectedSwatchClass)} /></Tip>
              ))}
              <label title="自定义颜色" style={{ background: customColor || undefined }}
                className={cn(swatchClass, 'relative grid place-items-center focus-within:ring-2 focus-within:ring-ring',
                  customColor && customColor === color && !colors.includes(color) && selectedSwatchClass)}>
                {!customColor && <PlusIcon aria-hidden className="size-3" />}
                <Input type="color" aria-label="自定义颜色" className="absolute inset-0 size-full cursor-pointer opacity-0"
                  value={customColor || color || '#000000'}
                  onClick={() => { if (customColor) selectPaintColor(customColor) }}
                  onChange={e => { setCustomColor(e.target.value); selectPaintColor(e.target.value) }} />
              </label>
            </div>
          </div>
          <Muted>{w}×{h} 像素 · 画了 {painted} 格，擦了 {edit.erase.length} 格。</Muted>
          {aside}
          <Muted>滚轮缩放（以光标为中心）· 抓手（H）、空格或中键拖动平移 · [ ] 画笔大小 · X 画笔/橡皮互换 · 按住 Alt 临时吸色 · Shift 点击画直线 · Ctrl+0 适合窗口 · Ctrl+1 800%。</Muted>
        </div>
      </div>
    </div>
  )
}
