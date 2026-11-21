// FLIP movement for a tree whose layout changes with a "focus" (§359): one hook, used by any step that re-lays its items out.
import { useLayoutEffect, useRef, type RefObject } from 'react'

type Rect = { x: number; y: number; w: number; h: number }
const measure = (el: HTMLElement, root: DOMRect): Rect => {
  const rect = el.getBoundingClientRect()
  return { x: rect.left - root.left, y: rect.top - root.top, w: rect.width, h: rect.height }
}
const targets = (root: HTMLElement) => [...root.querySelectorAll<HTMLElement>('[data-flip]')]
const snapshot = (root: HTMLElement) => {
  const bounds = root.getBoundingClientRect()
  return new Map(targets(root).map(el => [el.dataset.flip!, measure(el, bounds)]))
}

/** Animate outside a scrolling thumbnail strip so the incoming thumbnail can travel across the canvas. */
function outsideClip(el: HTMLElement, root: HTMLElement, rect: Rect) {
  const preview = el.cloneNode(true) as HTMLElement
  preview.removeAttribute('data-flip')
  preview.inert = true
  preview.setAttribute('aria-hidden', 'true')
  Object.assign(preview.style, {
    position: 'absolute', left: `${rect.x}px`, top: `${rect.y}px`,
    width: `${rect.w}px`, height: `${rect.h}px`, margin: '0',
    pointerEvents: 'none', zIndex: '30', visibility: 'visible',
  })
  const opacity = el.style.opacity
  el.style.opacity = '0'
  root.append(preview)
  return { preview, restore: () => { preview.remove(); el.style.opacity = opacity } }
}
/** Moving between layouts must read as one continuous movement (§359): an item that was on screen glides (translate + scale, FLIP) from where it
 *  was to where it is now, and one that was not slides in from the left. Positions are kept relative to the family box, so scrolling does not
 *  matter. Marked with `data-flip="<id>"` inside `data-flip-root`. Off when the person asks for reduced motion. */
export function useFlip(key: number | string | null, scope?: RefObject<HTMLElement | null>) {
  const prev = useRef<{ key: number | string | null; rects: Map<string, Rect> }>({ key: null, rects: new Map() })
  const captured = useRef<Map<string, Rect> | null>(null)
  const animations = useRef<Animation[]>([])
  const overlays = useRef(new Map<string, { preview: HTMLElement; restore: () => void }>())
  const findRoot = () => scope ? scope.current : document.querySelector<HTMLElement>('[data-flip-root]')
  const stop = () => {
    animations.current.forEach(animation => animation.cancel())
    animations.current = []
    overlays.current.forEach(layer => layer.restore())
    overlays.current.clear()
  }
  useLayoutEffect(() => () => stop(), [])
  useLayoutEffect(() => {
    const root = findRoot()
    if (!root) {
      stop()
      captured.current = null
      prev.current = { key, rects: new Map() }
      return
    }
    const moved = prev.current.key !== null && prev.current.key !== key
    if (moved) stop()
    const o = root.getBoundingClientRect()
    const rects = new Map<string, Rect>()
    const before = captured.current ?? prev.current.rects
    if (moved) captured.current = null
    const calm = !window.matchMedia('(prefers-reduced-motion: reduce)').matches
    for (const el of targets(root)) {
      const r = measure(el, o)
      const id = el.dataset.flip!
      rects.set(id, r)
      if (!moved || !calm || !r.w) continue
      const was = before.get(id)
      const opts = { duration: 340, easing: 'cubic-bezier(0.2, 0.8, 0.2, 1)', fill: 'backwards' as const }
      if (was?.w) {
        if (Math.abs(was.x - r.x) < 0.5 && Math.abs(was.y - r.y) < 0.5 && Math.abs(was.w - r.w) < 0.5) continue
        const layer = el.hasAttribute('data-flip-clip') ? outsideClip(el, root, r) : undefined
        const animation = (layer?.preview ?? el).animate([
          { transformOrigin: '0 0', transform: `translate(${was.x - r.x}px, ${was.y - r.y}px) scale(${was.w / r.w})` },
          { transformOrigin: '0 0', transform: 'none' },
        ], opts)
        if (layer) {
          overlays.current.set(id, layer)
          animation.onfinish = () => { layer.restore(); overlays.current.delete(id) }
        }
        animations.current.push(animation)
      } else animations.current.push(el.animate([{ opacity: 0, transform: 'translateX(-28px)' }, { opacity: 1, transform: 'none' }], opts))
    }
    // mid-animation boxes are not where the layout puts them: keep the last settled positions
    const gliding = overlays.current.size > 0 || targets(root).some(el => el.getAnimations().length > 0)
    prev.current = { key, rects: gliding && !moved ? prev.current.rects : rects }
  })
  return (id: number | string, origin?: HTMLElement) => {
    const root = findRoot()
    if (!root) return
    captured.current = snapshot(root)
    const bounds = root.getBoundingClientRect()
    overlays.current.forEach(({ preview }, id) => captured.current?.set(id, measure(preview, bounds)))
    if (origin) captured.current.set(String(id), measure(origin, bounds))
  }
}
