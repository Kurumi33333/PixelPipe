// The effect canvas (handbook §492), the design-sheet step's family tree for effects (SheetStep, §357–§363): the focused effect is big and
// playing, what it descends from is small on its left, what was made from it opens on its right, joined by curves. "在这张上继续" opens the
// dashed branch panel right under a tile: write what to change (or nothing, to draw it again) and N new candidates grow out of it.
// Pictures are the page; their actions sit on the tile's corners. An official effect is the read-only root a family can grow from.
import { CheckIcon, GitBranchIcon, InfoIcon, RotateCcwIcon, SquareArrowOutUpRightIcon, XIcon } from 'lucide-react'
import { useEffect, useState } from 'react'
import { Branchable, MoreNode, useBranching } from '@/components/branching'
import { BranchPanel, EditField } from '@/components/edit-change'
import { useFlip } from '@/components/flip'
import { Muted, row, stack } from '@/components/layout'
import { Links } from '@/components/links'
import { Press } from '@/components/press'
import { CHIP, Pop, Ring } from '@/components/tile'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import type { FxEffect, FxJob, FxStatus } from './api'
import { CATEGORY_ZH, EffectPreview } from './EffectsParts'

const MODEL = 'Codex gpt-6-luna · 最高推理强度'

/** A generation in flight (or one that failed) as a dashed placeholder where its tile will grow. */
export function JobCard({ job, onRetry, onDismiss, className }: { job: FxJob; onRetry: () => void; onDismiss: () => void; className?: string }) {
  const [now, setNow] = useState(() => Date.now() / 1000)
  const running = job.status === 'running'
  useEffect(() => {
    if (!running) return
    const t = setInterval(() => setNow(Date.now() / 1000), 1000)
    return () => clearInterval(t)
  }, [running])
  const sec = Math.max(0, Math.round(now - job.started))
  return (
    <div className={cn(stack('xs'), 'min-w-0')} data-testid="fx-job" data-to={job.base ?? undefined}>
      <div className={cn(stack('xs', 'center'), 'aspect-[4/3] w-full justify-center rounded-lg border-2 border-dashed border-foreground/40 bg-stage p-3 text-center text-xs text-white/70', className)}>
        {running
          ? <><Spinner className="size-5" /><span>{job.stage}</span><span className="tabular-nums">{Math.floor(sec / 60)}:{String(sec % 60).padStart(2, '0')}</span></>
          : <><span className="text-fail">没生成出来</span><span className="line-clamp-3" title={job.error ?? ''}>{job.error}</span>
              <span className={row('xs')}>
                <Button size="sm" variant="outline" onClick={onRetry}><RotateCcwIcon data-icon="inline-start" />重试</Button>
                <Button size="icon-sm" variant="ghost" aria-label="清除" title="清除" onClick={onDismiss}><XIcon /></Button>
              </span></>}
      </div>
      <Muted size="sm" className="truncate" title={job.request}>{job.request}</Muted>
    </div>
  )
}

/** Where an effect came from: the request it was drawn for, what it grew out of, and who drew it. */
export function FxOrigin({ fx }: { fx: FxEffect }) {
  const [open, setOpen] = useState(false)
  if (!fx.custom) return null
  return (
    <>
      <Button size="icon-sm" variant="ghost" aria-label={`来历 ${fx.name}`} title="生成要求与来源" onClick={() => setOpen(true)}><InfoIcon /></Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="max-w-2xl sm:max-w-2xl">
          <DialogHeader><DialogTitle>{fx.name} · 生成要求与来源</DialogTitle></DialogHeader>
          <div className={stack('md')} data-testid="fx-origin">
            <div className={row('sm', { align: 'center', wrap: true })}>
              <Badge variant="outline">{MODEL}</Badge>
              <Badge variant="outline">{CATEGORY_ZH[fx.category] ?? fx.category}</Badge>
              {fx.at ? <Badge variant="outline">{new Date(fx.at * 1000).toLocaleString()}</Badge> : null}
            </div>
            {fx.base && <Muted size="sm">基于 {fx.base}{fx.change ? '，改动如下' : ''}</Muted>}
            <div className={stack('xs')}>
              <span className="text-xs font-medium">{fx.change ? '这一版的改动' : '生成要求'}</span>
              <p className="whitespace-pre-wrap break-words rounded-md bg-muted/50 p-2 text-sm">{fx.prompt ?? '（没有记录：这是手工新建的）'}</p>
            </div>
          </div>
        </DialogContent>
      </Dialog>
    </>
  )
}

