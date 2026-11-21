// Loading / empty / error: one look each, used everywhere (UI rules, handbook §343). Pages never write their own grey sentence.
import type { ReactNode } from 'react'
import { CircleAlertIcon, InboxIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

/** A loading message for the canvas, a skeleton for a region, or an inline spinner beside a control. */
export function LoadingState({ label = '加载中…', inline, centered, className }: {
  label?: string; inline?: boolean; centered?: boolean; className?: string
}) {
  if (inline) return <span role="status" className={cn(row('xs', { align: 'center' }), 'text-sm text-muted-foreground', className)}><Spinner />{label}</span>
  if (centered) return <ContentState role="status" title={label} className={className} icon={<Spinner className="size-6 text-muted-foreground" />} />
  return <Skeleton role="status" aria-label={label} className={cn('h-48 w-full', className)} />
}

type ContentStateProps = {
  title: string; icon: ReactNode; hint?: ReactNode; action?: ReactNode; className?: string; role?: 'alert' | 'status'
}

/** A standalone message centered in its content area, with room to scroll on a short canvas. */
export function ContentState({ title, icon, hint, action, className, role }: ContentStateProps) {
  return (
    <div role={role} className={cn('flex min-h-0 min-w-0 w-full flex-1 overflow-y-auto', className)}>
      <Empty className="m-auto w-auto max-w-full flex-none px-2 py-6">
        <EmptyHeader className="min-w-0">
          <EmptyMedia aria-hidden="true">{icon}</EmptyMedia>
          <EmptyTitle className="wrap-anywhere">{title}</EmptyTitle>
          {hint && <EmptyDescription className="wrap-anywhere">{hint}</EmptyDescription>}
        </EmptyHeader>
        {action}
      </Empty>
    </div>
  )
}

export function EmptyState({ icon = <InboxIcon className="size-8 text-muted-foreground" />, ...props }: Omit<ContentStateProps, 'icon'> & { icon?: ReactNode }) {
  return <ContentState icon={icon} {...props} />
}

/** A short status beside content or controls that are already visible. */
export function InlineState({ children, icon }: { children: ReactNode; icon?: ReactNode }) {
  return <span role="status" className={cn(row('xs', { align: 'center' }), 'min-w-0 text-sm text-muted-foreground')}>{icon}{children}</span>
}

/** A load failed: the reason and a retry. */
export function ErrorState({ title = '加载失败', error, onRetry, retrying, className }: {
  title?: string; error?: unknown; onRetry?: () => void; retrying?: boolean; className?: string
}) {
  const text = error instanceof Error ? error.message : error ? String(error) : undefined
  return (
    <ContentState role="alert" title={title} className={className} icon={<CircleAlertIcon className="size-8 text-destructive" />} hint={text}
      action={onRetry && <Button variant="outline" size="sm" disabled={retrying} onClick={onRetry}>{retrying ? '正在重试…' : '重试'}</Button>} />
  )
}
