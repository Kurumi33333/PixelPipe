// The order of work, shared by every workbench (character page, asset roster): numbered circles joined by a line, click to open a step.
// `state` says how far the work is (done / now / todo); `shown` is the step on screen. Progress, not status (see status.tsx).
import { CheckIcon } from 'lucide-react'
import { Press } from '@/components/press'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

export interface StepItem { key: string; label: string; state: 'done' | 'now' | 'todo'; hint?: string }

export function StepBar({ items, shown, onPick }: { items: StepItem[]; shown: string; onPick: (key: string) => void }) {
  return (
    <ol className={cn(row('sm', { align: 'center', wrap: true }), 'text-sm')} aria-label="流程">
      {items.map((it, i) => (
        <li key={it.key} className={row('sm', { align: 'center' })} aria-current={it.state === 'now' ? 'step' : undefined}>
          <Press onClick={() => onPick(it.key)} aria-pressed={it.key === shown}
            className={cn(row('sm', { align: 'center' }), 'rounded-md px-1.5 py-0.5 transition-colors hover:button-surface aria-pressed:button-surface hover:bg-accent', it.key === shown && 'bg-accent')}>
            <span className={cn('flex size-6 items-center justify-center rounded-full border text-xs',
              it.state === 'done' && 'border-pass bg-pass text-background', it.state === 'now' && 'border-primary bg-primary text-primary-foreground',
              it.state === 'todo' && 'text-muted-foreground')}>
              {it.state === 'done' ? <CheckIcon className="size-3.5" /> : i + 1}
            </span>
            <span className={cn(it.state === 'todo' && it.key !== shown && 'text-muted-foreground', it.key === shown && 'font-medium')}>{it.label}</span>
            {it.hint && <span className="text-xs text-muted-foreground">{it.hint}</span>}
          </Press>
          {i < items.length - 1 && <span className="mx-1 h-px w-6 bg-border" />}
        </li>
      ))}
    </ol>
  )
}
