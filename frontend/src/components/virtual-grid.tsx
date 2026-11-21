// A CSS grid that only mounts the rows near the viewport (handbook §517). The grid keeps its own column rule (auto-fill etc.): the column
// count and the row height are read back from the laid-out grid, and the rows above / below the window are replaced by two full-width
// spacers, so the scroll height stays the same while a wall of thousands of tiles costs a few dozen DOM nodes. All cells must be equally tall.
import { useLayoutEffect, useRef, useState, type ReactNode } from 'react'

const FIRST = 24   // cells mounted before the grid has been measured

function scrollParent(el: HTMLElement): HTMLElement | null {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const o = getComputedStyle(p).overflowY
    if (o === 'auto' || o === 'scroll') return p
  }
  return null
}

export function VirtualGrid<T>({ items, itemKey, children, overscan = 2, ...rest }: {
  items: T[]; itemKey: (item: T) => string | number; children: (item: T) => ReactNode; overscan?: number
} & Omit<React.ComponentProps<'div'>, 'children'>) {
  const ref = useRef<HTMLDivElement>(null)
  const [win, setWin] = useState({ cols: 1, rowH: 0, gap: 0, from: 0, to: 0 })

  useLayoutEffect(() => {
    const el = ref.current
    if (!el) return
    const scroller = scrollParent(el)
    let raf = 0
    const measure = () => {
      raf = 0
      const cell = el.querySelector<HTMLElement>(':scope > [data-vcell]')
      if (!cell) return
      const cs = getComputedStyle(el)
      const cols = Math.max(1, cs.gridTemplateColumns.split(' ').filter(Boolean).length)
      const gap = parseFloat(cs.rowGap) || 0
      const rowH = cell.offsetHeight + gap
      if (rowH <= 0) return
      const above = (scroller ? scroller.getBoundingClientRect().top : 0) - el.getBoundingClientRect().top   // how far the grid's top has scrolled out
      const viewH = scroller ? scroller.clientHeight : window.innerHeight
      const from = Math.max(0, Math.floor(above / rowH) - overscan)
      const to = Math.max(from + 1, Math.ceil((above + viewH) / rowH) + overscan)
      setWin(w => (w.cols === cols && w.rowH === rowH && w.gap === gap && w.from === from && w.to === to ? w : { cols, rowH, gap, from, to }))
    }
    const later = () => { if (!raf) raf = requestAnimationFrame(measure) }
    measure()
    const target: HTMLElement | Window = scroller ?? window
    target.addEventListener('scroll', measure, { passive: true })   // straight away, not a frame later: fast scrolling must not show a gap
    const ro = new ResizeObserver(later)
    ro.observe(el)
    if (scroller) ro.observe(scroller)
    return () => { target.removeEventListener('scroll', measure); ro.disconnect(); if (raf) cancelAnimationFrame(raf) }
  }, [items.length, overscan])

  const measured = win.rowH > 0
  const rows = Math.ceil(items.length / win.cols)
  const from = measured ? Math.min(win.from, Math.max(0, rows - 1)) : 0
  const to = measured ? Math.min(Math.max(win.to, from + 1), rows) : 0
  const shown = measured ? items.slice(from * win.cols, to * win.cols) : items.slice(0, FIRST)
  const before = from * win.rowH - win.gap
  const after = measured ? (rows - to) * win.rowH - win.gap : 0
  return (
    <div ref={ref} {...rest}>
      {before > 0 && <div aria-hidden style={{ gridColumn: '1 / -1', height: before }} />}
      {shown.map(it => <div key={itemKey(it)} data-vcell className="min-w-0">{children(it)}</div>)}
      {after > 0 && <div aria-hidden style={{ gridColumn: '1 / -1', height: after }} />}
    </div>
  )
}
