// The effect's second-level page (handbook §492): the big stage on the left, everything you can change on the right (colours, seed,
// mirror, glow, enlargement, name, rework, origin) and the buttons that take it into the project; plus the code editor.
import { useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { CodeIcon, CopyPlusIcon, DicesIcon, HeartIcon, MoonIcon, SunIcon } from 'lucide-react'
import { ErrorState, LoadingState } from '@/components/states'
import { useConfirm } from '@/components/confirm'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Slider } from '@/components/ui/slider'
import { Textarea } from '@/components/ui/textarea'
import { Toggle } from '@/components/ui/toggle'
import { ScrollHint } from '@/components/scroll-hint'
import { Press } from '@/components/press'
import { Muted, row, stack } from '@/components/layout'
import { notify } from '@/lib/notify'
import { cn } from '@/lib/utils'
import { api, type FxEffect, type FxItem, type FxOptions } from './api'
import { cleanOpts, framesOf, SheetPlayer, useDebounced, type Sprite } from './EffectsParts'

export function EffectFavorite({ fav, onFav, name }: { fav: boolean; onFav: (on: boolean) => void; name?: string }) {
  const label = fav ? '取消收藏' : '收藏'
  return <Toggle size="sm" pressed={fav} onPressedChange={onFav} aria-label={name ? `${label} ${name}` : '收藏'} title={label}>
    <HeartIcon className={fav ? 'fill-current' : ''} />
  </Toggle>
}

