// Page layout. The shell (sidebar, top bar) never scrolls: every page is a fixed head (title,
// toolbars, filters) above its own scroll region(s), so only content that can overflow moves.
//   <Page>
//     <PageHead>title · actions</PageHead>
//     <PageBody>scrolls</PageBody>                      one scroll region
//     <PageBody fixed>…panes with their own scroll…</PageBody>   split views
//   </Page>
import { motion } from 'motion/react'
import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'

export function Page({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn('flex min-h-0 flex-1 flex-col', className)}>{children}</div>
}

export function PageHead({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn('flex shrink-0 flex-col gap-3 border-b px-6 py-4', className)}>{children}</div>
}

/** Scroll region. `fixed` = no scrolling of its own (children are panes that scroll themselves).
 *  Built on motion with layoutScroll so layout animations inside stay correct while scrolled. */
export function PageBody({ children, className, fixed }: { children: ReactNode; className?: string; fixed?: boolean }) {
  return (
    <motion.div layoutScroll data-testid="page-body"
      className={cn('min-h-0 flex-1 p-6', fixed ? 'overflow-hidden' : 'overflow-y-auto overscroll-contain', className)}>
      {children}
    </motion.div>
  )
}

/** A pane inside a fixed PageBody that scrolls on its own. */
export function Pane({ children, className }: { children: ReactNode; className?: string }) {
  return (
    <motion.div layoutScroll className={cn('min-h-0 overflow-y-auto overscroll-contain', className)}>
      {children}
    </motion.div>
  )
}
