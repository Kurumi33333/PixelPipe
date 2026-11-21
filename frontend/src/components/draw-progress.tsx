// Estimated progress of a draw. Codex reports no real percentage: the bar is the time spent over the usual time for this
// machine (the median of the last finished draws), held at 95% until the picture actually comes back.
import { useEffect, useState } from 'react'
import { Spinner } from '@/components/ui/spinner'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { ENGINE_LABEL, type Generation } from '@/api'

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

const fmt = (s: number) => (s >= 60 ? `${Math.floor(s / 60)} 分 ${Math.round(s % 60)} 秒` : `${Math.round(s)} 秒`)

/** A video job's real steps (§116): done ones with how long they took, the current one with Flow's own percentage or its running time,
 *  the rest dimmed. The steps and their start times come from the backend, nothing here is estimated. */
export function VideoProgress({ label, progress, status }: { label: string; progress: NonNullable<Generation['progress']>; status: string }) {
  const [now, setNow] = useState(() => Date.now() / 1000)
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now() / 1000), 1000)
    return () => clearInterval(t)
  }, [])
  const steps = progress.stages ?? []
  const log = progress.stage_log ?? []
  const at = (k: string) => log.find(([key]) => key === k)?.[1]
  const cur = steps.findIndex(s => s.key === progress.stage)
  return (
    <div className={cn(stack('xs'), 'w-full text-xs')} data-testid="video-progress">
      <span className="font-medium">{label}第 {cur + 1}/{steps.length} 步{status === 'queued' ? ' · 等待开始' : ''}</span>
      {steps.map((s, i) => {
        const t0 = at(s.key)
        const next = steps.slice(i + 1).map(n => at(n.key)).find(v => v != null)
        const state = i < cur || (t0 != null && next != null) ? 'done' : i === cur ? 'now' : 'todo'
        return (
          <span key={s.key} data-step={s.key} data-state={state} className={cn(row('xs', { align: 'center' }), 'justify-between', state === 'todo' && 'opacity-40')}>
            <span className={row('xs', { align: 'center' })}>
              {state === 'now' ? <Spinner /> : <span className={cn('inline-block w-3.5 text-center', state === 'done' && 'text-pass')}>{state === 'done' ? '✓' : '·'}</span>}
              <span className={cn(state === 'now' && 'font-medium')}>{s.label}</span>
            </span>
            <span className="tabular-nums opacity-80">
              {state === 'done' && t0 != null && next != null && fmt(next - t0)}
              {state === 'now' && (progress.stage_pct != null ? `${progress.stage_pct}%` : t0 != null ? fmt(Math.max(0, now - t0)) : '')}
            </span>
          </span>
        )
      })}
    </div>
  )
}

/** The dashed placeholder of draws still in flight: the one place that decides how "being drawn" looks (§369). A video job shows its real
 *  steps, a drawn one its estimated bar, a queued one "排队中". Every step's placeholder (whole rows, one-picture edits, a cell's wall)
 *  is this, never a hand-written spinner. */
export function InFlight({ gens, className, ...rest }: { gens: Generation[]; className?: string; 'data-to'?: string }) {
  return (
    <div className={cn(stack('sm'), 'relative justify-center rounded-lg border-2 border-dashed border-foreground/40 bg-stage p-3 text-white/70', className)} {...rest}>
      {gens.map(g => g.progress?.stages
        ? <VideoProgress key={g.id} status={g.status} progress={g.progress} label={`#${g.id} · ${ENGINE_LABEL[g.engine ?? 'video']} · `} />
        : <DrawProgress key={g.id} status={g.status} progress={g.progress} label={`#${g.id} · ${g.row != null ? `第 ${g.row + 1} 排 · ` : ''}`} />)}
    </div>
  )
}

/** Draws that belong together (a group id) are shown as one placeholder. */
export function groupInFlight(gens: Generation[]): Generation[][] {
  const sets = new Map<string, Generation[]>()
  for (const g of gens) sets.set(g.group ?? `#${g.id}`, [...(sets.get(g.group ?? `#${g.id}`) ?? []), g])
  return [...sets.values()]
}
