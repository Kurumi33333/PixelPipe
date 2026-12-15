// A scroll area with no scrollbar (handbook §491): when there is more above or below, a small arrow floats at that edge, breathing gently,
// and fades away once you reach the end. Clicking it scrolls a page that way. For work surfaces where a bar beside the pictures is noise.
import { AnimatePresence, motion } from 'motion/react'
import { ChevronDownIcon, ChevronLeftIcon, ChevronRightIcon, ChevronUpIcon } from 'lucide-react'
import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { cn } from '@/lib/utils'

const ARROWS = {
  up: { axis: 'y', sign: -1, Icon: ChevronUpIcon, label: '向上还有内容' },
  down: { axis: 'y', sign: 1, Icon: ChevronDownIcon, label: '向下还有内容' },
  left: { axis: 'x', sign: -1, Icon: ChevronLeftIcon, label: '向左还有内容' },
  right: { axis: 'x', sign: 1, Icon: ChevronRightIcon, label: '向右还有内容' },
} as const
type Direction = keyof typeof ARROWS

export function ScrollHint({ className, innerClassName, position, positionKey, bottomInset = 0, axis = 'y', children, ...rest }: {
  position?: React.RefObject<{ key?: string; top: number }>
  positionKey?: string
  className?: string; innerClassName?: string; bottomInset?: number; axis?: 'y' | 'both'; children: ReactNode
} & Omit<React.ComponentProps<'div'>, 'className'>) {
  const ref = useRef<HTMLDivElement>(null)
  // The owning page keeps the offset while its list is replaced by a detail view.
  useLayoutEffect(() => {
    const el = ref.current
    if (!el || !position) return
    const top = position.current.key === positionKey ? position.current.top : 0
    el.scrollTop = top
    // VirtualGrid measures and inserts its spacers during the first layout.
    const id = el.scrollTop < top ? requestAnimationFrame(() => { el.scrollTop = top }) : undefined
    return () => {
      if (id !== undefined) cancelAnimationFrame(id)
      position.current = { key: positionKey, top: el.scrollTop }
    }
  }, [position, positionKey])
  const [more, setMore] = useState({ up: false, down: false, left: false, right: false })
  const frame = useRef(0)
  const measure = useCallback(() => {
    const el = ref.current
    if (!el) return
    const style = axis === 'both' ? getComputedStyle(el) : null
    const x = !!style && style.overflowX !== 'hidden'
    const y = !style || style.overflowY !== 'hidden'
    const up = y && el.scrollTop > 8, down = y && el.scrollHeight - el.scrollTop - el.clientHeight > 8
    const left = x && el.scrollLeft > 8, right = x && el.scrollWidth - el.scrollLeft - el.clientWidth > 8
    setMore(m => (m.up === up && m.down === down && m.left === left && m.right === right ? m : { up, down, left, right }))
  }, [axis])
  useEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(measure)
    ro.observe(el)
    for (const c of Array.from(el.children)) ro.observe(c)
    const mo = new MutationObserver(() => { for (const c of Array.from(el.children)) ro.observe(c); measure() })
    mo.observe(el, { childList: true })
    measure()
    return () => { ro.disconnect(); mo.disconnect() }
  }, [measure])
  // scroll events fire faster than frames: measure (it reads layout) once per frame at most
  const onScroll = useCallback(() => { if (!frame.current) frame.current = requestAnimationFrame(() => { frame.current = 0; measure() }) }, [measure])
  useEffect(() => () => cancelAnimationFrame(frame.current), [])
  const arrow = (direction: Direction) => {
    const { axis, sign, Icon, label } = ARROWS[direction]
    const page = () => {
      const el = ref.current
      if (!el) return
      const distance = sign * (axis === 'x' ? el.clientWidth : el.clientHeight) * 0.8
      el.scrollBy({ [axis === 'x' ? 'left' : 'top']: distance, behavior: 'smooth' })
    }
    const offset = { opacity: 0, [axis]: sign * -6 }
    return (
      <motion.button type="button" key={direction} aria-label={label} onClick={page}
        initial={offset} animate={{ opacity: 1, [axis]: 0 }} exit={offset} transition={{ duration: 0.2 }}
        className={cn('pointer-events-auto absolute z-20 rounded-full border bg-background/90 p-1 text-muted-foreground shadow-sm hover:text-foreground',
          axis === 'x' ? 'top-1/2 -translate-y-1/2' : 'left-1/2 -translate-x-1/2')}
        style={direction === 'down' ? { bottom: 8 + bottomInset } : { [direction === 'up' ? 'top' : direction]: 8 }}>
        <motion.span className="block" animate={{ [axis]: [0, sign * 2.5, 0] }} transition={{ duration: 1.6, repeat: Infinity, ease: 'easeInOut' }}>
          <Icon className="size-4" />
        </motion.span>
      </motion.button>
    )
  }
  return (
    <div className={cn('relative min-h-0 min-w-0', className)}>
      <div ref={ref} onScroll={onScroll} className={cn('h-full min-h-0 overflow-y-auto [scrollbar-width:none] [&::-webkit-scrollbar]:hidden', innerClassName)} {...rest}>{children}</div>
      <AnimatePresence>{(Object.keys(ARROWS) as Direction[]).filter(direction => more[direction]).map(arrow)}</AnimatePresence>
    </div>
  )
}
