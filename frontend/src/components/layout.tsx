// Layout vocabulary: the only place that spells out gaps and page widths. Pages compose these instead of writing
// `flex flex-col gap-N` by hand, so spacing stays on one scale (xs 6px, sm 8px, md 12px, lg 16px, xl 24px).
import type { ReactNode } from 'react'
import { cn } from '@/lib/utils'

export type Gap = 'xs' | 'sm' | 'md' | 'lg' | 'xl'
const GAP: Record<Gap, string> = { xs: 'gap-1.5', sm: 'gap-2', md: 'gap-3', lg: 'gap-4', xl: 'gap-6' }
export type Align = 'start' | 'center' | 'end' | 'baseline'
const ALIGN: Record<Align, string> = { start: 'items-start', center: 'items-center', end: 'items-end', baseline: 'items-baseline' }

/** Vertical stack (`align` is the horizontal axis here): `className={stack('md')}` works on any element, including shadcn parts (CardContent, TabsContent ...). */
export const stack = (gap: Gap = 'md', align?: Align) => cn('flex flex-col', align && ALIGN[align], GAP[gap])

/** Horizontal row; `wrap` lets it flow onto more lines, `align` is the cross axis. */
export const row = (gap: Gap = 'sm', opts: { align?: Align; wrap?: boolean } = {}) =>
  cn('flex', opts.wrap && 'flex-wrap', opts.align && ALIGN[opts.align], GAP[gap])

const WIDTH = { narrow: 'max-w-3xl', medium: 'max-w-4xl', wide: 'max-w-6xl', full: 'max-w-none' } as const

/** A routed page's content column: capped width, sections one `xl` apart (a tab body passes a smaller `gap`). */
export function Page({ width = 'wide', gap = 'xl', className, children, ...rest }: { width?: keyof typeof WIDTH; gap?: Gap; className?: string; children: ReactNode } & React.ComponentProps<'div'>) {
  return <div className={cn(stack(gap), WIDTH[width], className)} {...rest}>{children}</div>
}

/** A page column that scrolls on its own. Cards draw their 1px ring inside their own box (ring-inset in ui/card.tsx), so a scroll
 *  container can no longer clip it; never put an outer ring/shadow on something that sits flush against a scrolling edge. */
export function ScrollColumn({ gap = 'lg', className, children, ...rest }: { gap?: Gap; className?: string; children: ReactNode } & React.ComponentProps<'div'>) {
  return <div className={cn(stack(gap), 'min-h-0 flex-1 overflow-y-auto', className)} {...rest}>{children}</div>
}

/** Main content with a narrow rail on the right (the app sidebar is already on the left, so the page reads as three columns).
 *  The rail sticks to the top of the scroll column; below `lg` it moves above the content. */
export function Split({ rail, className, children }: { rail: ReactNode; className?: string; children: ReactNode }) {
  return (
    <div className={cn('grid items-start gap-4 lg:grid-cols-[minmax(0,1fr)_15rem]', className)}>
      <div className={cn(stack('lg'), 'min-w-0')}>{children}</div>
      <aside className="max-lg:order-first lg:sticky lg:top-0">{rail}</aside>
    </div>
  )
}

export function PageTitle({ className, children }: { className?: string; children: ReactNode }) {
  return <h1 className={cn('text-xl font-semibold', className)}>{children}</h1>
}

/** A bordered block inside a page or card (one step of a flow, a group of related controls). */
export function Panel({ className, children, ...rest }: { className?: string; children: ReactNode } & React.ComponentProps<'div'>) {
  return <div className={cn(stack('md'), 'rounded-lg border bg-card p-4', className)} {...rest}>{children}</div>
}

/** Secondary text: `xs` for captions and hints, `sm` for a sentence under a heading. */
export function Muted({ size = 'xs', className, children, ...rest }: { size?: 'xs' | 'sm'; className?: string; children: ReactNode } & React.ComponentProps<'p'>) {
  return <p className={cn(size === 'xs' ? 'text-xs' : 'text-sm', 'text-muted-foreground', className)} {...rest}>{children}</p>
}
