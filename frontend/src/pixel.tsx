// Pixel-art rendering stays on <canvas>: integer zoom, no smoothing, exact frame timing.
// (Motion animates the UI around it, never the sprite frames themselves.)
import { useEffect, useMemo, useRef, useState } from 'react'
import { Press } from '@/components/press'
import { cn } from '@/lib/utils'
import { api, type Candidate } from './api'
import { frameH, frameW, type Frame } from './frameEdit'

const blackEdges = new WeakMap<HTMLImageElement, HTMLCanvasElement | HTMLImageElement>()
/** The same picture with its outermost pixels (opaque, with a transparent 4-neighbour) set to pure black: a straight replacement,
 *  nothing added and nothing thickened. For display only; the asset files are never touched. */
export function withBlackEdges(im: HTMLImageElement): HTMLCanvasElement | HTMLImageElement {
  const hit = blackEdges.get(im)
  if (hit) return hit
  let out: HTMLCanvasElement | HTMLImageElement = im
  try {
    const w = im.naturalWidth, h = im.naturalHeight
    const c = document.createElement('canvas'); c.width = w; c.height = h
    const ctx = c.getContext('2d', { willReadFrequently: true })!
    ctx.drawImage(im, 0, 0)
    const src = ctx.getImageData(0, 0, w, h), d = src.data
    const solid = (x: number, y: number) => x >= 0 && y >= 0 && x < w && y < h && d[(y * w + x) * 4 + 3] > 0
    const edge: number[] = []
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      if (solid(x, y) && !(solid(x - 1, y) && solid(x + 1, y) && solid(x, y - 1) && solid(x, y + 1))) edge.push((y * w + x) * 4)
    }
    for (const i of edge) { d[i] = 0; d[i + 1] = 0; d[i + 2] = 0 }
    ctx.putImageData(src, 0, 0)
    out = c
  } catch { /* not readable: show the picture as it is */ }
  blackEdges.set(im, out)
  return out
}

/** Cache-buster that changes when a candidate's pixels are re-edited. */
export const frameBust = (c: { rev?: string; edits?: unknown; report?: { order?: { mean_step: number } } | null }) =>
  c.rev ?? `${c.report?.order?.mean_step ?? ''}${c.edits ? `-${hash(JSON.stringify(c.edits))}` : ''}`
function hash(s: string) { let h = 0; for (let i = 0; i < s.length; i++) h = (h * 31 + s.charCodeAt(i)) | 0; return (h >>> 0).toString(36) }

/** Load a candidate's frames (generation order, 1-based file names) as images. */
export function useFrames(pid: string, cand: Candidate | null, bust: string, dir = 'frames') {
  return useFramesById(pid, cand?.id ?? null, cand?.report?.conversion?.native_sizes.length ?? 0, bust, dir)
}

/** Same, when only the candidate id and its frame count are known (matrix thumbnails). */
export function useFramesById(pid: string, cid: number | null, n: number, bust = '', dir = 'frames') {
  const [frames, setFrames] = useState<HTMLImageElement[]>([])
  useEffect(() => {
    if (cid == null || !n) { setFrames([]); return }
    let alive = true
    Promise.all(
      Array.from({ length: n }, (_, i) => new Promise<HTMLImageElement>((ok, bad) => {
        const im = new Image()
        im.onload = () => ok(im)
        im.onerror = bad
        im.src = api.file(pid, cid, `${dir}/${String(i + 1).padStart(2, '0')}.png`, bust)
      })),
    ).then(f => alive && setFrames(f)).catch(() => alive && setFrames([]))
    return () => { alive = false }
  }, [pid, cid, n, bust, dir])
  return frames
}

/** The opaque box of a frame, in art pixels (null when empty). */
export function opaqueBox(f: Frame) {
  const w = frameW(f), h = frameH(f)
  if (!w) return null
  const c = document.createElement('canvas'); c.width = w; c.height = h
  const x = c.getContext('2d', { willReadFrequently: true })!
  x.drawImage(f, 0, 0)
  const d = x.getImageData(0, 0, w, h).data
  let t = h, b = -1, l = w, r = -1
  for (let y = 0; y < h; y++) for (let i = 0; i < w; i++) if (d[(y * w + i) * 4 + 3] > 0) { if (y < t) t = y; if (y > b) b = y; if (i < l) l = i; if (i > r) r = i }
  return b < 0 ? null : { top: t, bottom: b, left: l, right: r, height: b - t + 1 }
}

/** Minimum stage in art pixels, expanded to fit the sprite's full outline. `ground` is the foot row.
 *  `mark` and `band` show reference heights as guides. */
