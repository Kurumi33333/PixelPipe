// High-efficiency 2D GridRoom level designer synced with game/Assets/Valley/Pcg/Rooms/*.json.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  BoxSelectIcon,
  EyeIcon,
  EyeOffIcon,
  MinusIcon,
  MousePointerIcon,
  PaintBucketIcon,
  PaintbrushIcon,
  PipetteIcon,
  PlusIcon,
  SaveIcon,
  Redo2Icon,
  Undo2Icon,
} from 'lucide-react'
import { useCallback, useEffect, useReducer, useState } from 'react'
import { useBlocker } from '@tanstack/react-router'
import { req } from '@/api'
import { useConfirm } from '@/components/confirm'
import { row, stack } from '@/components/layout'
import { ScrollHint } from '@/components/scroll-hint'
import { notify } from '@/lib/notify'
import { LEVEL_COLORS, SURFACES, lightingPresets, roomHistory, startRoom, type EditRoom, type GridRoomPlan,
  type RoomSummary, type LevelBrush, type Selection, type ToolMode, type ViewMode, type PaintChannel } from '@/lib/grid-room'
import { GridRoomCanvas } from './GridRoomCanvas'
import { GridRoomInspector } from './GridRoomInspector'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Tip } from '@/components/tip'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { cn } from '@/lib/utils'

const TOOL_BUTTONS: { id: ToolMode; label: string; key: string; icon: typeof PaintbrushIcon }[] = [
  { id: 'brush', label: '画笔', key: 'B', icon: PaintbrushIcon },
  { id: 'rect', label: '矩形填充', key: 'R', icon: BoxSelectIcon },
  { id: 'fill', label: '油漆桶填充', key: 'F', icon: PaintBucketIcon },
  { id: 'pick', label: '吸管（按住 Alt 临时切换）', key: 'I', icon: PipetteIcon },
  { id: 'select', label: '拖拽/选择物件', key: 'V', icon: MousePointerIcon },
]

