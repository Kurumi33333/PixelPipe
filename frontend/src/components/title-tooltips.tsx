// One hint for the whole app: every element with a `title` attribute gets the shadcn tooltip instead of the browser's plain one, so a
// new `title="…"` anywhere is styled, timed and animated by the same tokens as <Tip>. The attribute is moved to data-tip while the
// element is hovered or focused (the browser would otherwise show its own bubble next to ours); React puts `title` back if it changes.
import { useEffect, useState } from 'react'
import { Tooltip, TooltipContent } from '@/components/ui/tooltip'
import { cssMs } from '@/lib/motion'

const SKIP = 'IFRAME'

function hintOf(target: EventTarget | null): Element | null {
  const el = (target as Element | null)?.closest?.('[title],[data-tip]') ?? null
  if (!el || el.tagName === SKIP) return null
  const t = el.getAttribute('title')
  if (t) { el.setAttribute('data-tip', t); el.removeAttribute('title') }
  return el.getAttribute('data-tip') ? el : null
}

export function TitleTooltips() {
  const [tip, setTip] = useState<{ text: string; el: Element; open: boolean } | null>(null)

  useEffect(() => {
    const delay = cssMs('--tooltip-delay', 450), handoff = cssMs('--tooltip-handoff', 300)
    let timer = 0, current: Element | null = null, shown = false, closedAt = 0

    const hide = () => {
      window.clearTimeout(timer)
      if (shown) closedAt = Date.now()
      shown = false; current = null
      setTip(t => (t ? { ...t, open: false } : t))
    }
    const show = (el: Element, wait: number) => {
      window.clearTimeout(timer)
      current = el
      timer = window.setTimeout(() => {
        shown = true
        setTip({ text: el.getAttribute('data-tip') ?? '', el, open: true })
      }, wait)
    }
    const over = (e: PointerEvent) => {
      if (e.pointerType !== 'mouse') return
      const el = hintOf(e.target)
      if (el === current) return
      if (current) hide()
      if (el) show(el, Date.now() - closedAt < handoff ? 0 : delay)
    }
    const out = (e: PointerEvent) => {
      if (current && !current.contains(e.relatedTarget as Node | null)) hide()
    }
    const focus = (e: FocusEvent) => { const el = hintOf(e.target); if (el && (e.target as HTMLElement).matches?.(':focus-visible')) show(el, 0) }
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') hide() }

    document.addEventListener('pointerover', over)
    document.addEventListener('pointerout', out)
    document.addEventListener('pointerdown', hide, true)
    document.addEventListener('focusin', focus)
    document.addEventListener('focusout', hide)
    document.addEventListener('keydown', key)
    document.addEventListener('scroll', hide, true)
    document.addEventListener('wheel', hide, { capture: true, passive: true })
    return () => {
      window.clearTimeout(timer)
      document.removeEventListener('pointerover', over)
      document.removeEventListener('pointerout', out)
      document.removeEventListener('pointerdown', hide, true)
      document.removeEventListener('focusin', focus)
      document.removeEventListener('focusout', hide)
      document.removeEventListener('keydown', key)
      document.removeEventListener('scroll', hide, true)
      document.removeEventListener('wheel', hide, true)
    }
  }, [])

  return (
    <Tooltip open={!!tip?.open}>
      <TooltipContent anchor={tip?.el ?? null} side="top">{tip?.text}</TooltipContent>
    </Tooltip>
  )
}
