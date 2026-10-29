// Client-side twin of backend imaging/edit.py: squash/stretch → flip → shift by whole pixels → erase pixels → paint pixels,
// so the editor previews exactly what the server will write.
import type { FrameEdit } from './api'

export const EMPTY_EDIT: FrameEdit = { flip: false, dx: 0, dy: 0, erase: [] }
export const isEmptyEdit = (e?: FrameEdit) => !e || (!e.flip && !e.dx && !e.dy && !e.erase.length && !e.paint?.length && (e.sw ?? 100) === 100 && (e.sh ?? 100) === 100)

/** Source index for each output index when one axis is scaled to pct %, about the centre line or the bottom edge (-1 = empty);
 *  the same integer arithmetic as edit.py's scale_index, so preview and saved frame agree pixel for pixel. */
function scaleIndex(n: number, pct: number, bottom: boolean): number[] {
  const a2 = bottom ? 2 * n : n
  return Array.from({ length: n }, (_, i) => { const s = Math.floor(((2 * i + 1) * 100 + a2 * (pct - 100)) / (2 * pct)); return s >= 0 && s < n ? s : -1 })
}

function scaled(src: Frame, sw: number, sh: number): HTMLCanvasElement {
  const w = frameW(src), h = frameH(src)
  const c = document.createElement('canvas')
  c.width = w; c.height = h
  const ctx = c.getContext('2d', { willReadFrequently: true })!
  ctx.drawImage(src, 0, 0)
  const s = ctx.getImageData(0, 0, w, h), o = ctx.createImageData(w, h)
  const xs = scaleIndex(w, sw, false), ys = scaleIndex(h, sh, true)
  for (let y = 0; y < h; y++) {
    if (ys[y] < 0) continue
    for (let x = 0; x < w; x++) {
      if (xs[x] < 0) continue
      const si = (ys[y] * w + xs[x]) * 4, oi = (y * w + x) * 4
      o.data[oi] = s.data[si]; o.data[oi + 1] = s.data[si + 1]; o.data[oi + 2] = s.data[si + 2]; o.data[oi + 3] = s.data[si + 3]
    }
  }
  ctx.putImageData(o, 0, 0)
  return c
}

export type Frame = HTMLImageElement | HTMLCanvasElement
export const frameW = (f?: Frame) => (f ? ('naturalWidth' in f ? f.naturalWidth : f.width) : 0)
export const frameH = (f?: Frame) => (f ? ('naturalHeight' in f ? f.naturalHeight : f.height) : 0)

export function applyEdit(src: Frame, e?: FrameEdit): Frame {
  if (isEmptyEdit(e)) return src
  if ((e!.sw ?? 100) !== 100 || (e!.sh ?? 100) !== 100) src = scaled(src, e!.sw ?? 100, e!.sh ?? 100)
  const w = frameW(src), h = frameH(src)
  const c = document.createElement('canvas')
  c.width = w; c.height = h
  const ctx = c.getContext('2d')!
  ctx.imageSmoothingEnabled = false
  ctx.translate(e!.dx, e!.dy)
  if (e!.flip) { ctx.translate(w, 0); ctx.scale(-1, 1) }
  ctx.drawImage(src, 0, 0)
  ctx.setTransform(1, 0, 0, 1, 0, 0)
  for (const [x, y] of e!.erase) ctx.clearRect(x, y, 1, 1)
  for (const [x, y, c] of e!.paint ?? []) { ctx.clearRect(x, y, 1, 1); ctx.fillStyle = c; ctx.fillRect(x, y, 1, 1) }
  return c
}

/** Lowest opaque row of a frame (the foot line), or -1 when empty. */
/** The drawn part of a frame: left, top, right, bottom (inclusive), or null when it is empty. */
export function opaqueBox(f: Frame): [number, number, number, number] | null {
  const w = frameW(f), h = frameH(f)
  if (!w) return null
  const c = document.createElement('canvas')
  c.width = w; c.height = h
  const ctx = c.getContext('2d', { willReadFrequently: true })!
  ctx.drawImage(f, 0, 0)
  const d = ctx.getImageData(0, 0, w, h).data
  let l = w, t = h, r = -1, b = -1
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) if (d[(y * w + x) * 4 + 3] > 0) { l = Math.min(l, x); r = Math.max(r, x); t = Math.min(t, y); b = y }
  return r < 0 ? null : [l, t, r, b]
}

export function footRow(f: Frame): number {
  const w = frameW(f), h = frameH(f)
  if (!w) return -1
  const c = document.createElement('canvas')
  c.width = w; c.height = h
  const ctx = c.getContext('2d', { willReadFrequently: true })!
  ctx.drawImage(f, 0, 0)
  const d = ctx.getImageData(0, 0, w, h).data
  for (let y = h - 1; y >= 0; y--) for (let x = 0; x < w; x++) if (d[(y * w + x) * 4 + 3] > 0) return y
  return -1
}
