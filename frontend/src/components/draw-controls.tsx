import { useMutation, useQueryClient } from '@tanstack/react-query'
import { DicesIcon, MinusIcon, PlusIcon, RefreshCwIcon, Settings2Icon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuGroup, DropdownMenuItem, DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { notify } from '@/lib/notify'
import { cn } from '@/lib/utils'
import { row, stack } from '@/components/layout'
import { ENGINE_LABEL, api, type FlowImageCatalog, type FlowImageModelInfo, type FlowImageOptions } from '@/api'
import { qk } from '@/queries'

export type DrawSource = 'video' | 'flow_image' | 'codex'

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

const DEFAULT_FLOW_IMAGE_OPTIONS: FlowImageOptions = { model: 'Nano Banana 3', resolution: '1K', thinking: '高', agent: false }
const FLOW_IMAGE_OPTIONS_KEY = 'pp.flowImageOptions'
const FALLBACK_FLOW_IMAGE_MODELS: FlowImageModelInfo[] = [
  { name: 'Nano Banana 3', thinking: true },
  { name: 'Nano Banana 2.1', thinking: true },
  { name: 'Nano Banana 2 Lite', thinking: false },
]
const RESOLUTIONS = ['1K', '2K'] satisfies FlowImageOptions['resolution'][]
const THINKING_LEVELS = ['低', '中', '高'] satisfies FlowImageOptions['thinking'][]

function effectiveCatalogModels(catalog?: FlowImageCatalog): FlowImageModelInfo[] {
  return catalog?.models?.length ? catalog.models : FALLBACK_FLOW_IMAGE_MODELS
}

export function useFlowImageOptions(catalog?: FlowImageCatalog) {
  const models = effectiveCatalogModels(catalog)
  const defaultModel = (catalog?.default_model && models.some(m => m.name === catalog.default_model)
    ? catalog.default_model
    : models[0]?.name) ?? DEFAULT_FLOW_IMAGE_OPTIONS.model
  const [options, setOptions] = useState<FlowImageOptions>(() => {
    try {
      const saved = JSON.parse(localStorage.getItem(FLOW_IMAGE_OPTIONS_KEY) ?? 'null') as Partial<FlowImageOptions> | null
      return {
        model: typeof saved?.model === 'string' && saved.model.trim() ? saved.model.trim() : defaultModel,
        resolution: RESOLUTIONS.find(resolution => resolution === saved?.resolution) ?? DEFAULT_FLOW_IMAGE_OPTIONS.resolution,
        thinking: THINKING_LEVELS.find(thinking => thinking === saved?.thinking) ?? DEFAULT_FLOW_IMAGE_OPTIONS.thinking,
        agent: typeof saved?.agent === 'boolean' ? saved.agent : DEFAULT_FLOW_IMAGE_OPTIONS.agent,
      }
    } catch { return { ...DEFAULT_FLOW_IMAGE_OPTIONS, model: defaultModel } }
  })
  const available = models.some(m => m.name === options.model)
  const changeOptions = (next: FlowImageOptions) => {
    setOptions(next)
    try { localStorage.setItem(FLOW_IMAGE_OPTIONS_KEY, JSON.stringify(next)) } catch { /* not remembered */ }
  }
  return [options, changeOptions, available] as const
}

export function FlowImageSettings({ value, onChange, catalog }: { value: FlowImageOptions; onChange: (next: FlowImageOptions) => void; catalog?: FlowImageCatalog }) {
  const qc = useQueryClient()
  const models = effectiveCatalogModels(catalog)
  const activeModel = models.find(m => m.name === value.model)
  const supportsThinking = !!activeModel && activeModel.thinking !== false
  const syncModels = useMutation({
    mutationFn: api.syncFlowImageModels,
    onSuccess: synced => {
      qc.invalidateQueries({ queryKey: qk.status })
      notify.ok('Flow 图片模型已同步', `可用模型：${synced.models.map(m => m.name).join('、')}`)
    },
    onError: e => notify.fail('同步 Flow 模型失败', e),
  })
  return (
    <DropdownMenu>
      <DropdownMenuTrigger render={<Button size="sm" variant="ghost" aria-label="Flow 生图设置" />}>
        <Settings2Icon />{value.agent && 'Agent · '}{value.model} · {value.resolution}{supportsThinking && ` · ${value.thinking}`}
      </DropdownMenuTrigger>
      <DropdownMenuContent side="top" align="end" className="w-auto min-w-48">
        <DropdownMenuCheckboxItem checked={value.agent} closeOnClick={false} onCheckedChange={agent => onChange({ ...value, agent })}>Agent 模式</DropdownMenuCheckboxItem>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          <DropdownMenuLabel>{value.agent ? '默认模型' : '模型'}</DropdownMenuLabel>
          <DropdownMenuRadioGroup value={value.model} onValueChange={next => {
            const model = models.find(option => option.name === next)
            if (model) onChange({ ...value, model: model.name })
          }}>
            {models.map(model => <DropdownMenuRadioItem key={model.name} value={model.name} closeOnClick={false}>{model.name}</DropdownMenuRadioItem>)}
          </DropdownMenuRadioGroup>
        </DropdownMenuGroup>
        <DropdownMenuSeparator />
        <DropdownMenuGroup>
          <DropdownMenuLabel>分辨率</DropdownMenuLabel>
          <DropdownMenuRadioGroup value={value.resolution} onValueChange={next => {
            const resolution = RESOLUTIONS.find(option => option === next)
            if (resolution) onChange({ ...value, resolution })
          }}>
            {RESOLUTIONS.map(resolution => <DropdownMenuRadioItem key={resolution} value={resolution} closeOnClick={false}>{resolution}</DropdownMenuRadioItem>)}
          </DropdownMenuRadioGroup>
        </DropdownMenuGroup>
        {supportsThinking && <>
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
        <DropdownMenuSeparator />
        <DropdownMenuItem closeOnClick={false} disabled={syncModels.isPending} onClick={() => syncModels.mutate()}>
          {syncModels.isPending ? <Spinner /> : <RefreshCwIcon />}
          {syncModels.isPending ? '正在同步 Flow 模型…' : '同步 Flow 模型'}
        </DropdownMenuItem>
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

/** A fixed one-image task has no stepper. All tasks share the same submit position. */
type DrawQuantity = { n: number; step: (d: number) => void; max?: number } | { n: 1; step?: never; max?: never }

export function DrawControls({ n, step, unit, busy, disabled, onDraw, hint, reference, engine = 'Codex', settings, className, max = 8 }: DrawQuantity & {
  unit: string; busy?: boolean; disabled?: boolean; onDraw: () => void
  hint?: ReactNode; reference?: ReactNode; engine?: ReactNode; settings?: ReactNode; className?: string
}) {
  const selectable = typeof engine !== 'string'
  return (
    <div className={cn(stack('xs'), 'max-w-full items-end rounded-lg bg-background/95 p-1', className)} data-testid="draw-controls">
      {selectable && <div className={cn(row('xs', { align: 'center', wrap: true }), 'justify-end')}>
        {engine}{settings}
      </div>}
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-end')}>
        {reference}
        {!selectable && <span className="text-xs font-medium">{engine}</span>}
        {hint && <span className="text-xs tabular-nums text-muted-foreground" role="status">{hint}</span>}
        <div className={row('sm', { align: 'center' })}>
          {step && <div className={cn(row('xs', { align: 'center' }), 'shrink-0 rounded-lg bg-muted p-0.5')} role="group" aria-label={`生成数量（${unit}）`}>
            <Button size="icon-sm" variant="ghost" aria-label={`少一${unit}`} disabled={busy || n <= 1} onClick={() => step(-1)}><MinusIcon /></Button>
            <span className="min-w-9 text-center text-sm tabular-nums" aria-live="polite">{n} {unit}</span>
            <Button size="icon-sm" variant="ghost" aria-label={`多一${unit}`} disabled={busy || n >= max} onClick={() => step(1)}><PlusIcon /></Button>
          </div>}
          <Button size="lg" aria-label={`生成 ${n} ${unit}`} aria-busy={!!busy} onClick={onDraw} disabled={disabled || busy}>
            {busy ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}
            {busy ? '处理中' : step ? '生成' : `生成一${unit}`}
          </Button>
        </div>
      </div>
    </div>
  )
}
