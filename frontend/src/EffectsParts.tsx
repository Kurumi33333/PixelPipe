// Shared pieces of the effect library (handbook §481, §488): the sprite players and small helpers.
import { useEffect, useRef, useState } from 'react'
import { api, type FxEffect, type FxOptions } from './api'

export const CATEGORY_ZH: Record<string, string> = {
  moves: '招式', fire: '火焰', explosions: '爆炸', water: '水', ice: '冰', lightning: '闪电', scifi: '科幻', melee: '近战', impacts: '打击',
  projectiles: '弹体', spawn: '出场与消亡', arcane: '奥术', holy: '神圣', shadow: '暗影', status: '状态', nature: '自然', weather: '天气',
  ui: '界面', pickups: '拾取', transitions: '转场', critters: '小怪',
}
export type Sprite = { url: string; cell: [number, number]; fps: number; frames: number; loop: boolean }
export const framesOf = (e: Pick<FxEffect, 'duration' | 'fps'>) => Math.max(1, Math.round(e.duration * e.fps))
export const cleanOpts = (o: FxOptions): FxOptions => {
  const out: FxOptions = {}
  if (o.palette) out.palette = o.palette
  if (o.seed !== undefined) out.seed = o.seed
  if (o.flip) out.flip = true
  if (o.light !== undefined && o.light !== 1) out.light = o.light
  return out
}

const drawers = new Set<(now: number) => void>()
let tick = 0
function run(now: number) {
  tick = 0
  if (!document.hidden) drawers.forEach(draw => draw(now))
  if (drawers.size && !tick) tick = requestAnimationFrame(run)
}
function addDrawer(draw: (now: number) => void) {
  drawers.add(draw)
  if (!tick) tick = requestAnimationFrame(run)
}
function removeDrawer(draw: (now: number) => void) {
  drawers.delete(draw)
  if (!drawers.size && tick) {
    cancelAnimationFrame(tick)
    tick = 0
  }
}

const observed = new Map<Element, (visible: boolean) => void>()
let observer: IntersectionObserver | undefined
function observePreview(target: Element, onVisible: (visible: boolean) => void) {
  observer ??= new IntersectionObserver(entries => {
    for (const entry of entries) observed.get(entry.target)?.(entry.isIntersecting)
  }, { threshold: 0.05 })
  observed.set(target, onVisible)
  observer.observe(target)
  return () => {
    observer?.unobserve(target)
    observed.delete(target)
    if (!observed.size) {
      observer?.disconnect()
      observer = undefined
    }
  }
}

/** One sprite sheet played in a canvas. Draws only while on screen; a new sheet (another colour, say) is loaded behind the old picture,
 *  which stays until the new one can be drawn. A one-shot rests on its last frame a moment before it plays again. */