export function Detail({ pid, fx, rev, item, palettes, fav, onFav, onAdopted, onRemoved, editing, editor, onEdit, onDerive, onRenamed, onDeleted }: {
  pid: string; fx: FxEffect; rev: number; item?: FxItem; palettes: Record<string, string[]>; fav: boolean
  onFav: (on: boolean) => void; onAdopted: (it: FxItem) => void; onRemoved: () => void
  editing: boolean; editor?: ReactNode; onEdit: () => void; onDerive: () => void; onRenamed: () => void; onDeleted: () => void
}) {
  const ask = useConfirm()
  const [opts, setOpts] = useState<FxOptions>(item?.options ?? {})
  const [scale, setScale] = useState(item?.scale ?? 1)
  const [name, setName] = useState(item?.name ?? fx.name)
  const [light, setLight] = useState(false)   // the stage background: dark by default, glow reads as light on dark
  const [busy, setBusy] = useState(false)
  const applied = useDebounced(cleanOpts(opts), 250)
  const sp: Sprite = { url: api.fxSheet(fx.id, applied, rev), cell: fx.size, fps: fx.fps, frames: framesOf(fx), loop: fx.loop }
  const same = (a?: string[], b?: string[]) => (a ?? []).join() === (b ?? []).join()
  const dirty = !!item && (JSON.stringify(cleanOpts(opts)) !== JSON.stringify(cleanOpts(item.options)) || scale !== item.scale || name.trim() !== item.name)
  const touched = Object.keys(cleanOpts(opts)).length > 0

  const adopt = async (asNew: boolean) => {
    setBusy(true)
    try {
      const it = await api.fxAdopt(pid, { id: fx.id, options: cleanOpts(opts), scale, name: name.trim() || undefined, slug: asNew ? undefined : item?.clip })
      notify.ok(item && !asNew ? `已更新：${it.name}` : `已入库：${it.name}`)
      onAdopted(it)
    } catch (e) { notify.fail('没入库', e) } finally { setBusy(false) }
  }
  const removeOwn = async () => {
    if (!fx.slug || !(await ask({ title: `把自制特效「${fx.name}」删掉？`, description: '代码一起删除，已入库的图不受影响。', danger: true }))) return
    try { await api.fxCustomRemove(pid, fx.slug); notify.ok('已删除'); onDeleted() } catch (e) { notify.fail('没删成', e) }
  }
  const remove = async () => {
    if (!item || !(await ask({ title: `把「${item.name}」从特效库里删掉？`, description: '只删库里这一份，原特效目录不受影响。', danger: true }))) return
    try { await api.fxRemove(pid, item.clip); notify.ok('已删除'); onRemoved() } catch (e) { notify.fail('没删成', e) }
  }

  return (
    <div className="grid h-full min-h-0 gap-6 lg:grid-cols-[minmax(0,1fr)_24rem]" data-testid="fx-detail">
      {editing && editor
        ? <div className="flex min-h-0 pb-6">{editor}</div>
        : (
          <div className="relative min-h-[20rem] overflow-hidden rounded-lg bg-muted/30">
            <SheetPlayer sprite={sp} light={light} pad={24} testid="fx-stage" />
            <Button size="icon-sm" variant="ghost" className="absolute right-1 top-1" aria-label={light ? '换成暗背景' : '换成亮背景'} title={light ? '暗背景' : '亮背景'} onClick={() => setLight(v => !v)}>
              {light ? <MoonIcon /> : <SunIcon />}
            </Button>
          </div>
        )}
      <ScrollHint className="-mr-6" innerClassName="pb-6 pr-6">
      <div className={stack('md')}>
      <div className={stack('xs')}>
        <Input value={name} onChange={e => setName(e.target.value)} aria-label="名称" className="font-medium"
          onBlur={() => { if (fx.custom && !item && fx.slug && name.trim() && name.trim() !== fx.name) api.fxCustomSave(pid, fx.slug, { name: name.trim() }).then(onRenamed).catch(e => notify.fail('没改成', e)) }} />
        <Muted>{fx.loop ? '循环' : '单次'} · {framesOf(fx)} 帧 · {fx.size[0]}×{fx.size[1]} · {+fx.duration.toFixed(2)} 秒</Muted>
        <Muted>{fx.desc}</Muted>
      </div>

      <div className={stack('xs')}>
        <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
          <span className="text-xs font-medium">配色</span>
          <Button size="sm" variant="ghost" disabled={!touched} onClick={() => setOpts({})}>还原</Button>
        </div>
        <div className={row('xs', { wrap: true })}>
          {[['', fx.palette ?? []] as const, ...Object.entries(palettes)].map(([k, ramp]) => {
            const on = k === '' ? !opts.palette : same(opts.palette, ramp)
            return (
              <Press key={k || 'default'} title={k || '原色'} aria-label={k || '原色'} aria-pressed={on}
                onClick={() => setOpts(o => ({ ...o, palette: k === '' ? undefined : ramp }))}
                className={cn('h-6 w-10 rounded-md ring-inset', on ? 'ring-2 ring-ring' : 'ring-1 ring-border')}
                style={{ background: `linear-gradient(90deg, ${(ramp.length ? ramp : ['#888']).join(',')})` }} />
            )
          })}
        </div>
      </div>

      <div className={row('sm', { align: 'center' })}>
        <label className={cn(row('xs', { align: 'center' }), 'text-xs font-medium')}>种子
          <Input type="number" className="w-20" min={0} max={99999} placeholder="默认" value={opts.seed ?? ''}
            onChange={e => setOpts(o => ({ ...o, seed: e.target.value === '' ? undefined : Math.max(0, Math.min(99999, Math.round(Number(e.target.value)))) }))} />
        </label>
        <Button size="icon-sm" variant="secondary" aria-label="换一个种子" title="换一个种子（同一个特效的另一种随机）" onClick={() => setOpts(o => ({ ...o, seed: Math.floor(Math.random() * 1000) }))}><DicesIcon /></Button>
        <Toggle size="sm" pressed={!!opts.flip} onPressedChange={v => setOpts(o => ({ ...o, flip: v }))} aria-label="水平翻转">翻转</Toggle>
      </div>
      <div className={row('xs', { align: 'center' })}>
        <span className="w-8 text-xs font-medium">发光</span>
        <Slider className="min-w-24 flex-1" min={0} max={2} step={0.1} value={[opts.light ?? 1]} aria-label="发光强度" onValueChange={v => setOpts(o => ({ ...o, light: Array.isArray(v) ? v[0] : v }))} />
        <span className="w-10 text-right text-xs tabular-nums">{Math.round((opts.light ?? 1) * 100)}%</span>
      </div>
      <div className={row('xs', { align: 'center' })} title="特效是按 24×38 像素的小人画的，我们的角色约 64–90 像素高；整数倍放大不会糊">
        <span className="w-8 text-xs font-medium">放大</span>
        {[1, 2, 3, 4].map(k => <Button key={k} size="sm" variant={scale === k ? 'default' : 'outline'} onClick={() => setScale(k)}>×{k}</Button>)}
        <span className="ml-auto text-xs tabular-nums text-muted-foreground">{fx.size[0] * scale}×{fx.size[1] * scale}</span>
      </div>

      <div className={row('xs', { align: 'center', wrap: true })}>
        <EffectFavorite fav={fav} onFav={onFav} />
        {item
          ? <>
              <Button size="sm" disabled={busy || !dirty} onClick={() => adopt(false)}>更新入库</Button>
              <Button size="sm" variant="outline" disabled={busy} onClick={() => adopt(true)}>另存一份</Button>
              <Button size="sm" variant="ghost" onClick={remove}>删除</Button>
            </>
          : <Button size="sm" disabled={busy} onClick={() => adopt(false)}>入库</Button>}
      </div>

      {fx.prompt && (
        <div className={stack('xs')} data-testid="fx-origin">
          <span className="text-xs font-medium">生成要求</span>
          <p className="whitespace-pre-wrap break-words rounded-md bg-muted/50 p-2 text-xs">{fx.prompt}</p>
          <Muted>{fx.base ? `基于 ${fx.base} · ` : ''}Codex gpt-6-luna · 最高推理强度</Muted>
        </div>
      )}

      {!item && (
        <div className={row('xs', { align: 'center', wrap: true })}>
          {fx.custom
            ? <>
                <Button size="sm" variant={editing ? 'secondary' : 'outline'} onClick={onEdit}><CodeIcon data-icon="inline-start" />{editing ? '收起代码' : '编辑代码'}</Button>
                <Button size="sm" variant="outline" onClick={onDerive}><CopyPlusIcon data-icon="inline-start" />基于它新建</Button>
                <Button size="sm" variant="ghost" onClick={removeOwn}>删除</Button>
              </>
            : <>
                <Button size="sm" variant="outline" onClick={onDerive}><CopyPlusIcon data-icon="inline-start" />基于它新建</Button>
                <Muted>官方特效只读；要改就基于它新建一份自制的</Muted>
              </>}
        </div>
      )}
      </div>
      </ScrollHint>
    </div>
  )
}

