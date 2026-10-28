import { DicesIcon, MinusIcon, PlusIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { row } from '@/components/layout'

export type DrawSource = 'video' | 'codex' | 'nanobanana'
const SOURCE_TIPS: Record<DrawSource, [string, string]> = {
  video: ['视频', 'Flow 生成行走视频，再转成像素帧（约 1 分钟/段，约 7 点）'],
  codex: ['Codex', 'Codex 画图（占 Codex 额度，约 1 分钟/张）'],
  nanobanana: ['Nano Banana', 'Nano Banana 画图（Antigravity 订阅，约 2–3 分钟/张）'],
}

/** Who draws: one choice among the sources the step offers (the step without video leaves it out). The pill's `above` slot holds it. */
export function DrawSourceSwitch({ value, onChange, video = false }: { value: DrawSource; onChange: (s: DrawSource) => void; video?: boolean }) {
  const items: DrawSource[] = video ? ['video', 'codex', 'nanobanana'] : ['codex', 'nanobanana']
  return (
    <ToggleGroup variant="outline" size="sm" value={[value]} onValueChange={v => v[0] && onChange(v[0] as DrawSource)} aria-label="候选来源">
      {items.map(k => <ToggleGroupItem key={k} value={k} title={SOURCE_TIPS[k][1]}>{SOURCE_TIPS[k][0]}</ToggleGroupItem>)}
    </ToggleGroup>
  )
}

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
      {above && <div className={cn('col-span-2 row-start-1 justify-self-start', hint ? 'col-start-2' : 'col-start-1')}>{above}</div>}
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