export function SheetPlayer({ sprite, light, pad = 8, testid }: { sprite: Sprite; light?: boolean; pad?: number; testid?: string }) {
  const cv = useRef<HTMLCanvasElement>(null)
  const live = useRef({ sprite, pad })
  useEffect(() => { live.current = { sprite, pad } }, [sprite, pad])
  useEffect(() => {
    const canvas = cv.current
    if (!canvas) return
    const ctx = canvas.getContext('2d')
    if (!ctx) return
    const wrap = canvas.parentElement!
    let cw = 0, ch = 0, t0 = 0
    let shown: { image: HTMLImageElement; cell: Sprite['cell']; cols: number; frames: number; fps: number; loop: boolean } | null = null
    let requestedUrl = '', pending: HTMLImageElement | null = null
    let drawn = -1, lastPad = -1
    const resize = new ResizeObserver(([entry]) => {
      cw = Math.round(entry.contentRect.width)
      ch = Math.round(entry.contentRect.height)
    })
    resize.observe(wrap)
    const frame = (now: number) => {
      const S = live.current.sprite
      if (S.url !== requestedUrl) {
        const image = new Image()
        requestedUrl = S.url
        pending = image
        image.src = S.url
        void image.decode().then(() => {
          if (pending !== image) return
          const [w, h] = S.cell
          const cols = Math.max(1, Math.round(image.naturalWidth / w))
          const rows = Math.max(1, Math.round(image.naturalHeight / h))
          shown = { image, cell: S.cell, cols, frames: Math.min(S.frames, cols * rows), fps: S.fps, loop: S.loop }
          pending = null
          drawn = -1
          t0 = performance.now()
        }).catch(() => { if (pending === image) pending = null })
      }
      if (!cw || !ch || !shown) return
      const { image, cell: [w, h], cols, frames, fps, loop } = shown
      const t = Math.max(0, (now - t0) / 1000) % (frames / fps + (loop ? 0 : 0.7))
      const i = Math.min(frames - 1, Math.floor(t * fps))
      const { pad } = live.current
      const resized = canvas.width !== cw || canvas.height !== ch
      if (!resized && i === drawn && pad === lastPad) return
      drawn = i
      lastPad = pad
      if (resized) { canvas.width = cw; canvas.height = ch }
      ctx.clearRect(0, 0, cw, ch)
      const fit = Math.min((cw - pad * 2) / w, (ch - pad * 2) / h)
      const z = fit >= 1 ? Math.floor(fit) : Math.max(0.05, fit)
      ctx.imageSmoothingEnabled = z < 1
      ctx.drawImage(image, (i % cols) * w, Math.floor(i / cols) * h, w, h, Math.round((cw - w * z) / 2), Math.round((ch - h * z) / 2), Math.round(w * z), Math.round(h * z))
    }
    const leave = () => {
      removeDrawer(frame)
      shown = null
      pending = null
      requestedUrl = ''
    }
    const unobserve = observePreview(wrap, visible => { if (visible) addDrawer(frame); else leave() })
    return () => { unobserve(); resize.disconnect(); leave() }
  }, [])
  return <canvas ref={cv} className="pixel absolute inset-0 size-full" data-testid={testid} style={light ? { backgroundColor: '#d9dadf' } : undefined} />
}