/** The code of one own effect, in the middle column. It is an ordinary pixelfx effect module; saving checks it loads (a broken one is
 *  refused and the old code stays), and the preview on the right reloads. */
export function CodeEditor({ pid, slug, onClose, onSaved }: { pid: string; slug: string; onClose: () => void; onSaved: () => void }) {
  const src = useQuery({ queryKey: ['fx-src', pid, slug], queryFn: () => api.fxCustomSource(pid, slug), staleTime: 0, gcTime: 0 })
  const [code, setCode] = useState<string | null>(null)
  const [err, setErr] = useState('')
  const [busy, setBusy] = useState(false)
  const text = code ?? src.data?.code ?? ''
  const dirty = code !== null && code !== src.data?.code
  const save = async () => {
    if (!dirty || busy) return
    setBusy(true); setErr('')
    try { await api.fxCustomSave(pid, slug, { code: text }); notify.ok('已保存'); await src.refetch(); setCode(null); onSaved() }
    catch (e) { setErr(e instanceof Error ? e.message : String(e)) } finally { setBusy(false) }
  }
  if (src.isError) return <ErrorState title="代码没读出来" error={src.error} onRetry={() => src.refetch()} retrying={src.isFetching} />
  if (!src.data) return <LoadingState label="正在读取代码…" className="h-40" />
  return (
    <div className={cn(stack('sm'), 'min-h-0 flex-1')}>
      <div className={row('xs', { align: 'center' })}>
        <Muted className="flex-1">{slug}.js · 保存时会先试着运行一遍，跑不通就不覆盖</Muted>
        <Button size="sm" disabled={!dirty || busy} onClick={save}>保存</Button>
        <Button size="sm" variant="ghost" onClick={onClose}>关闭</Button>
      </div>
      <Textarea value={text} spellCheck={false} aria-label="特效代码" data-testid="fx-code"
        className="min-h-0 flex-1 resize-none field-sizing-fixed overflow-auto whitespace-pre font-mono text-xs leading-5"
        onChange={e => { setCode(e.target.value); setErr('') }}
        onKeyDown={e => { if ((e.ctrlKey || e.metaKey) && e.key === 's') { e.preventDefault(); void save() } }} />
      {err && <pre className="max-h-24 overflow-auto whitespace-pre-wrap rounded-md bg-fail/10 p-2 text-xs text-fail" data-testid="fx-code-error">{err}</pre>}
    </div>
  )
}
