import { TexturePreviewMode, type TileCount } from '@/components/texture-preview-mode'
import { useNavigate, useSearch } from '@tanstack/react-router'
import { qk } from '@/queries'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDownIcon, DownloadIcon, ImageIcon, RotateCcwIcon, SparklesIcon, Trash2Icon, Undo2Icon, UploadIcon } from 'lucide-react'
import { useCallback, useEffect, useEffectEvent, useMemo, useRef, useState } from 'react'
import { useConfirm } from '@/components/confirm'
import { Muted, PageTitle, row, stack } from '@/components/layout'
import { TextureGenerator } from '@/components/texture-generator'
import { FilePicker } from '@/components/press'
import { ScrollHint } from '@/components/scroll-hint'
import { ErrorState, InlineState, LoadingState } from '@/components/states'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Slider } from '@/components/ui/slider'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { notify } from '@/lib/notify'
import { cn } from '@/lib/utils'
import { useImageInput } from '@/hooks/use-image-input'
import { useTexturePreview } from '@/hooks/use-texture-preview'
import { api, type ProjectTexture, type TextureClassifyResult } from './api'

type CanvasView = 'grade' | 'albedo' | 'normal'

interface ToolParams {
  contrast: number
  whiteLevel: number
  blackLevel: number
  saturation: number
  hue: number
  normalStrength: number
  contentScale: number
  targetSize: string
  paletteColors: string
  seamlessEdge: number
  normalMethod: 'auto' | 'spritefusion' | 'luminance'
}

const DEFAULT_GRADE = {
  contrast: 1.0,
  whiteLevel: 1.0,
  blackLevel: 0.0,
  saturation: 1.0,
  hue: 0,
}
const DEFAULT_SURFACE: Omit<ToolParams, keyof typeof DEFAULT_GRADE> = {
  normalStrength: 2.4,
  contentScale: 1,
  targetSize: '128',
  paletteColors: '64',
  seamlessEdge: 0.06,
  normalMethod: 'luminance',
}

interface StoredToolsState {
  selectedId: string | null
  canvasView: CanvasView
  tiledPreview: TileCount | boolean
  exportDirectory: string
  params: ToolParams
}

function loadStoredState(pid: string): Partial<StoredToolsState> {
  try {
    const raw = localStorage.getItem(`pixelpipe.tools.${pid}`)
    return raw ? (JSON.parse(raw) as Partial<StoredToolsState>) : {}
  } catch {
    return {}
  }
}

function SliderField({
  label,
  value,
  defaultValue,
  min,
  max,
  step,
  format,
  onChange,
  onEditingChange,
  onPreview,
}: {
  label: string
  value: number
  defaultValue: number
  min: number
  max: number
  step: number
  format?: (v: number) => string
  onChange: (v: number) => void
  onEditingChange: (editing: boolean) => void
  onPreview?: (value: number | null) => void
}) {
  const [dragging, setDragging] = useState<number | null>(null)
  const shown = dragging ?? value
  const dirty = Math.abs(shown - defaultValue) > 1e-3
  return (
    <div className={stack('xs')}>
      <div className={row('xs', { align: 'center' })}>
        <Label className="flex-1 text-xs">{label}</Label>
        <span className="font-mono text-xs tabular-nums text-muted-foreground">{format ? format(shown) : shown.toFixed(2)}</span>
        <Button
          variant="ghost"
          size="icon-xs"
          disabled={!dirty}
          aria-label={`恢复${label}默认值`}
          title={`恢复默认值 (${format ? format(defaultValue) : defaultValue.toFixed(2)})`}
          onClick={() => { setDragging(null); onEditingChange(false); onPreview?.(null); onChange(defaultValue) }}
        >
          <RotateCcwIcon className="size-3" />
        </Button>
      </div>
      <Slider
        value={[shown]}
        min={min}
        max={max}
        step={step}
        onValueChange={v => {
          const next = Array.isArray(v) ? v[0] : v
          if (typeof next === 'number' && !Number.isNaN(next)) { setDragging(next); onEditingChange(true); onPreview?.(next) }
        }}
        onValueCommitted={v => {
          const next = Array.isArray(v) ? v[0] : v
          setDragging(null)
          onPreview?.(null)
          onEditingChange(false)
          if (typeof next === 'number' && Number.isFinite(next)) onChange(next)
        }}
        onPointerCancel={() => { setDragging(null); onPreview?.(null); onEditingChange(false) }}
      />
    </div>
  )
}