// --- grid previews ---------------------------------------------------------------------------------------------------------------
// Custom previews and the stock fallback use cropped sheets. Off-screen decoded images are bounded by the idle pixel budget.
type Thumb = { bmp: ImageBitmap; cell: [number, number]; frames: number; fps: number; peak: number; cols: number }
const thumbCache = new Map<string, Promise<Thumb>>()
const thumbQueue: { id: string; go: () => void }[] = []
let thumbBusy = 0
const IDLE_PX = 16e6   // decoded pixels of off-screen previews kept ready (~64 MB)
const held = new Map<string, number>()   // preview -> cards showing it right now
const loaded = new Map<string, Thumb>()
const idle = new Map<string, Thumb>()    // loaded, shown by nobody; oldest first
let idlePx = 0
const sizeOf = (t: Thumb) => t.bmp.width * t.bmp.height
function settle(ck: string) {
  const t = loaded.get(ck)
  if (!t || held.get(ck) || idle.has(ck)) return
  idle.set(ck, t); idlePx += sizeOf(t)
  for (const [k, x] of idle) {
    if (idlePx <= IDLE_PX) break
    idle.delete(k); loaded.delete(k); thumbCache.delete(k); idlePx -= sizeOf(x); x.bmp.close()
  }
}
function hold(ck: string) {
  held.set(ck, (held.get(ck) ?? 0) + 1)
  const t = idle.get(ck)
  if (t) { idle.delete(ck); idlePx -= sizeOf(t) }
}
function release(ck: string) {
  const n = (held.get(ck) ?? 1) - 1
  if (n > 0) held.set(ck, n); else { held.delete(ck); settle(ck) }
}
const pumpThumbs = () => { while (thumbBusy < 4 && thumbQueue.length) { thumbBusy++; thumbQueue.pop()!.go() } }
/** The preview of one effect, loaded once and kept. A request still waiting in the queue can be withdrawn (the card scrolled away). */
const thumbKey = (id: string, rev: number, small: boolean) => `${id}@${rev}${small ? 's' : ''}`
function loadThumb(id: string, rev: number, small: boolean): { promise: Promise<Thumb>; withdraw: () => void } {
  let entry: { id: string; go: () => void } | null = null
  const ck = thumbKey(id, rev, small)
  let promise = thumbCache.get(ck)
  if (!promise) {
    promise = new Promise<Thumb>((resolve, reject) => {
      entry = { id, go: () => {
        entry = null
        fetch(api.fxThumb(id, rev, small)).then(async r => {
          if (!r.ok) throw new Error(String(r.status))
          const [w, h] = (r.headers.get('X-Fx-Cell') ?? '1,1').split(',').map(Number)
          resolve({ bmp: await createImageBitmap(await r.blob()), cell: [w, h], frames: Number(r.headers.get('X-Fx-Frames') ?? 1), fps: Number(r.headers.get('X-Fx-Fps') ?? 30), peak: Number(r.headers.get('X-Fx-Peak') ?? 0), cols: Number(r.headers.get('X-Fx-Cols') ?? 1) })
        }).catch(reject).finally(() => { thumbBusy--; pumpThumbs() })
      } }
      thumbQueue.push(entry); pumpThumbs()
    })
    thumbCache.set(ck, promise)
    promise.then(t => { if (thumbCache.get(ck) === promise) { loaded.set(ck, t); settle(ck) } else t.bmp.close() }, () => thumbCache.delete(ck))
  }
  return { promise, withdraw: () => { if (entry) { const i = thumbQueue.indexOf(entry); if (i >= 0) { thumbQueue.splice(i, 1); thumbCache.delete(ck) } entry = null } } }
}
function ThumbPlayer({ id, rev, loop, small = false }: { id: string; rev: number; loop: boolean; small?: boolean }) {
  const cv = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const canvas = cv.current!
    let pending: ReturnType<typeof loadThumb> | null = null
    const ck = thumbKey(id, rev, small)
    let th: Thumb | null = null, on = false, t0 = performance.now(), drawn = -2
    // The card's size comes from a ResizeObserver, never read inside the loop: reading clientWidth right after other canvases were resized
    // forces a layout per card per frame, which is what made scrolling stutter. The 2D context is fetched once, too.
    const wrap = canvas.parentElement!
    let cw = wrap.clientWidth, ch = wrap.clientHeight, dirty = true
    const ro = new ResizeObserver(([e]) => { cw = Math.round(e.contentRect.width); ch = Math.round(e.contentRect.height); dirty = true })
    ro.observe(wrap)
    const ctx = canvas.getContext('2d', { alpha: true })!
    const draw = (now: number) => {
      if (!th) return
      const [w, h] = th.cell, span = th.frames / th.fps, t = ((now - t0) / 1000) % (span + (loop ? 0 : 0.7))
      const i = Math.min(th.frames - 1, Math.floor(Math.min(t, span - 1e-6) * th.fps))
      if (i === drawn && !dirty) return   // nothing new to paint
      drawn = i
      if (dirty) { dirty = false; if (canvas.width !== cw || canvas.height !== ch) { canvas.width = cw; canvas.height = ch } }
      ctx.clearRect(0, 0, cw, ch)
      const fit = Math.min((cw - 12) / w, (ch - 12) / h), z = fit >= 1 ? Math.floor(fit) : Math.max(0.05, fit)
      ctx.imageSmoothingEnabled = z < 1
      ctx.drawImage(th.bmp, (i % th.cols) * w, Math.floor(i / th.cols) * h, w, h, Math.round((cw - w * z) / 2), Math.round((ch - h * z) / 2), Math.round(w * z), Math.round(h * z))
    }
    // off screen the card lets go of its preview (the last picture stays on the canvas); the pool above decides when to close it
    const leave = () => { on = false; removeDrawer(draw); if (!th) pending?.withdraw(); th = null; pending = null; release(ck) }
    const unobserve = observePreview(wrap, visible => {
      if (visible && !on) {
        on = true; t0 = performance.now(); drawn = -2; hold(ck)
        const mine = pending = loadThumb(id, rev, small)
        void mine.promise.then(x => {
          if (!on || pending !== mine) return
          th = x
          t0 = performance.now() - (x.peak / x.fps) * 1000
          addDrawer(draw)
        }).catch(() => {})
      } else if (!visible && on) leave()
    })
    return () => { unobserve(); ro.disconnect(); if (on) leave() }
  }, [id, rev, loop, small])
  return <canvas ref={cv} className="pixel absolute inset-0 size-full" />
}