export function GridRoomPage({ pid }: { pid: string }) {
  const qc = useQueryClient()
  const base = `/api/projects/${encodeURIComponent(pid)}/gridrooms`

  const listQ = useQuery({
    queryKey: ['gridrooms', pid],
    queryFn: () => req<{ rooms: RoomSummary[]; dir: string }>('GET', base),
  })

  const rooms = listQ.data?.rooms ?? []
  const [selectedFile, setChosen] = useState('')
  if (!selectedFile && rooms.length) {
    setChosen(rooms.find(r => r.file === 'room01_home_homestead')?.file ?? rooms[0].file)
  }
  const [history, dispatch] = useReducer(roomHistory, null, startRoom)
  const { draft, past, future, saved } = history
  const dirty = draft !== saved
  const edit: EditRoom = (plan, gesture) => dispatch({ type: 'edit', plan, gesture })
  const [selection, setSelection] = useState<Selection>(null)
  const ask = useConfirm()
  const discard = useCallback(async () => !dirty || await ask({
    title: '放弃未保存的修改？', description: draft?.displayName || selectedFile,
    confirmLabel: '放弃修改', cancelLabel: '继续编辑', danger: true,
  }), [dirty, ask, draft?.displayName, selectedFile])
  const openRoom = (file: string) => {
    dispatch({ type: 'load', plan: null })
    setChosen(file)
    setSelection(null)
    setSaveMsg('')
    setNewRoomOpen(false)
  }
  const travel = (type: 'undo' | 'redo') => {
    dispatch({ type })
    setSelection(null)
  }

  const detailQ = useQuery({
    queryKey: ['gridroom', pid, selectedFile],
    enabled: !!selectedFile && !draft,
    queryFn: () => req<{ file: string; plan: GridRoomPlan }>('GET', `${base}/${encodeURIComponent(selectedFile)}`),
    gcTime: 0,
  })
  useEffect(() => {
    if (!draft && !detailQ.isError && detailQ.data?.file === selectedFile && !detailQ.isFetching) {
      const plan = detailQ.data.plan
      dispatch({ type: 'load', plan: { ...plan, structures: plan.structures ?? [], props: plan.props ?? [], portals: plan.portals ?? [] } })
    }
  }, [draft, detailQ.data, detailQ.isError, detailQ.isFetching, selectedFile])

  const [tool, setTool] = useState<ToolMode>('brush')
  const [channel, setChannel] = useState<PaintChannel>('surface')
  const [brushSize, setBrushSize] = useState<1 | 3 | 5>(1)
  const [levelBrush, setLevelBrush] = useState<LevelBrush>({ kind: 'fixed', value: 1 })
  const [brushSurface, setBrushSurface] = useState<string>('G')
  const [viewMode, setViewMode] = useState<ViewMode>('combo')
  const [showOverlay, setShowOverlay] = useState(true)

  const [newRoomOpen, setNewRoomOpen] = useState(false)
  const [newRoomStem, setNewRoomStem] = useState('room02_custom')
  const [newRoomName, setNewRoomName] = useState('新关卡区域')
  const [saveMsg, setSaveMsg] = useState<string>('')

  const select = (value: Selection) => {
    setSelection(value)
    if (value) { setTool('select'); setShowOverlay(true) }
  }
  const chooseTool = (next: ToolMode) => {
    setTool(next)
    if (next === 'select') setShowOverlay(true)
    else setSelection(null)
  }
  const saveMut = useMutation({
    mutationFn: ({ file, plan }: { file: string; plan: GridRoomPlan }) =>
      req('PUT', `${base}/${encodeURIComponent(file)}`, plan),
    onSuccess: (_, { plan }) => {
      dispatch({ type: 'saved', plan })
      setSaveMsg('已保存')
      void qc.invalidateQueries({ queryKey: ['gridrooms', pid] })
    },
    onError: error => notify.fail('关卡保存失败，修改已保留', error),
  })
  const createMut = useMutation({
    mutationFn: () => req<{ file: string }>('POST', base, {
      fileStem: newRoomStem.trim(), roomId: newRoomStem.trim(),
      displayName: newRoomName.trim() || newRoomStem.trim(), width: 26, depth: 18,
    }),
    onSuccess: res => {
      openRoom(res.file)
      void qc.invalidateQueries({ queryKey: ['gridrooms', pid] })
    },
    onError: error => notify.fail('新建关卡失败', error),
  })
  const busy = saveMut.isPending || createMut.isPending
  useBlocker({
    disabled: !dirty && !busy,
    shouldBlockFn: async () => busy || !await discard(),
    enableBeforeUnload: dirty || busy,
  })
  const save = () => {
    if (draft && dirty && !busy) saveMut.mutate({ file: selectedFile, plan: draft })
  }

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!draft || e.defaultPrevented || e.isComposing || createMut.isPending ||
          (e.target instanceof Element && e.target.closest('input, textarea, select, [contenteditable="true"], [role="dialog"], [role="listbox"], [role="combobox"], [role="menu"]'))) return
      const k = e.key.toLowerCase()
      if (e.ctrlKey || e.metaKey) {
        if (k === 's') { e.preventDefault(); save() }
        if (k === 'z' || k === 'y') {
          e.preventDefault()
          travel(k === 'y' || e.shiftKey ? 'redo' : 'undo')
        }
        return
      }
      if (e.altKey) return
      const shortcut = TOOL_BUTTONS.find(t => t.key.toLowerCase() === k)
      if (shortcut) chooseTool(shortcut.id)
      else if (/^[0-9]$/.test(k)) {
        setChannel('level')
        setLevelBrush({ kind: 'fixed', value: Number(k) })
        if (tool === 'select' || tool === 'pick') chooseTool('brush')
      } else if (k === '[') setBrushSize(s => (s === 5 ? 3 : 1))
      else if (k === ']') setBrushSize(s => (s === 1 ? 3 : 5))
      else if (k === 'h') setShowOverlay(v => !v)
      else {
        const surf = SURFACES.find(s => s.key.toLowerCase() === k)
        if (surf) {
          setChannel('surface')
          setBrushSurface(surf.code)
          if (tool === 'select' || tool === 'pick') chooseTool('brush')
        }
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  if (listQ.isLoading) return <div className="p-6"><LoadingState label="加载关卡网格…" /></div>
  if (listQ.error && !listQ.data) return <div className="p-6"><ErrorState error={listQ.error} onRetry={() => void listQ.refetch()} /></div>

  return (
    <div className="flex h-full min-h-0 flex-col overflow-hidden">
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'shrink-0 justify-between border-b px-3 py-1.5')}>
        <div className={cn(row('xs', { align: 'center', wrap: true }), 'min-w-0')}>
          <Select value={selectedFile} disabled={busy} onValueChange={async v => {
            if (v && v !== selectedFile && await discard()) openRoom(v)
          }}>
            <SelectTrigger aria-label="选择关卡" className="h-7 w-48 text-xs">
              <SelectValue placeholder="选择房间" />
            </SelectTrigger>
            <SelectContent>
              {rooms.map(r => (
                <SelectItem key={r.file} value={r.file}>
                  {r.displayName || r.file} ({r.width}×{r.depth})
                </SelectItem>
              ))}
            </SelectContent>
          </Select>

          <Select
            items={lightingPresets}
            disabled={!draft || createMut.isPending}
            value={draft?.lightingPreset ?? 'Village'}
            onValueChange={value => {
              if (!draft || !value || value === (draft.lightingPreset ?? 'Village')) return
              edit({ ...draft, lightingPreset: value })
            }}
          >
            <SelectTrigger aria-label="环境光照" className="h-7 w-28 text-xs">
              光照 <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {Object.entries(lightingPresets).map(([value, label]) => (
                <SelectItem key={value} value={value}>{label}</SelectItem>
              ))}
            </SelectContent>
          </Select>

          <Button variant="outline" size="xs" disabled={busy} onClick={() => setNewRoomOpen(v => !v)}>
            <PlusIcon className="mr-1 size-3.5" />新建
          </Button>

          <Tip label="撤销" kbd="Ctrl Z" side="bottom">
            <Button size="icon-sm" variant="ghost" aria-label="撤销" disabled={!past.length || createMut.isPending} onClick={() => travel('undo')}>
              <Undo2Icon />
            </Button>
          </Tip>

          <Tip label="重做" kbd="Ctrl Shift Z" side="bottom">
            <Button size="icon-sm" variant="ghost" aria-label="重做" disabled={!future.length || createMut.isPending} onClick={() => travel('redo')}>
              <Redo2Icon />
            </Button>
          </Tip>
        </div>

        <div className={cn(row('xs', { align: 'center' }), 'shrink-0')}>
          {dirty && <Badge variant="secondary" className="text-[11px]">未保存</Badge>}
          {saveMsg && !dirty && <span className="text-xs text-emerald-400">{saveMsg}</span>}
          <Tip label="保存到 Unity JSON" kbd="Ctrl S" side="bottom">
            <Button size="xs" disabled={!draft || !dirty || busy} onClick={save}>
              <SaveIcon className="mr-1 size-3.5" />{saveMut.isPending ? '保存中…' : '保存'}
            </Button>
          </Tip>
        </div>
      </div>

      {newRoomOpen && (
        <div className={cn(row('sm', { align: 'center', wrap: true }), 'shrink-0 border-b bg-muted/30 px-3 py-2')}>
          <Input className="h-7 w-44 text-xs" aria-label="关卡文件名" disabled={createMut.isPending} value={newRoomStem} onChange={e => setNewRoomStem(e.target.value)} placeholder="文件名 (room02_forest)" />
          <Input className="h-7 w-44 text-xs" aria-label="显示名称" disabled={createMut.isPending} value={newRoomName} onChange={e => setNewRoomName(e.target.value)} placeholder="显示名称" />
          <Button size="xs" disabled={busy || !newRoomStem.trim()} onClick={async () => { if (await discard()) createMut.mutate() }}>创建 26×18</Button>
          <Button size="xs" variant="ghost" disabled={busy} onClick={() => setNewRoomOpen(false)}>取消</Button>
        </div>
      )}

      {detailQ.isLoading && <div className="p-6"><LoadingState label="读取网格数据…" /></div>}
      {detailQ.error && <div className="p-6"><ErrorState error={detailQ.error} onRetry={() => void detailQ.refetch()} /></div>}

      {!selectedFile && !newRoomOpen && <EmptyState title="暂无关卡" hint="点击新建，创建第一张地图。" />}
      {draft && (
        <div className="flex min-h-0 flex-1 overflow-hidden" inert={createMut.isPending}>
          <ScrollHint className="w-48 shrink-0 border-r" innerClassName={cn(stack('md'), 'p-3 text-xs')}>
            <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
              <span className="font-semibold">绘制工具</span>
              <span className="text-muted-foreground">{TOOL_BUTTONS.find(t => t.id === tool)?.label.split('（')[0]}</span>
            </div>
            <div className={row('xs')} role="toolbar" aria-label="工具">
              {TOOL_BUTTONS.map(t => (
                <Tip key={t.id} label={t.label} kbd={t.key} side="bottom">
                  <Button
                    size="icon-xs"
                    variant={tool === t.id ? 'default' : 'ghost'}
                    aria-pressed={tool === t.id}
                    aria-label={t.label}
                    onClick={() => chooseTool(t.id)}
                  >
                    <t.icon />
                  </Button>
                </Tip>
              ))}
            </div>

            {tool === 'brush' && (
              <div className={row('xs', { align: 'center' })}>
                <span className="mr-auto">笔刷</span>
                <Tip label="缩小笔刷" kbd="[" side="bottom">
                  <Button size="icon-sm" variant="ghost" aria-label="缩小笔刷" disabled={brushSize <= 1} onClick={() => setBrushSize(s => (s === 5 ? 3 : 1))}>
                    <MinusIcon />
                  </Button>
                </Tip>
                <span className="w-8 text-center text-xs tabular-nums">{brushSize}×{brushSize}</span>
                <Tip label="放大笔刷" kbd="]" side="bottom">
                  <Button size="icon-sm" variant="ghost" aria-label="放大笔刷" disabled={brushSize >= 5} onClick={() => setBrushSize(s => (s === 1 ? 3 : 5))}>
                    <PlusIcon />
                  </Button>
                </Tip>
              </div>

            )}
            <div className="grid grid-cols-2 gap-1">
              <Button size="xs" variant={channel === 'surface' ? 'default' : 'outline'} onClick={() => setChannel('surface')}>地表</Button>
              <Button size="xs" variant={channel === 'level' ? 'default' : 'outline'} onClick={() => setChannel('level')}>高度</Button>
            </div>

            {channel === 'surface' ? (
              <div className={stack('xs')}>
                {SURFACES.map(s => (
                  <Button
                    key={s.code}
                    size="xs"
                    variant={brushSurface === s.code ? 'default' : 'outline'}
                    className="justify-between px-2"
                    onClick={() => { setBrushSurface(s.code); if (tool === 'select' || tool === 'pick') chooseTool('brush') }}
                  >
                    <span className={cn(row('xs', { align: 'center' }), 'truncate')}>
                      <span className="h-2.5 w-2.5 shrink-0 rounded-[2px] border border-white/30" style={{ backgroundColor: s.color }} />
                      {s.label}
                    </span>
                    <span className="text-[10px] opacity-60">{s.key}</span>
                  </Button>
                ))}
              </div>
            ) : (
              <div className={stack('xs')}>
                <div className="grid grid-cols-2 gap-1">
                  <Button
                    size="xs"
                    variant={levelBrush.kind === 'delta' && levelBrush.delta === 1 ? 'default' : 'outline'}
                    onClick={() => { setLevelBrush({ kind: 'delta', delta: 1 }); if (tool === 'select' || tool === 'pick') chooseTool('brush') }}
                  >
                    +1 抬高
                  </Button>
                  <Button
                    size="xs"
                    variant={levelBrush.kind === 'delta' && levelBrush.delta === -1 ? 'default' : 'outline'}
                    onClick={() => { setLevelBrush({ kind: 'delta', delta: -1 }); if (tool === 'select' || tool === 'pick') chooseTool('brush') }}
                  >
                    -1 降低
                  </Button>
                </div>
                <div className="grid grid-cols-2 gap-1">
                  {[0, 1, 2, 3, 4, 5, 6, 7, 8, 9].map(lvl => (
                    <Button
                      key={lvl}
                      size="xs"
                      variant={levelBrush.kind === 'fixed' && levelBrush.value === lvl ? 'default' : 'outline'}
                      className="justify-start gap-1.5 px-2"
                      onClick={() => { setLevelBrush({ kind: 'fixed', value: lvl }); if (tool === 'select' || tool === 'pick') chooseTool('brush') }}
                    >
                      <span className="h-2.5 w-2.5 shrink-0 rounded-[2px] border border-white/25" style={{ backgroundColor: LEVEL_COLORS[lvl] }} />
                      L{lvl}
                    </Button>
                  ))}
                </div>
              </div>
            )}

            <div className="mt-auto border-t border-border pt-2 text-[11px] leading-relaxed text-muted-foreground">
              <div><code>Alt+点</code> 取样</div>
              <div><code>右键</code> 降层 / 擦回草地</div>
              <div><code>V</code> 拖拽建筑与道具</div>
            </div>
          </ScrollHint>

          <div className={cn(stack('xs'), 'min-w-0 flex-1')}>
            <div className={cn(row('sm', { align: 'center', wrap: true }), 'px-2 pt-2 text-xs')}>
              <span className="mr-auto">视图</span>
              <div className={row('xs', { align: 'center' })}>
                {(['combo', 'surface', 'level'] as ViewMode[]).map(m => (
                  <Button
                    key={m}
                    size="xs"
                    variant={viewMode === m ? 'default' : 'ghost'}
                    className="h-5 px-2 text-[11px]"
                    aria-pressed={viewMode === m} onClick={() => setViewMode(m)}
                  >
                    {m === 'combo' ? '叠加' : m === 'surface' ? '地表' : '高度'}
                  </Button>
                ))}
              </div>

              <Tip label="显示/隐藏物件层" kbd="H" side="bottom">
                <Button size="xs" variant={showOverlay ? 'secondary' : 'outline'} onClick={() => setShowOverlay(v => !v)}>
                  {showOverlay ? <EyeIcon className="mr-1 size-3.5" /> : <EyeOffIcon className="mr-1 size-3.5" />}
                  物件
                </Button>
              </Tip>
            </div>
            <GridRoomCanvas key={selectedFile} draft={draft} tool={tool} channel={channel} brushSize={brushSize}
              levelBrush={levelBrush} brushSurface={brushSurface} viewMode={viewMode} showOverlay={showOverlay}
              selection={selection} select={select} edit={edit} sample={(surface, level) => {
                setBrushSurface(surface)
                setLevelBrush({ kind: 'fixed', value: level })
                if (tool === 'pick') chooseTool('brush')
              }} />
          </div>
          <GridRoomInspector draft={draft} selection={selection} edit={edit} select={select} />
        </div>
      )}
    </div>
  )
}
