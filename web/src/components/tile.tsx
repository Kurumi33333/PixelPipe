import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'

/** A small dark chip floating on a picture's corner, for the tile's actions. */
export const CHIP = 'absolute z-10 flex items-center rounded-md bg-black/60 text-white backdrop-blur-sm [&_button]:text-white [&_button:hover]:bg-white/15'

/** A tile's border. A ring on the tile itself is an inset shadow painted UNDER its children, so a picture that fills the tile hides it.
 *  The tile (overflow-hidden, rounded) only clips; the border is this layer on top of everything, inside the tile's edge. */
export function Ring({ className }: { className: string }) {
  return <span aria-hidden className={cn('pointer-events-none absolute inset-0 z-20 rounded-[inherit] ring-2 ring-inset', className)} />
}

/** A panel fades in from just above its place; nothing around it moves or stretches. */
export function Pop({ children }: { children: ReactNode }) {
  return <div className="min-w-0 animate-in fade-in slide-in-from-top-1 duration-150">{children}</div>
}
