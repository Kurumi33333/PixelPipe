// The one status vocabulary (UI rules, handbook §343). Whatever the backend calls it, the user reads six words:
//   未开始 · 生成中 · 候选 · 已采用 · 未采用 · 失败
// (A wizard step bar is progress, not status: it says 未开始 · 进行中 · 已完成.)
// Pages map their own state to a `Status` and draw `<StatusBadge>`; they never write these words (or their colours) themselves.
import { Badge } from '@/components/ui/badge'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'

export type Status = 'idle' | 'running' | 'candidate' | 'adopted' | 'skipped' | 'failed'

export const STATUS_LABEL: Record<Status, string> = { idle: '未开始', running: '生成中', candidate: '候选', adopted: '已采用', skipped: '未采用', failed: '失败' }
const TONE: Record<Status, string> = {
  idle: 'bg-muted text-muted-foreground', running: 'bg-secondary text-secondary-foreground', candidate: 'bg-warn/15 text-warn',
  adopted: 'bg-pass/15 text-pass', skipped: 'bg-muted text-muted-foreground', failed: 'bg-fail/15 text-fail',
}

export function StatusBadge({ status, label, className }: { status: Status; label?: string; className?: string }) {
  return (
    <Badge variant="secondary" className={cn('font-normal', TONE[status], className)} data-status={status}>
      {status === 'running' && <Spinner />}{label ?? STATUS_LABEL[status]}
    </Badge>
  )
}

/** The words the backend uses for a draw, a pick or a change proposal, in one table. */
export const toStatus = (raw: string | null | undefined): Status => {
  switch (raw) {
    case 'running': case 'queued': case 'generating': return 'running'
    case 'approved': case 'applied': case 'designed': return 'adopted'
    case 'rejected': case 'rolled_back': case 'abandoned': return 'skipped'
    case 'failed': case 'error': case 'timeout': case 'no_image': return 'failed'
    case 'pending': case 'review': case 'done': case 'candidate': return 'candidate'
    default: return 'idle'
  }
}
