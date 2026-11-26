import { DicesIcon, MinusIcon, PlusIcon, Settings2Icon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuGroup, DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { row } from '@/components/layout'
import { ENGINE_LABEL, type Engine, type FlowImageOptions } from '@/api'

export type DrawSource = Exclude<Engine, 'nanobanana'>

const SOURCE_TIPS: Record<DrawSource, string> = {
  video: 'Flow 生成视频，一段同时生成南、西、北三个方向',
  codex: 'Codex 画图（占 Codex 额度，约 1 分钟/张）',
  flow_image: '在 Flow 里生成动作帧序列',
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

const DEFAULT_FLOW_IMAGE_OPTIONS: FlowImageOptions = { model: 'Nano Banana 2.1', thinking: '高', agent: false }
const FLOW_IMAGE_OPTIONS_KEY = 'pp.flowImageOptions'
const FLOW_IMAGE_MODELS = ['Nano Banana 2.1', 'Nano Banana Pro', 'Nano Banana 2 Lite'] satisfies FlowImageOptions['model'][]
const THINKING_LEVELS = ['低', '中', '高'] satisfies FlowImageOptions['thinking'][]

export function useFlowImageOptions() {
  const [options, setOptions] = useState<FlowImageOptions>(() => {
    try {
      const saved = JSON.parse(localStorage.getItem(FLOW_IMAGE_OPTIONS_KEY) ?? 'null') as Partial<FlowImageOptions> | null
      return {
        model: FLOW_IMAGE_MODELS.find(model => model === saved?.model) ?? DEFAULT_FLOW_IMAGE_OPTIONS.model,
        thinking: THINKING_LEVELS.find(thinking => thinking === saved?.thinking) ?? DEFAULT_FLOW_IMAGE_OPTIONS.thinking,
        agent: typeof saved?.agent === 'boolean' ? saved.agent : DEFAULT_FLOW_IMAGE_OPTIONS.agent,
      }
    } catch { return DEFAULT_FLOW_IMAGE_OPTIONS }
  })
  const changeOptions = (next: FlowImageOptions) => {
    setOptions(next)
    try { localStorage.setItem(FLOW_IMAGE_OPTIONS_KEY, JSON.stringify(next)) } catch { /* not remembered */ }
  }
  return [options, changeOptions] as const
}

export function FlowImageSettings({ value, onChange }: { value: FlowImageOptions; onChange: (next: FlowImageOptions) => void }) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger render={<Button size="icon-sm" variant="ghost" aria-label="Flow 生图设置" title="Flow 生图设置" />}><Settings2Icon /></DropdownMenuTrigger>
      <DropdownMenuContent side="top" align="end" className="w-auto min-w-48">
        <DropdownMenuCheckboxItem checked={value.agent} closeOnClick={false} onCheckedChange={agent => onChange({ ...value, agent })}>Agent 模式</DropdownMenuCheckboxItem>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          <DropdownMenuLabel>{value.agent ? '默认模型' : '模型'}</DropdownMenuLabel>
          <DropdownMenuRadioGroup value={value.model} onValueChange={next => {
            const model = FLOW_IMAGE_MODELS.find(option => option === next)
            if (model) onChange({ ...value, model })
          }}>
            {FLOW_IMAGE_MODELS.map(model => <DropdownMenuRadioItem key={model} value={model} closeOnClick={false}>{model}</DropdownMenuRadioItem>)}
          </DropdownMenuRadioGroup>
        </DropdownMenuGroup>
        {value.model === DEFAULT_FLOW_IMAGE_OPTIONS.model && <>
          <DropdownMenuSeparator />
          <DropdownMenuGroup>
            <DropdownMenuLabel>思考强度</DropdownMenuLabel>
            <DropdownMenuRadioGroup value={value.thinking} onValueChange={next => {
              const thinking = THINKING_LEVELS.find(option => option === next)
              if (thinking) onChange({ ...value, thinking })
            }}>
              {THINKING_LEVELS.map(thinking => <DropdownMenuRadioItem key={thinking} value={thinking} closeOnClick={false}>{thinking}</DropdownMenuRadioItem>)}
            </DropdownMenuRadioGroup>
          </DropdownMenuGroup>
        </>}
      </DropdownMenuContent>
    </DropdownMenu>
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
