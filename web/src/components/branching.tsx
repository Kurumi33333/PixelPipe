// Branching, the one way every workbench step lets a picture be made from another (handbook §59.62): the design sheet, the four views
// and the motions all build their "change one thing" on these pieces, so a change here shows up in every step.
//   useBranching      which picture's branch panel is open. Held by the PARENT of all the tiles: that is what makes the others
//                     re-measure and glide out of the way (state inside one tile moves nothing else).
//   Branchable        a picture cell: the picture, and under it its branch panel when open; glides when it changes place.
//   branchFrom        spread on the picture itself: the start of the curves to everything made from it.
//   EditBranches      the block under a picture (or set) holding what was made from it, each joined by a curve, with the queued ones
//                     as dashed placeholders. It must sit inside a <Links>.
import { motion } from 'motion/react'
import { useState, type ComponentProps, type ReactNode } from 'react'
import { Spinner } from '@/components/ui/spinner'
import { row, stack } from '@/components/layout'
import { Pop } from '@/components/tile'
import { cn } from '@/lib/utils'

/** Tiles that change place glide there with this tween: no overshoot, nothing bounces. */
export const GLIDE = { type: 'tween', duration: 0.22, ease: [0.22, 1, 0.36, 1] } as const

export function useBranching() {
  const [openId, setOpenId] = useState<number | null>(null)
  return { openId, isOpen: (id: number) => openId === id, toggle: (id: number) => setOpenId(cur => (cur === id ? null : id)), close: () => setOpenId(null) }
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
export const branchFrom = (id: number) => ({ 'data-from': `e${id}`, 'data-from-edge': 'bottom' }) as const

export interface Made { key: string | number; source: number; node: ReactNode; below?: ReactNode }

export function EditBranches({ made, queued, className }: { made: Made[]; queued: { key: string | number; source: number }[]; className?: string }) {
  if (!made.length && !queued.length) return null
  return (
    <div className={cn(stack('sm'), 'min-w-0 pt-8', className)} data-testid="edit-branches">
      <div className={row('md', { wrap: true, align: 'start' })}>
        {queued.map(q => (
          <div key={`q${q.key}`} data-to={`e${q.source}`} className="relative grid aspect-square w-44 place-items-center rounded-lg border-2 border-dashed border-foreground/40 bg-stage text-white/70">
            <span className={row('sm', { align: 'center' })}><Spinner />修改中</span>
          </div>
        ))}
        {made.map(x => <div key={x.key} data-to={`e${x.source}`} className="w-44 min-w-0">{x.node}</div>)}
      </div>
      {made.map(x => x.below && <div key={`b${x.key}`}>{x.below}</div>)}
    </div>
  )
}