export type Stage = { w: number; h: number; ground: number; mark?: number; band?: [number, number] }
export const STAGE_FIGURE: Stage = { w: 64, h: 84, ground: 78 }

const STAGE = '#3a4048' // keep in sync with --stage in index.css

/** Looping player: draws frames[order[i]-1] for durations[i] (or `ms`) at integer zoom. `seek` jumps to a position
 *  (use with playing=false to step); `guides` draws a foot line and a centre line over the sprite. */
export function PixelPlayer({ frames, order, ms, durations, zoom = 3, playing = true, onion = false, highlight, seek, guides, stage: minStage, crop = false, className }: {
  frames: Frame[]
  /** extra classes for the canvas, e.g. max-h-full max-w-full to shrink a big sprite into a fixed box */
  className?: string
  order: number[]
  ms: number
  durations?: number[] | null
  zoom?: number
  playing?: boolean
  onion?: boolean
  highlight?: (pos: number) => void
  seek?: number
  guides?: { baseline?: number; centerX?: number } | null
  stage?: Stage
  /** show only the part of the frame the figure is in (a game frame has a lot of empty room around it), so a tile is filled by the figure, not by the margin */
  crop?: boolean
}) {
  const ref = useRef<HTMLCanvasElement>(null)
  const [pos, setPos] = useState(0)
  const fw = frameW(frames[0])
  const fh = frameH(frames[0])
  // One placement for the whole clip, based on the union of its visible pixels.
  const hasStage = Boolean(minStage)
  const place = useMemo(() => {
    if (!hasStage) return null
    const bs = frames.map(opaqueBox).filter((b): b is NonNullable<ReturnType<typeof opaqueBox>> => b != null)
    if (!bs.length) return { feet: fh - 1, cx: fw / 2, width: 0, height: 0 }
    const left = Math.min(...bs.map(b => b.left))
    const right = Math.max(...bs.map(b => b.right))
    const top = Math.min(...bs.map(b => b.top))
    const feet = Math.max(...bs.map(b => b.bottom))
    return { feet, cx: (left + right + 1) / 2, width: right - left + 1, height: feet - top + 1 }
  }, [frames, hasStage, fw, fh])
  const stage = useMemo(() => {
    if (!minStage || !place) return minStage
    const margin = 3
    const w = Math.max(minStage.w, place.width + 2 * margin)
    const height = Math.max(place.height, minStage.mark ?? 0, minStage.band?.[1] ?? 0)
    const ground = Math.max(minStage.ground, height + margin - 1)
    return { ...minStage, w, h: minStage.h + ground - minStage.ground, ground }
  }, [minStage, place])
  // crop window: the figure's box over all frames, widened to a minimum window anchored at its feet and centre (so figures of similar size keep a similar scale from tile to tile)
  const win = useMemo(() => {
    if (!crop || stage) return null
    const bs = frames.map(opaqueBox).filter((b): b is NonNullable<ReturnType<typeof opaqueBox>> => b != null)
    if (!bs.length) return null
    const l = Math.min(...bs.map(b => b.left)), r = Math.max(...bs.map(b => b.right)) + 1, t = Math.min(...bs.map(b => b.top)), bt = Math.max(...bs.map(b => b.bottom)) + 1
    const cw = Math.min(fw, Math.max(r - l + 6, 56)), ch = Math.min(fh, Math.max(bt - t + 6, 76))
    const x = Math.min(Math.max(Math.round((l + r) / 2 - cw / 2), 0), fw - cw), y = Math.min(Math.max(bt + 3 - ch, 0), fh - ch)
    return { x, y, w: cw, h: ch }
  }, [crop, stage, frames, fw, fh])
  const w = stage ? stage.w : win ? win.w : fw
  const h = stage ? stage.h : win ? win.h : fh
  const delay = durations?.[pos % Math.max(order.length, 1)] ?? ms

  useEffect(() => {
    if (!playing || order.length < 2) return
    const t = setTimeout(() => setPos(p => (p + 1) % order.length), delay)
    return () => clearTimeout(t)
  }, [playing, pos, delay, order.length])

  useEffect(() => { if (seek != null) setPos(seek) }, [seek])
  useEffect(() => { highlight?.(pos % Math.max(order.length, 1)) }, [pos, order.length, highlight])

  useEffect(() => {
    const c = ref.current
    if (!c || !w || !fw) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    ctx.fillStyle = STAGE
    ctx.fillRect(0, 0, c.width, c.height)
    const put = (c: CanvasRenderingContext2D, im: Frame) => {
      if (win && !stage) { c.drawImage(im, win.x, win.y, win.w, win.h, 0, 0, w * zoom, h * zoom); return }
      if (!stage || !place) { c.drawImage(im, 0, 0, w * zoom, h * zoom); return }
      c.drawImage(im, Math.round((stage.w / 2 - place.cx) * zoom), Math.round((stage.ground - place.feet) * zoom), fw * zoom, fh * zoom)
    }
    const p = pos % order.length
    if (onion && order.length > 1) {
      ctx.globalAlpha = 0.3
      const prev = frames[order[(p - 1 + order.length) % order.length] - 1]
      if (prev) put(ctx, prev)
      ctx.globalAlpha = 1
    }
    const f = frames[order[p] - 1]
    if (f) put(ctx, f)
    if (stage?.band) { ctx.fillStyle = 'rgba(120, 220, 160, 0.10)'; ctx.fillRect(0, (stage.ground + 1 - stage.band[1]) * zoom, w * zoom, (stage.band[1] - stage.band[0]) * zoom) }
    if (stage?.mark) { ctx.fillStyle = 'rgba(125, 211, 252, 0.55)'; ctx.fillRect(0, (stage.ground + 1 - stage.mark) * zoom, w * zoom, 1) }
    if (stage) { ctx.fillStyle = 'rgba(255, 255, 255, 0.25)'; ctx.fillRect(0, (stage.ground + 1) * zoom, w * zoom, 1) }
    if (guides) {
      ctx.fillStyle = 'rgba(255, 90, 90, 0.75)'
      if (guides.baseline != null && guides.baseline >= 0) ctx.fillRect(0, (guides.baseline + 1) * zoom - 1, w * zoom, 1)
      ctx.fillStyle = 'rgba(90, 200, 255, 0.55)'
      if (guides.centerX != null) ctx.fillRect(Math.round(guides.centerX * zoom) - 1, 0, 1, h * zoom)
    }
  }, [pos, frames, order, zoom, w, h, fw, fh, onion, guides, stage, place, win])

  if (!fw) return <div className="grid place-items-center text-muted-foreground" style={{ width: 64 * zoom, height: 80 * zoom }}>…</div>
  return <canvas ref={ref} className={cn('pixel rounded-md', className)} width={w * zoom} height={h * zoom} data-testid="pixel-player" />
}

