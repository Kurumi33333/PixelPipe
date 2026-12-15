import { TexturePreviewMode, type TileCount } from '@/components/texture-preview-mode'
import { useNavigate, useSearch } from '@tanstack/react-router'
import { qk } from '@/queries'
import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CheckIcon, SparklesIcon } from 'lucide-react'
import { api, type ProjectTexture, type TextureBrief, type TextureDraft } from '@/api'
import { DrawControls } from '@/components/draw-controls'
import { useFlowSubmission } from '@/components/flow-cooldown'
import { Muted, row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { ScrollHint } from '@/components/scroll-hint'
import { ErrorState, InlineState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { notify } from '@/lib/notify'
import { cn } from '@/lib/utils'

const engines = { codex: 'Codex · Luna', flow: 'Flow · Nano Banana 3' } as const
const pending = (item: TextureDraft) => item.status === 'queued' || item.status === 'running'

export function TextureGenerator({ pid, beforeApprove, onApproved }: {
  pid: string
  beforeApprove: () => Promise<void>
  onApproved: (texture: ProjectTexture) => void
}) {
  const [open, setOpen] = useState(false)
  const [family, setFamily] = useState('grass')
  const [engine, setEngine] = useState<TextureBrief['engine']>('codex')
  const [name, setName] = useState('')
  const [detail, setDetail] = useState('')
  const [selected, setSelected] = useState<number>()
  const [tiles, setTiles] = useState<TileCount>(3)
  const client = useQueryClient()
  const key = qk.textureDrafts(pid)
  const { panel, draft } = useSearch({ from: '/p/$pid/tools' })
  const navigate = useNavigate()
  useEffect(() => {
    if (panel !== 'generate') return
    setSelected(draft)
    setOpen(true)
    void navigate({ to: '/p/$pid/tools', params: { pid }, search: {}, replace: true })
  }, [panel, draft, navigate, pid])
  const query = useQuery({
    queryKey: key, queryFn: () => api.textureDrafts(pid),
    refetchInterval: q => q.state.data?.items.some(pending) ? 2500 : false,
  })
  const refresh = () => client.invalidateQueries({ queryKey: key })
  const items = query.data?.items ?? []
  const current = items.find(item => item.id === selected)
  const reviewCount = items.filter(item => item.status === 'review').length
  const families = query.data?.families ?? {}
  const submit = useFlowSubmission()
  const generate = useMutation({
    mutationFn: async () => {
      const brief = { engine, family, name: name.trim(), detail: detail.trim() }
      const send = async (confirmed_until?: number) => {
        const draft = await api.generateTexture(pid, { ...brief, confirmed_until })
        await refresh()
        setSelected(draft.id)
      }
      if (engine === 'flow') await submit([0], (_, until) => send(until))
      else await send()
    },
    onError: error => notify.fail('提交贴图失败', error),
  })
  const decide = useMutation({
    mutationFn: async ({ id, approve }: { id: number; approve: boolean }) => {
      if (approve) {
        await beforeApprove()
        return api.approveTexture(pid, id)
      }
      await api.rejectTexture(pid, id)
    },
    onSuccess: texture => {
      if (texture) {
        onApproved(texture)
        setOpen(false)
        notify.ok('贴图已入库，可继续调色和调整法线')
      }
      setSelected(undefined)
      void refresh()
    },
    onError: error => notify.fail('验收操作失败', error),
  })
  const busy = generate.isPending || decide.isPending
  const reference = current?.family ?? family
  const display = current?.status === 'review' ? api.textureDraftPreview(pid, current.id) : api.textureReference(pid, reference)
  const show = (id?: number) => { setSelected(id); setOpen(true) }
  return <>
    <Button size="sm" disabled={busy} onClick={() => show()}><SparklesIcon />生成贴图</Button>
    {items.length > 0 && <Button size="sm" variant="outline" disabled={busy}
      onClick={() => show(items.find(it => it.status === 'review')?.id ?? items[0].id)}>
      {items.some(pending) && <Spinner />}{reviewCount ? `${reviewCount} 待验收` : '生成记录'}
    </Button>}
    <Dialog open={open} onOpenChange={value => { if (!decide.isPending) setOpen(value) }}>
      <DialogContent className="sm:max-w-4xl">
        <DialogHeader>
          <DialogTitle>{selected == null ? '生成地表贴图' : current?.status === 'review' ? '验收地表贴图' : '生成记录'}</DialogTitle>
          <DialogDescription>沿用 EchoGround 原图风格，每次生成一张。验收通过后进入实用工具。</DialogDescription>
        </DialogHeader>
        {query.isError ? <ErrorState error={query.error} onRetry={() => query.refetch()} /> :
          !query.data ? <LoadingState label="读取贴图草稿…" /> :
          <ScrollHint innerClassName={cn(row('xl'), 'max-h-[75vh]')}>
            <div className={cn(stack('md'), 'w-2/5 shrink-0')}>
              {items.length > 0 && <div className={row('xs', { wrap: true })}>
                <Button size="sm" disabled={busy} variant={selected == null ? 'secondary' : 'outline'}
                  onClick={() => setSelected(undefined)}>新建</Button>
                {items.map(it => <Button key={it.id} size="sm" disabled={busy} className="max-w-full"
                  variant={it.id === selected ? 'secondary' : 'outline'} aria-pressed={it.id === selected}
                  onClick={() => setSelected(it.id)}>
                  <span className="truncate">#{it.id} · {it.name}</span>
                  {pending(it) ? <Spinner /> : it.status === 'review' ? '待验收' : '失败'}
                </Button>)}
              </div>}
              {selected == null ? <>
                <div className={stack('sm')}>
                  <Label>参考材质</Label>
                  <div className={cn(stack('sm'), 'grid grid-cols-3')}>
                    {Object.entries(families).map(([id, title]) => (
                      <Press key={id} aria-pressed={family === id} onClick={() => setFamily(id)}
                        className={cn(stack('xs'), 'rounded-md p-1 text-xs hover:bg-muted', family === id && 'bg-accent ring-1 ring-inset ring-primary')}>
                        <img className="h-12 w-full rounded-sm object-cover [image-rendering:pixelated]" src={api.textureReference(pid, id)} alt="" />
                        {title}
                      </Press>
                    ))}
                  </div>
                </div>
                <div className={stack('xs')}>
                  <Label htmlFor="draft-name">资产名称</Label>
                  <Input id="draft-name" value={name} maxLength={64} onChange={e => setName(e.target.value)} placeholder="例如 mossy_path" />
                </div>
                <div className={stack('xs')}>
                  <Label htmlFor="draft-detail">材质描述</Label>
                  <Textarea id="draft-detail" maxLength={400} value={detail} onChange={e => setDetail(e.target.value)}
                    placeholder="例如 雨后的黄绿草地，夹少量深褐色裸土" />
                  <Muted>纯像素画 · 粗颗粒 · 密集平铺 · 禁用写实光影。生成后自动检查色数、明暗起伏和颗粒密度。</Muted>
                </div>
                <DrawControls n={1} unit="张" disabled={decide.isPending || !name.trim() || !detail.trim()}
                  busy={generate.isPending || items.some(pending)} onDraw={() => generate.mutate()}
                  reference={<Muted size="sm">{families[family]}</Muted>}
                  engine={(['codex', 'flow'] as const).map(id => <Button key={id} size="sm"
                    aria-pressed={engine === id} variant={engine === id ? 'secondary' : 'outline'} onClick={() => setEngine(id)}>
                    {engines[id]}
                  </Button>)} />
              </> : !current ? <>
                <InlineState>找不到候选 #{selected}，请重新选择。</InlineState>
                {!items.length && <Button variant="outline" onClick={() => setSelected(undefined)}>新建贴图</Button>}
              </> : <>
                <span className="break-all font-medium">#{current.id} · {current.name}</span>
                <Muted>{engines[current.engine]} · {families[current.family]}</Muted>
                <p className="break-words text-sm">{current.detail}</p>
                {pending(current) && <InlineState icon={<Spinner />}>{current.status === 'queued' ? '等待生成' : '正在生成'}，可关闭窗口稍后查看。</InlineState>}
                {current.status === 'failed' && <InlineState>{current.error}</InlineState>}
                {!pending(current) && <div className={row('sm', { wrap: true })}>
                  <Button size="sm" variant="outline" disabled={busy} onClick={() => {
                    setEngine(current.engine); setName(current.name); setFamily(current.family); setDetail(current.detail)
                    setSelected(undefined)
                  }}>沿用描述</Button>
                  <Button size="sm" variant="ghost" disabled={busy} onClick={() => decide.mutate({ id: current.id, approve: false })}>
                    {current.status === 'failed' ? '移除记录' : '不通过'}
                  </Button>
                </div>}
              </>}
            </div>
            {(selected == null || current) && <div className={cn(stack('sm'), 'min-w-0 flex-1')}>
              <div className={row('sm', { align: 'center' })}>
                <span className="mr-auto truncate font-medium">{current?.status === 'review' ? `#${current.id} · ${current.name}` : families[reference] + ' · 参考原图'}</span>
                <TexturePreviewMode value={tiles} onChange={setTiles} />
              </div>
              <DraftPreview key={display} src={display} tiles={tiles} busy={busy}
                approve={current?.status === 'review' ? () => decide.mutate({ id: current.id, approve: true }) : undefined} />
            </div>}
          </ScrollHint>}
      </DialogContent>
    </Dialog>
  </>
}

function DraftPreview({ src, tiles, busy, approve }: {
  src: string
  tiles: TileCount
  busy: boolean
  approve?: () => void
}) {
  const [status, setStatus] = useState<'loading' | 'ready' | 'error'>('loading')
  return <>
    <div className={cn('grid aspect-square w-full shrink-0 overflow-hidden rounded-lg bg-muted',
      tiles === 3 ? 'grid-cols-3' : tiles === 2 ? 'grid-cols-2' : 'grid-cols-1')}>
      {Array.from({ length: tiles * tiles }, (_, index) => (
        <img key={index} src={src} alt={index ? '' : '128 像素地表贴图预览'}
          className="size-full min-h-0 min-w-0 [image-rendering:pixelated]"
          onLoad={index ? undefined : () => setStatus('ready')}
          onError={() => setStatus('error')} />
      ))}
    </div>
    {status === 'error' && <InlineState>预览加载失败，请重新打开窗口。</InlineState>}
    <div className={row('sm', { align: 'center', wrap: true })}>
      <Muted>128 × 128 · 检查接缝、颗粒和重复感</Muted>
      {approve && <Button className="ml-auto" size="sm" disabled={busy || status !== 'ready'} onClick={approve}>
        <CheckIcon />通过并入库
      </Button>}
    </div>
  </>
}
