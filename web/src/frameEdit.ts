// Client-side twin of backend imaging/edit.py: flip → shift by whole pixels → erase pixels → paint pixels,
// so the editor previews exactly what the server will write.
import type { FrameEdit } from './api'

export const EMPTY_EDIT: FrameEdit = { flip: false, dx: 0, dy: 0, erase: [] }
export const isEmptyEdit = (e?: FrameEdit) => !e || (!e.flip && !e.dx && !e.dy && !e.erase.length && !e.paint?.length)

export type Frame = HTMLImageElement | HTMLCanvasElement
export const frameW = (f?: Frame) => (f ? ('naturalWidth' in f ? f.naturalWidth : f.width) : 0)
export const frameH = (f?: Frame) => (f ? ('naturalHeight' in f ? f.naturalHeight : f.height) : 0)

export function applyEdit(src: Frame, e?: FrameEdit): Frame {
  if (isEmptyEdit(e)) return src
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
