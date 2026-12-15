// Branching, the one way every workbench step lets a picture be made from another (handbook §59.62): the design sheet, the four views
// and the motions all build their "change one thing" on these pieces, so a change here shows up in every step.
//   useBranching      which picture's branch panel is open. Held by the PARENT of all the tiles: that is what makes the others
//                     re-measure and glide out of the way (state inside one tile moves nothing else).
//   Branchable        a picture cell: the picture, and under it its branch panel when open; glides when it changes place.
//   branchFrom        spread on the picture itself: the start of the curves to everything made from it.
//   EditBranches      the block under a picture (or set) holding what was made from it, each joined by a curve, with the queued ones
//                     as dashed placeholders. It must sit inside a <Links>. Folded to three hopping dots until opened; a queued change
//                     opens it by itself and scrolls it into view, so the placeholder is never out of sight (§367).
//   MoreNode          the three hopping dots: "there is more behind this", the one control that opens it.
import { motion, useReducedMotion } from 'motion/react'
import { useEffect, useRef, useState, type ComponentProps, type ReactNode } from 'react'
import { InFlight } from '@/components/draw-progress'
import { Press } from '@/components/press'
import { row, stack } from '@/components/layout'
import { Pop } from '@/components/tile'
import { cn } from '@/lib/utils'
import type { Generation } from '@/api'

/** Tiles that change place glide there with this tween: no overshoot, nothing bounces. */
export const GLIDE = { type: 'tween', duration: 0.22, ease: [0.22, 1, 0.36, 1] } as const

export function useBranching() {
  const [openId, setOpenId] = useState<number | string | null>(null)
  return { openId, isOpen: (id: number | string) => openId === id, toggle: (id: number | string) => setOpenId(cur => (cur === id ? null : id)), close: (id?: number | string) => setOpenId(cur => id == null || cur === id ? null : cur) }
}

export function Branchable({ open, panel, children, className, ...rest }: { open: boolean; panel: ReactNode; children: ReactNode } & Omit<ComponentProps<typeof motion.div>, 'layout' | 'transition' | 'children'>) {
  return (
    <motion.div layout="position" transition={GLIDE} className={cn(stack('xs'), 'min-w-0', className)} {...rest}>
      {children}
      {open && <Pop key="branch">{panel}</Pop>}
    </motion.div>
  )
}

/** The start of the curves to what was made from picture `id` (spread onto the picture's own box). */
export const branchFrom = (id: number | string) => ({ 'data-from': `e${id}`, 'data-from-edge': 'bottom' }) as const

export interface Made { key: string | number; source: number; node: ReactNode; below?: ReactNode }

/** Three dots that hop one after the other, with no frame: the user finds them and clicks. Still when the system asks for less motion. */
export function MoreDots() {
  const still = useReducedMotion()
  return (
    <span className={row('xs', { align: 'center' })}>
      {[0, 1, 2].map(i => (
        <motion.span key={i} className="size-2 rounded-full bg-current" animate={still ? undefined : { y: [0, -4, 0] }}
          transition={{ duration: 0.9, repeat: Infinity, delay: i * 0.15, repeatDelay: 0.6, ease: 'easeInOut' }} />
      ))}
    </span>
  )
}

/** The control behind "N made from this": click to open or fold them. */
export function MoreNode({ count, open, onClick, className }: { count: number; open?: boolean; onClick: () => void; className?: string }) {
  return (
    <Press onClick={onClick} aria-expanded={open} aria-label={`${open ? '收起' : '展开'} ${count} 张衍生`} title={`${count} 张衍生，点${open ? '起' : '开'}`}
      className={cn('rounded-full px-1.5 py-2 text-foreground', className)}>
      <MoreDots />
    </Press>
  )
}

export function EditBranches({ made, queued, className }: { made: Made[]; queued: { key: string | number; source: number; gen: Generation }[]; className?: string }) {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const waiting = queued.length
  // a change just queued: open the block and bring the placeholder into view
  useEffect(() => {
    if (!waiting) return
    setOpen(true)
    ref.current?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
  }, [waiting])
  if (!made.length && !queued.length) return null
  if (!open) return <div className={cn('pt-1', className)} data-testid="edit-branches"><MoreNode count={made.length} onClick={() => setOpen(true)} className="-ml-1.5" /></div>
  return (
    <div ref={ref} className={cn(stack('sm'), 'min-w-0 pt-2', className)} data-testid="edit-branches" data-open>
      <MoreNode count={made.length + queued.length} open onClick={() => setOpen(false)} className="-ml-1.5 self-start" />
      <div className={cn(row('md', { wrap: true, align: 'start' }), 'pt-6')}>
        {queued.map(q => <InFlight key={`q${q.key}`} gens={[q.gen]} data-to={`e${q.source}`} className="aspect-square w-44" />)}
        {made.map(x => <div key={x.key} data-to={`e${x.source}`} className="w-44 min-w-0">{x.node}</div>)}
      </div>
      {made.map(x => x.below && <div key={`b${x.key}`}>{x.below}</div>)}
    </div>
  )
}
