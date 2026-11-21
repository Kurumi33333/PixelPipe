import { useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { cn } from '@/lib/utils'

/** Draws curves behind its children: from every `data-from="g"` element's right edge (bottom-centre when `data-from-edge="bottom"`, which then ends at the top-centre of the target) to the left edge of every `data-to="g"` one. */
export function Links({ className, children, ...rest }: { className?: string; children: ReactNode } & React.ComponentProps<'div'>) {
  const box = useRef<HTMLDivElement>(null)
  const [paths, setPaths] = useState<string[]>([])
  useLayoutEffect(() => {
    const el = box.current
    if (!el) return
    const calc = () => {
      const o = el.getBoundingClientRect()
      const out: string[] = []
      for (const f of el.querySelectorAll<HTMLElement>('[data-from]')) {
        const a = f.getBoundingClientRect()
        for (const t of el.querySelectorAll<HTMLElement>(`[data-to="${f.dataset.from}"]`)) {
          const b = t.getBoundingClientRect()
          const edge = f.dataset.fromEdge
          const below = edge === 'bottom' || (edge === 'auto' && b.top >= a.bottom - 1 && b.left < a.right)
          const x0 = (below ? a.left + a.width / 2 : a.right) - o.left, y0 = (below ? a.bottom : a.top + a.height / 2) - o.top
          if (below) {   // bottom of the source to the top of what was made from it: straight down, then across, then down into it
            const x1 = b.left + b.width / 2 - o.left, y1 = b.top - o.top
            const dy = Math.max(16, (y1 - y0) / 2)
            out.push(`M${x0},${y0} C${x0},${y0 + dy} ${x1},${y1 - dy} ${x1},${y1}`)
            continue
          }
          const x1 = b.left - o.left, y1 = b.top + b.height / 2 - o.top
          const dx = Math.max(24, (x1 - x0) / 2)
          out.push(`M${x0},${y0} C${x0 + dx},${y0} ${x1 - dx},${y1} ${x1},${y1}`)
        }
      }
      setPaths(old => (old.join('|') === out.join('|') ? old : out))
    }
    calc()
    let raf = 0
    const t0 = performance.now()
    const follow = () => { calc(); if (performance.now() - t0 < 700) raf = requestAnimationFrame(follow) }
    raf = requestAnimationFrame(follow)
    const ro = new ResizeObserver(calc)
    ro.observe(el)
    el.querySelectorAll('[data-from],[data-to]').forEach(n => ro.observe(n))
    // a pinned (sticky) end moves against the box while an ancestor scrolls, with nothing resizing: follow the scroll or the curve is left where it was
    window.addEventListener('scroll', calc, true)
    return () => { cancelAnimationFrame(raf); ro.disconnect(); window.removeEventListener('scroll', calc, true) }
  })
  return (
    <div ref={box} className={cn('relative', className)} {...rest}>
      <svg className="pointer-events-none absolute inset-0 size-full overflow-visible text-foreground/35" aria-hidden>
        {paths.map((d, i) => <path key={i} d={d} fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" />)}
      </svg>
      {children}
    </div>
  )
}
