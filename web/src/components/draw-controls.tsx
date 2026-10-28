import { DicesIcon, MinusIcon, PlusIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { row } from '@/components/layout'

/** How many to draw at once, remembered across visits under `key` (a per-viewer convenience, so storage may be missing). */
export function useDrawCount(key: string, fallback = 2) {
  const [n, setN] = useState(() => {
    try { return Math.max(1, Math.min(8, Number(localStorage.getItem(key)) || fallback)) } catch { return fallback }
  })
  const step = (d: number) => {
    const next = Math.max(1, Math.min(8, n + d))
    setN(next)
    try { localStorage.setItem(key, String(next)) } catch { /* not remembered */ }
  }
  return [n, step] as const
}

/** The count stepper + the draw button, one pill the step pages float over their bottom-right corner (`className` places it). */
export function DrawControls({ n, step, unit, busy, disabled, onDraw, hint, above, className, max = 8 }: {
  n: number; step: (d: number) => void; unit: string; max?: number; busy?: boolean; disabled?: boolean; onDraw: () => void; hint?: ReactNode; above?: ReactNode; className?: string
}) {
  // a grid, so the `above` slot (the source switcher) sits right over the stepper, left edges aligned, whatever the hint's width
  return (
    <div className={cn('grid items-center justify-end gap-x-2 gap-y-1', hint ? 'grid-cols-[auto_auto_auto]' : 'grid-cols-[auto_auto]', className)} data-testid="draw-controls">
      {above && <div className={cn('row-start-1 justify-self-start', hint ? 'col-start-2' : 'col-start-1')}>{above}</div>}
      {hint && <span className="row-start-2 text-xs tabular-nums text-muted-foreground">{hint}</span>}
      <div className={cn(row('xs', { align: 'center' }), 'rounded-lg bg-muted p-0.5', above && 'row-start-2')} role="group" aria-label={`抽几${unit}`}>
        <Button size="icon-sm" variant="ghost" aria-label={`少一${unit}`} disabled={n <= 1} onClick={() => step(-1)}><MinusIcon /></Button>
        <span className="w-6 text-center text-sm tabular-nums" aria-live="polite">{n}</span>
        <Button size="icon-sm" variant="ghost" aria-label={`多一${unit}`} disabled={n >= max} onClick={() => step(1)}><PlusIcon /></Button>
      </div>
      <Button size="lg" className={cn('tabular-nums', above && 'row-start-2')} onClick={onDraw} disabled={disabled || busy}>
        {busy ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}抽 {n} {unit}
      </Button>
    </div>
  )
}