type StockModule = { meta: Pick<FxEffect, 'size' | 'origin' | 'fps' | 'duration' | 'loop'> }
type PixelFrame = { color: Uint32Array; light: Uint32Array }
type LiveInstance = { t: number; update(dt: number): void; draw(frame: PixelFrame): void }
type PixelFxRuntime = {
  createFrame(width: number, height: number): PixelFrame
  clearFrame(frame: PixelFrame): PixelFrame
  createFx(module: StockModule, position: { x: number; y: number }): LiveInstance
  composite(frame: PixelFrame, pixels: Uint8ClampedArray): void
}
function importPreview<T>(file: string, rev: number): Promise<T> {
  return import(/* @vite-ignore */ api.fxPreviewModule(file, rev)) as Promise<T>
}

function LivePreview({ id, rev, eager, onFailed }: { id: string; rev: number; eager: boolean; onFailed: () => void }) {
  const poster = useRef<HTMLImageElement>(null)
  const cv = useRef<HTMLCanvasElement>(null)
  const fail = useRef(onFailed)
  useEffect(() => { fail.current = onFailed }, [onFailed])
  useEffect(() => {
    const canvas = cv.current!
    const image = poster.current!
    let version = 0, active = false
    let draw: ((now: number) => void) | undefined
    const leave = () => {
      version++
      active = false
      if (draw) removeDrawer(draw)
      draw = undefined
      canvas.hidden = true
      canvas.width = 0
      canvas.height = 0
      image.hidden = false
    }
    const unobserve = observePreview(canvas.parentElement!, visible => {
      if (!visible) { leave(); return }
      if (active) return
      active = true
      const request = ++version
      void Promise.all([
        importPreview<PixelFxRuntime>('core/index.js', rev),
        importPreview<StockModule>(`fx/${id}.js`, rev),
      ]).then(([runtime, module]) => {
        if (request !== version) return
        const { size: [width, height], origin: [x, y], fps = 30, duration = 1, loop } = module.meta
        canvas.width = width
        canvas.height = height
        const ctx = canvas.getContext('2d')
        if (!ctx) throw new Error('No canvas context')
        const frame = runtime.createFrame(width, height)
        const pixels = ctx.createImageData(width, height)
        const start = () => runtime.createFx(module, { x, y })
        let instance = start()
        let last = 0, elapsed = 0, wait = 0
        const step = 1 / fps
        const render = () => {
          instance.draw(runtime.clearFrame(frame))
          runtime.composite(frame, pixels.data)
          ctx.putImageData(pixels, 0, 0)
        }
        instance.update(duration * 0.3)
        render()
        canvas.hidden = false
        image.hidden = true
        draw = now => {
          try {
            elapsed += last ? Math.min((now - last) / 1000, 0.12) : 0
            last = now
            let changed = false
            while (elapsed >= step) {
              elapsed -= step
              if (!loop && instance.t >= duration) {
                wait += step
                if (wait < 0.7) continue
                instance = start()
                wait = 0
              } else {
                instance.update(step)
              }
              changed = true
            }
            if (changed) render()
          } catch {
            leave()
            fail.current()
          }
        }
        addDrawer(draw)
      }).catch(() => { if (request === version) fail.current() })
    })
    return () => { unobserve(); leave() }
  }, [id, rev])
  const pictureClass = 'pixel absolute inset-0 size-full object-contain p-1.5'
  return (
    <>
      <img ref={poster} className={pictureClass} src={api.fxPreviewPoster(id, rev)} alt="" decoding="async" loading={eager ? 'eager' : 'lazy'} />
      <canvas ref={cv} className={pictureClass} width={0} height={0} hidden />
    </>
  )
}

export function EffectPreview({ fx, rev, small, eager = false }: { fx: FxEffect; rev: number; small?: boolean; eager?: boolean }) {
  const [failed, setFailed] = useState<string>()
  const key = `${fx.id}/${rev}`
  return fx.custom || failed === key
    ? <ThumbPlayer id={fx.id} rev={rev} loop={fx.loop} small={small} />
    : <LivePreview key={key} id={fx.id} rev={rev} eager={eager} onFailed={() => setFailed(key)} />
}

export function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = useState(value)
  useEffect(() => { const t = window.setTimeout(() => setV(value), ms); return () => window.clearTimeout(t) }, [value, ms])
  return v
}
