import { DicesIcon, MinusIcon, PlusIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { row } from '@/components/layout'
import { ENGINE_LABEL, type Engine } from '@/api'

export type DrawSource = Exclude<Engine, 'nanobanana'>

const SOURCE_TIPS: Record<DrawSource, string> = {
  video: 'Flow 生成视频，一段同时生成南、西、北三个方向',
  codex: 'Codex 画图（占 Codex 额度，约 1 分钟/张）',
  flow_image: '在 Flow 里用 Nano Banana 2.1 直接生成动作帧序列',
}

/** Sources offered for motion clips. */
export function DrawSourceSwitch({ value, onChange, flowImage = false }: { value: DrawSource; onChange: (s: DrawSource) => void; flowImage?: boolean }) {
  const items: DrawSource[] = flowImage ? ['video', 'flow_image', 'codex'] : ['video', 'codex']
  return (
    <ToggleGroup variant="outline" size="sm" value={[value]} onValueChange={v => { const next = items.find(k => k === v[0]); if (next) onChange(next) }} aria-label="候选来源">
      {items.map(k => <ToggleGroupItem key={k} value={k} title={SOURCE_TIPS[k]}>{k === 'video' && flowImage ? 'Flow 视频' : ENGINE_LABEL[k]}</ToggleGroupItem>)}
    </ToggleGroup>
  )
}

/** How many to draw at once, remembered across visits under `key` (a per-viewer convenience, so storage may be missing). */
export function useDrawCount(key: string, fallback = 2, max = 8) {
  const [n, setN] = useState(() => {
    try { return Math.max(1, Math.min(max, Math.trunc(Number(localStorage.getItem(key))) || fallback)) } catch { return fallback }
  })
  const step = (d: number) => {
    const next = Math.max(1, Math.min(max, n + d))
    setN(next)
    try { localStorage.setItem(key, String(next)) } catch { /* not remembered */ }
  }
  return [n, step] as const
}

/** The count stepper + the draw button, one pill the step pages float over their bottom-right corner (`className` places it). */
export function DrawControls({ n, step, unit, busy, disabled, onDraw, hint, above, className, max = 8 }: {
  n: number; step: (d: number) => void; unit: string; max?: number; busy?: boolean; disabled?: boolean; onDraw: () => void; hint?: ReactNode; above?: ReactNode; className?: string
}) {
  const controlColumn = hint ? 'col-start-2' : 'col-start-1'
  return (
    <div className={cn('grid items-center justify-end gap-x-2 gap-y-1', hint && 'grid-cols-[auto_auto]', className)} data-testid="draw-controls">
      {above && <div className={cn(controlColumn, 'row-start-1 justify-self-start')}>{above}</div>}
      {hint && <span className={cn('col-start-1 text-xs tabular-nums text-muted-foreground', above ? 'row-start-2' : 'row-start-1')}>{hint}</span>}
      <div className={cn(row('sm', { align: 'center' }), controlColumn, above ? 'row-start-2' : 'row-start-1')}>
        <div className={cn(row('xs', { align: 'center' }), 'shrink-0 rounded-lg bg-muted p-0.5')} role="group" aria-label={`抽几${unit}`}>
          <Button size="icon-sm" variant="ghost" aria-label={`少一${unit}`} disabled={n <= 1} onClick={() => step(-1)}><MinusIcon /></Button>
          <span className="w-6 text-center text-sm tabular-nums" aria-live="polite">{n}</span>
          <Button size="icon-sm" variant="ghost" aria-label={`多一${unit}`} disabled={n >= max} onClick={() => step(1)}><PlusIcon /></Button>
        </div>
        <Button size="lg" className="grow tabular-nums" onClick={onDraw} disabled={disabled || busy}>
          {busy ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}抽 {n} {unit}
        </Button>
      </div>
    </div>
  )
}
