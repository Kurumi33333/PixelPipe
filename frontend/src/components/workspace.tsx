import type { ReactNode } from 'react'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/**
 * The shell every step of the character page shares (handbook §59.60): an optional rail on the left, a content column that scrolls
 * under an edge blur, and `floating` controls over the bottom-right corner. It bleeds through the page's p-6 on the right and
 * bottom, so the scrollbar sits on the window edge and content scrolls out under the blur instead of being cut by a floating box.
 */
export function Workspace({ rail, floating, contentClassName, children, ...rest }: {
  rail?: ReactNode; floating?: ReactNode; contentClassName?: string; children: ReactNode
} & React.ComponentProps<'div'>) {
  return (
    <div className={cn(row('md'), 'relative -mb-6 -mr-6 min-h-0 min-w-0 flex-1')} {...rest}>
      {rail}
      <div className="relative flex min-h-0 min-w-0 flex-1">
        <div className={cn(stack('lg'), 'min-h-0 min-w-0 flex-1 overflow-y-auto pb-20 pr-6 [scrollbar-gutter:stable]', contentClassName)}>{children}</div>
        {floating && <div className="absolute bottom-4 left-0 right-6 z-10 grid justify-items-end pointer-events-none [&>*]:pointer-events-auto">{floating}</div>}
      </div>
    </div>
  )
}