interface TileProps {
  fx: FxEffect; rev: number; to?: string; branching: boolean; className?: string
  onOpen: () => void; onDetail: () => void; onStatus?: (s: FxStatus) => void; onBranch?: () => void
  variants?: number; onFocus?: () => void; small?: boolean; current?: boolean
}

/** One effect with its actions on the corners: name + origin, detail, discard, continue from it, adopt. */
function FxTile({ fx, rev, to, branching, className, onOpen, onDetail, onStatus, onBranch, variants = 0, onFocus, small, current = true }: TileProps) {
  const adopted = fx.status === 'adopted'
  return (
    <div className="relative" data-testid="fx-node" data-fx={fx.id} data-status={fx.status ?? 'official'}>
      {variants > 0 && onFocus && <MoreNode count={variants} onClick={onFocus} className="absolute left-full top-1/2 z-10 ml-1 -translate-y-1/2" />}
      <div data-flip={fx.id} data-from={fx.id} data-to={to}
        className={cn('relative overflow-hidden rounded-lg bg-stage', small ? 'aspect-[4/3]' : 'aspect-[4/3]', !current && 'opacity-70 hover:opacity-100', className)}>
        <Press className="absolute inset-0 cursor-pointer" aria-label={`${fx.name}`} onClick={onOpen}>
          <EffectPreview fx={fx} rev={rev} small={small} eager />
        </Press>
        {(branching || adopted) && <Ring className={branching ? 'ring-white' : 'ring-pass'} />}
        {!small && (
          <>
            <div className={cn(CHIP, 'left-2 top-2 max-w-[70%]')}>
              <span className="truncate px-1.5 text-xs" title={fx.name}>{fx.name}</span>
              <FxOrigin fx={fx} />
            </div>
            <div className={cn(CHIP, 'right-2 top-2')}>
              <Button size="icon-sm" variant="ghost" aria-label={`打开 ${fx.name} 的详情`} title="详情：配色、种子、代码、入库" onClick={onDetail}><SquareArrowOutUpRightIcon /></Button>
              {fx.custom && onStatus && <Button size="icon-sm" variant="ghost" aria-label={`淘汰 ${fx.name}`} title="淘汰这个" onClick={() => onStatus('rejected')}><XIcon /></Button>}
            </div>
            {onBranch && !variants && (
              <div className={cn(CHIP, 'bottom-2 left-2', branching && 'bg-white [&_button]:text-black [&_button:hover]:bg-black/10')}>
                <Button size="sm" variant="ghost" aria-pressed={branching} onClick={onBranch} aria-label={`在 ${fx.name} 上继续`}>
                  {branching ? <CheckIcon data-icon="inline-start" /> : <GitBranchIcon data-icon="inline-start" />}{branching ? '正在这个上继续' : '在这个上继续'}
                </Button>
              </div>
            )}
            {fx.custom && onStatus && (
              <div className={cn(CHIP, 'bottom-2 right-2')}>
                {adopted
                  ? <span className={cn(row('xs', { align: 'center' }), 'px-2 text-xs text-pass')}><CheckIcon className="size-3.5" />已采用</span>
                  : <Button size="sm" variant="ghost" onClick={() => onStatus('adopted')}><CheckIcon data-icon="inline-start" />采用</Button>}
              </div>
            )}
          </>
        )}
      </div>
    </div>
  )
}