export function ToolsPage({ pid }: { pid: string }) {
  const qc = useQueryClient()
  const ask = useConfirm()
  const key = useMemo(() => qk.textures(pid), [pid])
  const { texture, panel } = useSearch({ from: '/p/$pid/tools' })
  const navigate = useNavigate()
  const canvasRef = useRef<HTMLCanvasElement>(null)

  const { data, isError, error, refetch, isFetching } = useQuery({
    queryKey: key,
    queryFn: () => api.toolsTextures(pid),
  })

  const [initial] = useState(() => loadStoredState(pid))
  const [selectedId, setSelectedId] = useState<string | null>(initial.selectedId ?? null)
  const [name, setName] = useState('')
  const [loadedId, setLoadedId] = useState<string | null>(null)
  const [adjusting, setAdjusting] = useState(false)
  const [previewPatch, setPreviewPatch] = useState<Partial<ToolParams> | null>(null)
  const [canvasView, setCanvasView] = useState<CanvasView>(initial.canvasView ?? 'albedo')
  const [tiledPreview, setTiledPreview] = useState<TileCount>(initial.tiledPreview === 3 ? 3 : initial.tiledPreview === true || initial.tiledPreview === 2 ? 2 : 1)

  // Unified editable parameters with undo history & localStorage persistence
  const [params, setParams] = useState<ToolParams>(() => ({ ...DEFAULT_GRADE, ...DEFAULT_SURFACE, ...(initial.params ?? {}) }))
  const { contrast, whiteLevel, blackLevel, saturation, hue, normalStrength, contentScale, targetSize, paletteColors, seamlessEdge, normalMethod } = params
  const [undoStack, setUndoStack] = useState<ToolParams[]>([])
  const lastUndoAtRef = useRef(0)

  const commitParams = useCallback((patch: Partial<ToolParams>, nextView?: CanvasView) => {
    const now = Date.now()
    setParams(prev => {
      if (now - lastUndoAtRef.current > 350) {
        setUndoStack(st => [...st.slice(-29), prev])
      }
      lastUndoAtRef.current = now
      return { ...prev, ...patch }
    })
    if (nextView) setCanvasView(nextView)
  }, [])

  const undo = useCallback(() => {
    setUndoStack(st => {
      if (st.length === 0) return st
      const prev = st[st.length - 1]
      setParams(prev)
      lastUndoAtRef.current = 0
      notify.info('已撤回上一步调整')
      return st.slice(0, -1)
    })
  }, [])

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'z') {
        if (e.defaultPrevented || (e.target instanceof Element &&
          e.target.closest('input, textarea, [contenteditable="true"], [role="dialog"], [role="alertdialog"]'))) return
        e.preventDefault()
        undo()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [undo])

  const [pathOpen, setPathOpen] = useState(false)
  const [advancedOpen, setAdvancedOpen] = useState(false)
  const [classifyResult, setClassifyResult] = useState<TextureClassifyResult | null>(null)

  const [exportDirectory, setExportDirectory] = useState(initial.exportDirectory ?? 'textures')

  // Auto-persist settings per project so refreshing never loses adjustments
  useEffect(() => {
    try {
      const payload: StoredToolsState = { selectedId, canvasView, tiledPreview, exportDirectory, params }
      localStorage.setItem(`pixelpipe.tools.${pid}`, JSON.stringify(payload))
    } catch {
      /* ignore quota/private mode */
    }
  }, [pid, selectedId, canvasView, tiledPreview, exportDirectory, params])

  const items = data?.items ?? []
  const exportDirectories = data?.export_directories ?? []
  const directory = exportDirectories.find(d => d.id === exportDirectory) ?? exportDirectories[0]
  const active: ProjectTexture | undefined = items.find(it => it.id === selectedId) ?? items[0]

  const selectTexture = (texture: ProjectTexture) => {
    setAdjusting(false)
    setPreviewPatch(null)
    setSelectedId(texture.id)
    setLoadedId(texture.id)
    setName(texture.name)
    setClassifyResult(null)
    lastUndoAtRef.current = 0
    setUndoStack([])
    setParams({
      contrast: texture.contrast ?? 1, blackLevel: texture.black_level ?? 0,
      whiteLevel: texture.white_level ?? 1, saturation: texture.saturation ?? 1, hue: texture.hue ?? 0,
      targetSize: '128', contentScale: texture.content_scale ?? 1, paletteColors: String(texture.palette_colors ?? 64),
      seamlessEdge: texture.seamless_edge ?? 0.06, normalStrength: texture.normal_strength ?? 2.4,
      normalMethod: texture.normal_method === 'spritefusion' || texture.normal_method === 'auto' ? texture.normal_method : 'luminance',
    })
    setCanvasView(texture.canvas_view === 'normal' ? 'normal' : 'grade')
  }
  if (active && loadedId !== active.id) selectTexture(active)

  const activeId = active?.id
  const savedSettings = useMemo(() => ({
    name: name.trim() || active?.name || 'custom_texture', canvas_view: canvasView,
    contrast, black_level: blackLevel, white_level: whiteLevel, saturation, hue,
    target_size: Number(targetSize) || 128, palette_colors: Number(paletteColors) || 0,
    content_scale: contentScale, seamless_edge: seamlessEdge, normal_strength: normalStrength, normal_method: normalMethod,
  }), [name, active?.name, canvasView, contrast, blackLevel, whiteLevel, saturation, hue, targetSize, paletteColors, seamlessEdge, normalStrength, normalMethod, contentScale])
  const saveQueue = useRef<Promise<void>>(Promise.resolve())
  const persistSettings = useCallback(async () => {
    if (!activeId || loadedId !== activeId) return
    const save = saveQueue.current.catch(() => {}).then(async () => {
      const updated = await api.saveTextureSettings(pid, activeId, savedSettings)
      qc.setQueryData<Awaited<ReturnType<typeof api.toolsTextures>>>(key, previous => previous
        ? { ...previous, items: previous.items.map(item => item.id === updated.id ? updated : item) } : previous)
    })
    saveQueue.current = save
    await save
  }, [activeId, loadedId, pid, savedSettings, qc, key])
  const switchTexture = async (next: ProjectTexture) => {
    if (next.id === activeId) return
    await persistSettings()
    selectTexture(next)
  }
  const applySearch = useEffectEvent(async () => {
    const next = texture ? items.find(it => it.id === texture) : active
    if (!next) {
      notify.warn(texture ? '贴图已不在当前项目中' : '请先上传或生成贴图')
      return
    }
    await switchTexture(next)
    if (panel === 'normal') {
      setCanvasView('normal')
      setAdvancedOpen(true)
    }
  })
  const ready = !!data
  useEffect(() => {
    if (!ready || panel === 'generate' || (!texture && !panel)) return
    void applySearch().catch(error => notify.fail('切换贴图失败', error))
    void navigate({ to: '/p/$pid/tools', params: { pid }, search: {}, replace: true })
  }, [ready, texture, panel, navigate, pid])
  const renderPending = Boolean(active && Object.entries(savedSettings).some(([field, value]) =>
    field !== 'name' && field !== 'canvas_view' && active.render_settings?.[field] !== value))
  useEffect(() => {
    if (!activeId || loadedId !== activeId || adjusting) return
    const timer = window.setTimeout(() => { void persistSettings().catch(e => notify.fail('保存资产调整失败', e)) }, 400)
    return () => window.clearTimeout(timer)
  }, [activeId, loadedId, persistSettings, adjusting])
  useEffect(() => {
    const finish = () => setAdjusting(false)
    window.addEventListener('pointerup', finish)
    window.addEventListener('pointercancel', finish)
    window.addEventListener('blur', finish)
    return () => {
      window.removeEventListener('pointerup', finish)
      window.removeEventListener('pointercancel', finish)
      window.removeEventListener('blur', finish)
    }
  }, [])
  const latestSave = useRef(persistSettings)
  useEffect(() => { latestSave.current = persistSettings }, [persistSettings])
  useEffect(() => () => { void latestSave.current().catch(e => notify.fail('保存资产调整失败', e)) }, [])

  const resetGrading = () => {
    commitParams(DEFAULT_GRADE, 'grade')
  }

  const resetPixelAndNormal = () => {
    commitParams(DEFAULT_SURFACE)
  }

  const exportAsset = useMutation({
    mutationFn: async (tid: string) => {
      await persistSettings()
      return api.exportTexture(pid, tid, {
        name: name.trim() || active?.name || tid,
        directory: directory?.id ?? '',
      })
    },
    onSuccess: (res) => {
      void qc.invalidateQueries({ queryKey: key })
      notify.ok(`已导出资产：${res.directory}`)
    },
    onError: (e) => notify.fail('资产导出失败', e),
  })

  const classify = useMutation({
    mutationFn: (tid: string) => api.classifyTexture(pid, { tid }),
    onSuccess: (res, tid) => {
      if (tid !== activeId) return
      setClassifyResult(res)
      notify.ok(`Codex 识别为「${res.category_zh}」，请选择规范名称`)
    },
    onError: (e) => notify.fail('Codex 识别失败', e),
  })

  const remove = useMutation({
    mutationFn: (tid: string) => api.deleteProjectTexture(pid, tid),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: key })
      void qc.invalidateQueries({ queryKey: ['project', pid, 'trash'] })
      notify.ok('贴图已移入回收站，可恢复')
    },
    onError: (e) => notify.fail('删除失败', e),
  })

  const imageInput = useImageInput(async image => {
    await persistSettings()
    addTexture(await api.importTextureSource(pid, { name: image.name, data: image.data }))
  })

  function addTexture(created: ProjectTexture) {
    qc.setQueryData<Awaited<ReturnType<typeof api.toolsTextures>>>(key, previous => previous
      ? { ...previous, items: [created, ...previous.items.filter(it => it.id !== created.id)] } : previous)
    selectTexture(created)
    void qc.invalidateQueries({ queryKey: key })
  }

  const normalPreview = canvasView === 'normal'
  const previewKind = normalPreview ? 'normal_base' : 'pixel_base'
  const previewRevision = normalPreview ? active?.normal_base_revision ?? active?.normal_revision ?? active?.revision : active?.pixel_revision ?? active?.albedo_revision ?? active?.revision
  useTexturePreview(canvasRef, {
    source: activeId ? `${api.textureFile(pid, activeId, previewKind)}?v=${previewRevision ?? ''}` : '',
    contentScale: previewPatch?.contentScale ?? contentScale,
    normal: normalPreview, applyGrade: previewKind === 'pixel_base',
    grade: { blackLevel, whiteLevel, contrast, saturation, hue, ...previewPatch },
    tiles: tiledPreview,
  })

  if (!data && isError) return <ErrorState className="h-full" error={error} onRetry={() => refetch()} retrying={isFetching} />
  if (!data) return <LoadingState className="h-full" label="正在加载工具台…" />

  const hasEditableSource = Boolean(active)

  return (
    <div {...imageInput.dropHandlers} className={cn(stack('md'), 'relative h-full min-h-0')}>
      {imageInput.dragging && (
        <div className="pointer-events-none absolute inset-0 z-20 grid place-items-center rounded-lg bg-background/90 ring-2 ring-primary ring-inset">
          <span className="text-sm font-medium">松开以读取图片</span>
        </div>
      )}
      {/* Compact single-line header */}
      <div className={row('md', { align: 'center', wrap: true })}>
        <PageTitle>实用工具</PageTitle>
        <div className={row('sm', { align: 'center', wrap: true })}>
          <TextureGenerator pid={pid} beforeApprove={persistSettings} onApproved={addTexture} />
          <FilePicker accept="image/*" onFiles={imageInput.onFiles}>
            {open => (
              <Button variant="outline" size="sm" onClick={open} disabled={imageInput.loading}>
                {imageInput.loading ? <Spinner /> : <UploadIcon data-icon="inline-start" />}上传贴图
              </Button>
            )}
          </FilePicker>
          <Muted className="text-xs">支持 Ctrl+V 粘贴或拖入图片</Muted>
          <Label htmlFor="texture-asset-name">资产名称</Label>
          <Input
            id="texture-asset-name"
            maxLength={64}
            className="h-8 w-44"
            placeholder="如 rustic_brick"
            value={active ? name : ''}
            disabled={!active}
            onBlur={() => setName(name.trim() || active?.name || '')}
            onChange={e => setName(e.target.value)}
          />
          <Button variant="outline" size="sm" disabled={!hasEditableSource || imageInput.loading || classify.isPending} onClick={() => activeId && classify.mutate(activeId)}>
            {classify.isPending ? <Spinner /> : <SparklesIcon data-icon="inline-start" />}
            AI 建议名称
          </Button>
        </div>
        <div className={row('xs', { align: 'center' })}>
          <Button variant="ghost" size="sm" disabled={undoStack.length === 0} onClick={undo}>
            <Undo2Icon data-icon="inline-start" />撤销 (Ctrl+Z)
          </Button>
        </div>
      </div>

      {/* Single-screen 3-column workspace (no outer scroll, zero nested cards) */}
      <div className="grid min-h-0 flex-1 gap-4 lg:grid-cols-[14rem_minmax(0,1fr)_19rem]">
        {/* Left: Project texture library (ScrollHint, zero scrollbar) */}
        <ScrollHint className="min-h-0 rounded-lg border bg-card" innerClassName={cn(stack('xs'), 'p-3')}>
          <div className={row('xs', { align: 'center' })}>
            <ImageIcon className="size-3.5 text-muted-foreground" />
            <span className="text-xs font-semibold">项目贴图 ({items.length})</span>
          </div>
          {items.length === 0
            ? <InlineState>暂无贴图</InlineState>
            : items.map(it => (
              <div key={it.id} className={cn(
                row('xs', { align: 'center' }),
                'min-w-0 justify-between rounded-md border px-2 py-1.5 transition-colors',
                active?.id === it.id ? 'border-primary bg-accent/40' : 'hover:bg-accent/20',
              )}>
                <Button variant="ghost" size="sm" className="h-auto min-w-0 flex-1 justify-start p-0 text-left" onClick={async () => {
                  try {
                    await switchTexture(it)
                  } catch (error) {
                    notify.fail('保存资产调整失败', error)
                  }
                }}>
                  <div className={cn(stack('xs'), 'min-w-0')}>
                    <span className="truncate text-xs font-medium">{it.name}</span>
                    <Muted className="text-xs">
                      {it.has_albedo === false ? '原图 · 待生成' : `${it.target_size}px`}
                    </Muted>
                  </div>
                </Button>
                <Button variant="ghost" size="icon-xs" aria-label={`删除 ${it.name}`} onClick={async () => {
                  if (!await ask({ title: `删除贴图「${it.name}」？`, description: '将移入回收站，可恢复。', danger: true })) return
                  remove.mutate(it.id)
                }}>
                  <Trash2Icon className="size-3.5 text-muted-foreground" />
                </Button>
              </div>
            ))}
        </ScrollHint>

        {/* Center: Direct Canvas Stage (no Card wrapper) */}
        <div className={cn(stack('sm'), 'min-h-0')}>
          <div className={row('sm', { align: 'center', wrap: true })}>
            <Tabs value={canvasView === 'normal' ? 'normal' : 'grade'} onValueChange={v => setCanvasView(v as CanvasView)}>
              <TabsList>
                <TabsTrigger value="grade">{targetSize}px 颜色图</TabsTrigger>
                <TabsTrigger value="normal" disabled={!hasEditableSource}>法线贴图</TabsTrigger>
              </TabsList>
            </Tabs>
            <TexturePreviewMode value={tiledPreview} onChange={setTiledPreview} />
          </div>
          {classifyResult && (
            <div className={row('xs', { align: 'center', wrap: true })}>
              <Badge variant="secondary">{classifyResult.category_zh}</Badge>
              {classifyResult.candidates.map(c => (
                <Button key={c.name_en} variant={name === c.name_en ? 'default' : 'outline'} size="xs" onClick={() => {
                  setName(c.name_en)
                  notify.ok(`已采用：${c.label_zh} (${c.name_en})`)
                }}>
                  {c.label_zh} · <span className="font-mono opacity-75">{c.name_en}</span>
                </Button>
              ))}
            </div>
          )}
          <canvas aria-label={active ? `${active.name} · ${normalPreview ? '法线' : '颜色图'} (${active.target_size}px)` : ''} ref={canvasRef} data-testid="texture-preview" className="min-h-0 w-full flex-1 rounded-lg border bg-muted/20" />
        </div>

        {/* Right: Ordered Pipeline (ScrollHint, zero scrollbar) */}
        <ScrollHint key={activeId} className="min-h-0 rounded-lg border bg-card" innerClassName={cn(stack('md'), 'p-3.5')}>
          {/* Step 1: Basic Color Grading */}
          <div className={stack('sm')}>
            <div className={row('xs', { align: 'center' })}>
              <span className="flex-1 text-xs font-semibold">1. 基础调色</span>
              <Button variant="ghost" size="xs" onClick={resetGrading}>
                <RotateCcwIcon data-icon="inline-start" />重置调色
              </Button>
            </div>
            <SliderField onPreview={v => { setPreviewPatch(v === null ? null : { contrast: v }); if (v !== null) setCanvasView('grade') }} onEditingChange={setAdjusting} label="对比度" value={contrast} defaultValue={1.0} min={0.5} max={2.0} step={0.02} onChange={v => commitParams({ contrast: v }, 'grade')} />
            <SliderField onPreview={v => { setPreviewPatch(v === null ? null : { whiteLevel: v }); if (v !== null) setCanvasView('grade') }} onEditingChange={setAdjusting} label="白色色阶" value={whiteLevel} defaultValue={1.0} min={0.55} max={1.0} step={0.01} onChange={v => commitParams({ whiteLevel: v }, 'grade')} />
            <SliderField onPreview={v => { setPreviewPatch(v === null ? null : { blackLevel: v }); if (v !== null) setCanvasView('grade') }} onEditingChange={setAdjusting} label="黑色色阶" value={blackLevel} defaultValue={0.0} min={0.0} max={0.45} step={0.01} onChange={v => commitParams({ blackLevel: v }, 'grade')} />
            <SliderField onPreview={v => { setPreviewPatch(v === null ? null : { saturation: v }); if (v !== null) setCanvasView('grade') }} onEditingChange={setAdjusting} label="饱和度" value={saturation} defaultValue={1.0} min={0.0} max={2.0} step={0.02} onChange={v => commitParams({ saturation: v }, 'grade')} />
            <SliderField onPreview={v => { setPreviewPatch(v === null ? null : { hue: v }); if (v !== null) setCanvasView('grade') }} onEditingChange={setAdjusting} label="色相" value={hue} defaultValue={0} min={-180} max={180} step={1} format={v => `${Math.round(v)}°`} onChange={v => commitParams({ hue: v }, 'grade')} />
          </div>

          {/* Step 2: Pixelize & Normal (after color grading) */}
          <div className={cn(stack('sm'), 'border-t pt-3')}>
            <div className={row('xs', { align: 'center' })}>
              <span className="flex-1 text-xs font-semibold">2. 纹理与法线</span>
              <Button variant="ghost" size="xs" onClick={resetPixelAndNormal}>
                <RotateCcwIcon data-icon="inline-start" />默认
              </Button>
            </div>
            <SliderField onPreview={v => setPreviewPatch(v === null ? null : { contentScale: v })} onEditingChange={setAdjusting} label="纹理缩放" value={contentScale} defaultValue={1} min={0.25} max={4} step={0.05} format={v => `${v.toFixed(2)}×`} onChange={v => commitParams({ contentScale: v })} />
            <Muted>放大更稀，缩小重复平铺更密；画布和导出固定 128×128。</Muted>


            <Collapsible open={advancedOpen} onOpenChange={setAdvancedOpen}>
              <CollapsibleTrigger render={<Button variant="ghost" size="xs" className="w-full justify-between px-1" />}>
                <span>像素化与法线设置</span>
                <ChevronDownIcon className={cn('size-3.5 transition-transform', advancedOpen && 'rotate-180')} />
              </CollapsibleTrigger>
              <CollapsibleContent className={cn(stack('xs'), 'pt-2')}>
                <SliderField onEditingChange={setAdjusting} label="法线强度" value={normalStrength} defaultValue={2.4} min={0.2} max={6.0} step={0.1} onChange={v => commitParams({ normalStrength: v }, 'normal')} />
                <div className="grid grid-cols-2 gap-2">
                  <div className={stack('xs')}>
                    <Label className="text-xs">画布尺寸</Label>
                    <span className="text-xs text-muted-foreground">128 × 128 px（固定）</span>
                  </div>
                  <div className={stack('xs')}>
                    <Label className="text-xs">法线引擎</Label>
                    <Select value={normalMethod} onValueChange={v => { if (v === 'auto' || v === 'spritefusion' || v === 'luminance') commitParams({ normalMethod: v }) }}>
                      <SelectTrigger className="h-8"><SelectValue /></SelectTrigger>
                      <SelectContent>
                        <SelectItem value="luminance">平铺亮度法线</SelectItem>
                        <SelectItem value="spritefusion">SpriteFusion</SelectItem>
                      </SelectContent>
                    </Select>
                  </div>
                </div>
                <div className="grid grid-cols-2 gap-2">
                  <div className={stack('xs')}>
                    <Label htmlFor="adv-pal" className="text-xs">色数 (0不限)</Label>
                    <Input id="adv-pal" onFocus={() => setAdjusting(true)} onBlur={() => setAdjusting(false)} className="h-8" type="number" min={0} max={256} value={paletteColors} onChange={e => commitParams({ paletteColors: e.target.value })} />
                  </div>
                  <div className={stack('xs')}>
                    <Label htmlFor="adv-seam" className="text-xs">无缝羽化</Label>
                    <Input id="adv-seam" onFocus={() => setAdjusting(true)} onBlur={() => setAdjusting(false)} className="h-8" type="number" step="0.01" min={0} max={0.25} value={seamlessEdge} onChange={e => commitParams({ seamlessEdge: Number(e.target.value) || 0 })} />
                  </div>
                </div>
              </CollapsibleContent>
            </Collapsible>

            <InlineState>{renderPending || imageInput.loading
              ? <><Spinner />正在更新颜色图与法线…</>
              : !active ? '请先上传或生成贴图' : '颜色图与法线已自动保存'}</InlineState>
          </div>

          <div className={cn(stack('sm'), 'border-t pt-3')}>
            <span className="text-xs font-semibold">3. 导出资产</span>
            <Collapsible open={pathOpen} onOpenChange={setPathOpen}>
              <CollapsibleTrigger render={<Button variant="ghost" size="sm" className="w-full justify-between px-1" />}>
                <span className="truncate">导出至 {directory?.label}</span>
                <ChevronDownIcon className={cn('size-3.5 transition-transform', pathOpen && 'rotate-180')} />
              </CollapsibleTrigger>
              <CollapsibleContent className={cn(stack('xs'), 'pt-2')}>
                <Label htmlFor="texture-export-directory">导出目录</Label>
                <Select value={directory?.id ?? ''} onValueChange={v => { if (v) setExportDirectory(v) }}>
                  <SelectTrigger id="texture-export-directory" className="h-8"><SelectValue /></SelectTrigger>
                  <SelectContent>
                    {exportDirectories.map(d => (
                      <SelectItem key={d.id} value={d.id}>{d.label}</SelectItem>
                    ))}
                  </SelectContent>
                </Select>
                <Muted className="break-all text-xs">{directory?.path}</Muted>
                {active?.exported_to && (
                  <Muted className="break-all text-xs">上次导出至：{active.exported_to}</Muted>
                )}
              </CollapsibleContent>
            </Collapsible>
            <Muted>同时导出颜色图和法线图。同名时新建目录，保留原文件。</Muted>
            <Button variant="outline" disabled={!active || imageInput.loading || exportAsset.isPending || !directory} onClick={() => active && exportAsset.mutate(active.id)}>
              {exportAsset.isPending ? <Spinner /> : <DownloadIcon data-icon="inline-start" />}
              导出到目录
            </Button>
          </div>
        </ScrollHint>
      </div>
    </div>
  )
}
