// Pixel-art rendering stays on <canvas>: integer zoom, no smoothing, exact frame timing.
// (Motion animates the UI around it, never the sprite frames themselves.)
import { useEffect, useRef, useState } from 'react'
import { cn } from '@/lib/utils'
import { api, type Candidate } from './api'
import { frameH, frameW, type Frame } from './frameEdit'

/** Cache-buster that changes when a candidate's pixels are re-edited. */
export const frameBust = (c: { edits?: unknown; report?: { order?: { mean_step: number } } | null }) =>
  `${c.report?.order?.mean_step ?? ''}${c.edits ? `-${hash(JSON.stringify(c.edits))}` : ''}`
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

const STAGE = '#3a4048' // keep in sync with --stage in index.css

/** Looping player: draws frames[order[i]-1] for durations[i] (or `ms`) at integer zoom. `seek` jumps to a position
 *  (use with playing=false to step); `guides` draws a foot line and a centre line over the sprite. */
export function PixelPlayer({ frames, order, ms, durations, zoom = 3, playing = true, onion = false, highlight, seek, guides, className }: {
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
}) {
  const ref = useRef<HTMLCanvasElement>(null)
  const [pos, setPos] = useState(0)
  const w = frameW(frames[0])
  const h = frameH(frames[0])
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
    if (!c || !w) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    ctx.fillStyle = STAGE
    ctx.fillRect(0, 0, c.width, c.height)
    const p = pos % order.length
    if (onion && order.length > 1) {
      ctx.globalAlpha = 0.3
      const prev = frames[order[(p - 1 + order.length) % order.length] - 1]
      if (prev) ctx.drawImage(prev, 0, 0, w * zoom, h * zoom)
      ctx.globalAlpha = 1
    }
    const f = frames[order[p] - 1]
    if (f) ctx.drawImage(f, 0, 0, w * zoom, h * zoom)
    if (guides) {
      ctx.fillStyle = 'rgba(255, 90, 90, 0.75)'
      if (guides.baseline != null && guides.baseline >= 0) ctx.fillRect(0, (guides.baseline + 1) * zoom - 1, w * zoom, 1)
      ctx.fillStyle = 'rgba(90, 200, 255, 0.55)'
      if (guides.centerX != null) ctx.fillRect(Math.round(guides.centerX * zoom) - 1, 0, 1, h * zoom)
    }
  }, [pos, frames, order, zoom, w, h, onion, guides])

  if (!w) return <div className="grid place-items-center text-muted-foreground" style={{ width: 64 * zoom, height: 80 * zoom }}>…</div>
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
    ? <button type="button" onClick={onClick} className={cls} aria-label={`第 ${label} 帧`}>{body}</button>
    : <div className={cls}>{body}</div>
}

/** A frame-sheet image (the pose guide) cut into its n cells, so it can be played like a gif. Layout rule = Project.sheet_layout. */
export function useSheetFrames(src: string | null, n: number) {
  const [cells, setCells] = useState<HTMLCanvasElement[]>([])
  useEffect(() => {
    if (!src || !n) { setCells([]); return }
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
      if (alive) setCells(out)
    }
    im.onerror = () => alive && setCells([])
    im.src = src
    return () => { alive = false }
  }, [src, n])
  return cells
}