export function EffectsCanvas({ focus, all, jobs, revs, onFocus, onDetail, onStatus, onGenerate, onRetry, onDismiss }: {
  focus: FxEffect; all: FxEffect[]; jobs: FxJob[]; revs: Record<string, number>
  onFocus: (id: string) => void; onDetail: (id: string) => void; onStatus: (fx: FxEffect, s: FxStatus) => void
  onGenerate: (text: string, base?: string, n?: number) => Promise<boolean>; onRetry: (j: FxJob) => void; onDismiss: (id: string) => void
}) {
  const byId = new Map(all.map(e => [e.id, e]))
  const parentOf = (e: FxEffect) => (e.custom && e.base ? byId.get(e.base) : undefined)
  const kidsOf = (id: string) => all.filter(x => x.custom && x.base === id && x.status !== 'rejected')
    .sort((a, b) => (a.at ?? 0) - (b.at ?? 0))
  const br = useBranching()
  useFlip(focus.id)
  const chain: FxEffect[] = []   // what the focus descends from, oldest first
  for (let p = parentOf(focus); p && chain.length < 6; p = parentOf(p)) chain.unshift(p)
  const kids = kidsOf(focus.id)
  const waiting = jobs.filter(j => j.base === focus.id)
  const near = chain.slice(-2)   // the nearest two ancestors stay as small pictures; older ones are one click away through them
  const rev = (e: FxEffect) => revs[e.id] ?? 0

  const branch = (e: FxEffect, attached: boolean) => (
    <BranchPanel title={`在「${e.name}」上继续`} attached={attached} onClose={() => br.close()} data-testid="fx-branch">
      <EditField placeholder={e.custom ? '想改哪一处？如：更密一点、偏蓝、再快一些' : '想要什么样的？以它为底，如：改成冰蓝色的'} label="抽 ×2"
        onSubmit={change => { void onGenerate(change, e.id, 2); br.close() }} />
      {e.custom && e.prompt && (
        <Button size="sm" variant="outline" title="不改任何东西，按原来的要求再抽 2 个" onClick={() => { void onGenerate(e.prompt!, e.base ?? undefined, 2); br.close() }}>不改，重抽 ×2</Button>
      )}
    </BranchPanel>
  )
  const tile = (e: FxEffect, opts: Partial<TileProps> = {}) => (
    <FxTile fx={e} rev={rev(e)} to={parentOf(e)?.id} branching={br.openId === e.id} onOpen={() => { if (e.id !== focus.id) onFocus(e.id) }} onDetail={() => onDetail(e.id)}
      onStatus={s => onStatus(e, s)} onBranch={() => br.toggle(e.id)} variants={kidsOf(e.id).length} onFocus={() => onFocus(e.id)} {...opts} />
  )
  const hasKids = kids.length > 0 || waiting.length > 0

  return (
    <Links className="flex w-full items-start gap-x-8" data-testid="fx-family" data-flip-root>
      {near.map((a, i) => (
        <div key={a.id} className={cn(stack('sm'), 'sticky top-0 shrink-0', i === near.length - 1 ? 'w-32' : 'w-20')}>
          <FxTile fx={a} rev={rev(a)} to={parentOf(a)?.id} branching={false} small current={false} onOpen={() => onFocus(a.id)} onDetail={() => onFocus(a.id)} />
        </div>
      ))}
      {hasKids
        ? (
          <>
            <div className={cn(stack('sm'), 'sticky top-0 w-60 shrink-0')} data-testid="fx-focus">
              {tile(focus, { variants: 0 })}
              {br.openId === focus.id && <Pop key="focus-branch">{branch(focus, true)}</Pop>}
            </div>
            <div className="grid min-w-[14rem] flex-1 grid-cols-[repeat(auto-fill,minmax(min(100%,14rem),1fr))] gap-6" aria-label="出自它的">
              {kids.map(k => (
                <Branchable key={k.id} className={stack('sm')} open={br.openId === k.id} panel={branch(k, true)}>
                  {tile(k, { to: focus.id })}
                </Branchable>
              ))}
              {waiting.map(j => <JobCard key={j.id} job={j} onRetry={() => onRetry(j)} onDismiss={() => onDismiss(j.id)} />)}
            </div>
          </>
        )
        : (
          <div className={cn(stack('sm'), 'min-w-[16rem] max-w-xl flex-1 basis-80')} data-testid="fx-focus">
            {tile(focus, { variants: 0 })}
            {br.openId === focus.id ? <Pop key="focus-branch">{branch(focus, true)}</Pop> : <Pop key="focus-hint">{branch(focus, false)}</Pop>}
          </div>
        )}
    </Links>
  )
}
