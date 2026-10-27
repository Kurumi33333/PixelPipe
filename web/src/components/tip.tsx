import type { ReactElement, ReactNode } from 'react'
import { Kbd } from '@/components/ui/kbd'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'

/** The one hover hint of the app (shadcn tooltip) with an optional shortcut key. `side` is where it prefers to open; it flips
 *  by itself when there is no room, so a control at the window's right or bottom edge never gets a clipped hint. */
export function Tip({ label, kbd, side = 'top', children }: { label: ReactNode; kbd?: string; side?: 'top' | 'bottom' | 'left' | 'right'; children: ReactElement }) {
  return (
    <Tooltip>
      <TooltipTrigger render={children} />
      <TooltipContent side={side}>{label}{kbd && <Kbd>{kbd}</Kbd>}</TooltipContent>
    </Tooltip>
  )
}
