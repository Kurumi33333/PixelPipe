// Pixel-art rendering stays on <canvas>: integer zoom, no smoothing, exact frame timing.
// (Motion animates the UI around it, never the sprite frames themselves.)
import { useEffect, useRef, useState } from 'react'
import { cn } from '@/lib/utils'
import { api, type Candidate } from './api'

/** Load a candidate's frames (generation order, 1-based file names) as images. */
export function useFrames(pid: string, cand: Candidate | null, bust: string) {
  return useFramesById(pid, cand?.id ?? null, cand?.report?.conversion?.native_sizes.length ?? 0, bust)
}

/** Same, when only the candidate id and its frame count are known (matrix thumbnails). */
export function useFramesById(pid: string, cid: number | null, n: number, bust = '') {
  const [frames, setFrames] = useState<HTMLImageElement[]>([])
  useEffect(() => {
    if (cid == null || !n) { setFrames([]); return }
    let alive = true
    Promise.all(
      Array.from({ length: n }, (_, i) => new Promise<HTMLImageElement>((ok, bad) => {
        const im = new Image()
        im.onload = () => ok(im)
        im.onerror = bad
        im.src = api.file(pid, cid, `frames/${String(i + 1).padStart(2, '0')}.png`, bust)
      })),
    ).then(f => alive && setFrames(f)).catch(() => alive && setFrames([]))
    return () => { alive = false }
  }, [pid, cid, n, bust])
  return frames
}

const STAGE = '#3a4048' // keep in sync with --stage in index.css

/** Looping player: draws frames[order[i]-1] every `ms` at integer zoom. */
export function PixelPlayer({ frames, order, ms, zoom = 3, playing = true, onion = false, highlight }: {
  frames: HTMLImageElement[]
  order: number[]
  ms: number
  zoom?: number
  playing?: boolean
  onion?: boolean
  highlight?: (pos: number) => void
}) {
  const ref = useRef<HTMLCanvasElement>(null)
  const [pos, setPos] = useState(0)
  const w = frames[0]?.naturalWidth ?? 0
  const h = frames[0]?.naturalHeight ?? 0

  useEffect(() => {
    if (!playing || order.length < 2) return
    const t = setInterval(() => setPos(p => (p + 1) % order.length), ms)
    return () => clearInterval(t)
  }, [playing, ms, order.length])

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
  }, [pos, frames, order, zoom, w, h, onion])

  if (!w) return <div className="grid place-items-center text-muted-foreground" style={{ width: 64 * zoom, height: 80 * zoom }}>…</div>
  return <canvas ref={ref} className="pixel rounded-md" width={w * zoom} height={h * zoom} data-testid="pixel-player" />
}

/** Static frame thumbnail (also used as drag handle / overlay). */
export function FrameThumb({ img, zoom = 1, label, active, onClick }: {
  img?: HTMLImageElement; zoom?: number; label?: string; active?: boolean; onClick?: () => void
}) {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const c = ref.current
    if (!c || !img) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    ctx.fillStyle = STAGE
    ctx.fillRect(0, 0, c.width, c.height)
    ctx.drawImage(img, 0, 0, img.naturalWidth * zoom, img.naturalHeight * zoom)
  }, [img, zoom])
  const w = (img?.naturalWidth ?? 64) * zoom
  const h = (img?.naturalHeight ?? 80) * zoom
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