/** Static frame thumbnail (also used as drag handle / overlay). */
export function FrameThumb({ img, zoom = 1, label, active, onClick }: {
  img?: Frame; zoom?: number; label?: string; active?: boolean; onClick?: () => void
}) {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const c = ref.current
    if (!c || !img) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    ctx.fillStyle = STAGE
    ctx.fillRect(0, 0, c.width, c.height)
    ctx.drawImage(img, 0, 0, frameW(img) * zoom, frameH(img) * zoom)
  }, [img, zoom])
  const w = (frameW(img) || 64) * zoom
  const h = (frameH(img) || 80) * zoom
  const body = (
    <>
      <canvas ref={ref} className="pixel block rounded-sm" width={w} height={h} />
      {label && <span className="absolute top-0.5 left-1 text-[11px] text-muted-foreground">{label}</span>}
    </>
  )
  const cls = cn('relative block shrink-0 rounded-md border bg-background', active ? 'border-primary' : 'border-border', onClick && 'hover:border-primary')
  return onClick
    ? <Press onClick={onClick} className={cls} aria-label={`第 ${label} 帧`}>{body}</Press>
    : <div className={cls}>{body}</div>
}

/** Cut a pose guide into its n equally sized cells. */
export function useSheetFrames(src: string | null, n: number) {
  const [loaded, setLoaded] = useState<{ src: string; n: number; cells: HTMLCanvasElement[] } | null>(null)
  useEffect(() => {
    if (!src || !n) return
    let alive = true
    const im = new Image()
    im.onload = () => {
      const rows = n === 8 ? 2 : n <= 3 ? 1 : 2
      const cols = Math.ceil(n / rows)
      const w = Math.floor(im.naturalWidth / cols), h = Math.floor(im.naturalHeight / rows)
      const out = Array.from({ length: n }, (_, i) => {
        const c = document.createElement('canvas')
        c.width = w; c.height = h
        c.getContext('2d')?.drawImage(im, (i % cols) * w, Math.floor(i / cols) * h, w, h, 0, 0, w, h)
        return c
      })
      if (alive) setLoaded({ src, n, cells: out })
    }
    im.onerror = () => alive && setLoaded(null)
    im.src = src
    return () => { alive = false }
  }, [src, n])
  return loaded && loaded.src === src && loaded.n === n ? loaded.cells : []
}
