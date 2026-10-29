import type { ReactNode } from 'react'
import { EdgeBlur } from '@/components/edge-blur'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/**
 * The shell every step of the character page shares (handbook §59.60): an optional rail on the left, a content column that scrolls
 * under an edge blur, and `floating` controls over the bottom-right corner. It bleeds through the page's p-6 on the right and
 * bottom, so the scrollbar sits on the window edge and content scrolls out under the blur instead of being cut by a floating box.
 */
export function Workspace({ rail, floating, children, ...rest }: { rail?: ReactNode; floating?: ReactNode; children: ReactNode } & React.ComponentProps<'div'>) {
  return (
    <div className={cn(row('md'), 'relative -mb-6 -mr-6 min-h-0 min-w-0 flex-1')} {...rest}>
      {rail}
      <div className="relative flex min-h-0 min-w-0 flex-1">
        <div className={cn(stack('lg'), 'min-h-0 min-w-0 flex-1 overflow-y-auto pb-20 pr-6 [scrollbar-gutter:stable]')}>{children}</div>
        <EdgeBlur className={cn(rail ? 'inset-x-0' : '-left-6 right-0', 'bottom-0')} height={80} />
        {floating && <div className="absolute bottom-4 right-6 z-10">{floating}</div>}
      </div>
    </div>
  )
}
