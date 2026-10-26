// Estimated progress of a draw. Codex reports no real percentage: the bar is the time spent over the usual time for this
// machine (the median of the last finished draws), held at 95% until the picture actually comes back.
import { useEffect, useState } from 'react'
import { Spinner } from '@/components/ui/spinner'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

export interface DrawProgressInfo { started_at: number | null; typical_s: number }

const SLOW = 2.5   // this many times the usual time and the draw is called slow

export function DrawProgress({ status, progress, label }: { status: string; progress?: DrawProgressInfo; label?: string }) {
  const [now, setNow] = useState(() => Date.now() / 1000)
  const running = status === 'running' && progress?.started_at != null
  useEffect(() => {
    if (!running) return
    const t = setInterval(() => setNow(Date.now() / 1000), 1000)
    return () => clearInterval(t)
  }, [running])
  if (!running || !progress) {
    return <span className={cn(row('xs', { align: 'center' }), 'text-xs')}><Spinner />{label}{status === 'running' ? '生成中' : '排队中'}</span>
  }
  const elapsed = Math.max(0, now - (progress.started_at as number))
  const pct = Math.min(95, Math.round((elapsed / progress.typical_s) * 100))
  const slow = elapsed > progress.typical_s * SLOW
  return (
    <div className={cn(stack('xs'), 'w-4/5 text-xs')} data-testid="draw-progress">
      <span className={row('xs', { align: 'center' })}><Spinner />{label}生成中 · 约 {pct}%</span>
      <div className="h-1.5 w-full overflow-hidden rounded-full bg-white/15">
        <div className={cn('h-full rounded-full transition-[width] duration-1000', slow ? 'bg-warn' : 'bg-primary')} style={{ width: `${pct}%` }} />
      </div>
      <span className="opacity-70">已用 {Math.round(elapsed)} 秒，通常约 {Math.round(progress.typical_s)} 秒（估算）{slow ? ' · 比平时慢' : ''}</span>
    </div>
  )
}
