import { ScrollHint } from '@/components/scroll-hint'
import { useIsMutating } from '@tanstack/react-query'
import { ArrowLeftIcon, ArrowRightIcon, ListChecksIcon, Maximize2Icon, Minimize2Icon, PauseIcon, PlayIcon } from 'lucide-react'
import { useLayoutEffect, useRef, useState, type KeyboardEvent } from 'react'
import { api, DIR_SHORT, type CharacterDetail, type Cell, type SheetRow } from './api'
import { adoptedView } from './MotionRefs'
import { CandidateTile } from './MotionCandidate'
import { Branch, parentOf, SheetCard, type SheetUi } from './SheetStep'
import { CutTile } from './ViewsStep'
import { useBranching } from '@/components/branching'
import { useConfirm } from '@/components/confirm'
import { ImageZoom } from '@/components/image-zoom'
import { Muted, row, stack } from '@/components/layout'
import { OrderDialog } from '@/components/order-dialog'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { reviewItems, reviewPosition, type ReviewItem } from '@/lib/review-queue'
import { cn } from '@/lib/utils'
import { qk, useCandidates, useSpec, useSpecMutations, useStatus } from './queries'
import { runUndo } from './undo'

type Props = { pid: string; ch: CharacterDetail }

export function CharacterReview({ pid, ch, step }: Props & { step: string }) {
  const [order, setOrder] = useState<string[]>([])
  const live = reviewItems(ch)
  if ((!order.length && !live.length) || ch.playtest_locked) return null
  const begin = () => setOrder([...live].sort((a, b) => Number(b.step === step) - Number(a.step === step)).map(i => i.key))
  return (
    <>
      <Button size="sm" variant="outline" onClick={begin}><ListChecksIcon />连续审核 · {live.length}</Button>
      {order.length > 0 && <ReviewSession pid={pid} ch={ch} order={order} live={live} close={() => setOrder([])} />}
    </>
  )
}

function ReviewSession({ pid, ch, order, live, close }: Props & { order: string[]; live: ReviewItem[]; close: () => void }) {
  const [scope] = useState(() => Symbol('review'))
  const [cursor, setCursor] = useState(order[0])
  const [playing, setPlaying] = useState(true)
  const [large, setLarge] = useState(false)
  const busy = useIsMutating({ mutationKey: qk.review(pid) }) > 0
  const { remaining, index, item } = reviewPosition(order, cursor, live)
  const stage = useRef<HTMLDivElement>(null)
  useLayoutEffect(() => {
    if (!stage.current) return
    if (document.activeElement === document.body) stage.current.focus()
  }, [item?.key])
  const sheet = item?.step === 'sheet' ? ch.sheets.find(s => s.id === item.id) : null
  const animated = item?.step === 'motions' && !item.cell.still
  const move = (delta: number) => {
    const target = remaining[index + delta]
    if (!busy && target) setCursor(target.key)
  }
  const keys = (e: KeyboardEvent<HTMLDivElement>) => {
    const target = e.target as HTMLElement
    if (e.defaultPrevented || e.nativeEvent.isComposing || e.repeat || e.ctrlKey || e.metaKey || e.altKey || e.shiftKey ||
      !e.currentTarget.contains(target) || document.fullscreenElement || target.closest('[role="dialog"]') !== e.currentTarget ||
      target.closest('input,textarea,select,[contenteditable="true"],[role="menu"],[role="slider"],[role="combobox"],[role="listbox"]')) return
    const key = e.key.toLowerCase()
    if (busy || e.currentTarget.hasAttribute('data-nested-dialog-open') || e.currentTarget.querySelector('[aria-haspopup][aria-expanded="true"]')) return
    if (key === 'u') { if (runUndo(scope)) e.preventDefault(); return }
    if (!item) return
    if (key === 'arrowleft') move(-1)
    else if (key === 'arrowright') move(1)
    else if (key === 'f') setLarge(v => !v)
    else if (animated && (key === 'p' || (key === ' ' && !target.closest('button,a')))) setPlaying(v => !v)
    else {
      const action = key === 'a' ? 'approve' : key === 'x' ? 'reject' : key === 'e' ? 'edit' : null
      if (!action) return
      stage.current?.querySelector<HTMLButtonElement>(`[data-review-action="${action}"]`)?.click()
    }
    e.preventDefault()
  }
  return (
    <Dialog open onOpenChange={open => { if (!open && !busy) close() }}>
      <DialogContent onKeyDown={keys} initialFocus={stage} showCloseButton={false}
        className={cn('grid-rows-[auto_minmax(0,1fr)_auto]', large ? 'h-[96vh] sm:max-w-[94vw]' : 'h-[88vh] sm:max-w-2xl')}>
        <DialogHeader className={cn(row('sm', { align: 'center' }), 'flex-row justify-between')}>
          <DialogTitle className="min-w-0 truncate">{ch.family_name} · {ch.variant_name} · 连续审核</DialogTitle>
          <Button variant="ghost" size="sm" disabled={busy} onClick={close}>退出 Esc</Button>
        </DialogHeader>
        <div ref={stage} tabIndex={-1} className="min-h-0 outline-none">
          <ScrollHint key={item?.key} className="h-full">
            {item ? <div className={cn(stack('sm'), 'mx-auto px-1', sheet ? (large ? 'max-w-5xl' : 'max-w-xl') : (large ? 'max-w-[min(70vh,42rem)]' : 'max-w-[min(50vh,28rem)]'))}>
              <div className={cn(row('sm', { align: 'center' }), 'justify-between')} aria-live="polite">
                <span className="text-sm font-medium">{item.cell
                  ? `${item.step === 'views' ? '四面' : ch.clip_labels[item.cell.clip] ?? item.cell.clip} · ${DIR_SHORT[item.cell.direction]}`
                  : '设计稿'}</span>
                <Muted>剩余 {remaining.length} / {order.length}</Muted>
              </div>
              {sheet && <ReviewSheet pid={pid} ch={ch} sheet={sheet} />}
              {item.cell && <ReviewCandidate scope={scope} pid={pid} ch={ch} id={item.id} cell={item.cell} playing={playing} />}
            </div> : <EmptyState title="本轮审核完成" hint={live.length ? '还有新增候选，退出后可开始下一轮。' : '当前角色没有待审候选。'}
              action={<Button disabled={busy} onClick={close}>返回自由浏览</Button>} />}
          </ScrollHint>
        </div>
        <div className={stack('xs')}>
          {item && <div className={cn(row('xs', { align: 'center', wrap: true }), 'justify-center')}>
            <Button variant="outline" size="sm" disabled={busy || index === 0} onClick={() => move(-1)}><ArrowLeftIcon />上一项</Button>
            <span className="px-2 text-xs tabular-nums">{index + 1} / {remaining.length}</span>
            <Button variant="outline" size="sm" disabled={busy || index + 1 === remaining.length} onClick={() => move(1)}>下一项<ArrowRightIcon /></Button>
            {animated && <Button variant="ghost" size="sm" onClick={() => setPlaying(v => !v)}>
              {playing ? <><PauseIcon />暂停 P</> : <><PlayIcon />播放 P</>}
            </Button>}
            <Button variant="ghost" size="sm" onClick={() => setLarge(v => !v)}>
              {large ? <><Minimize2Icon />还原 F</> : <><Maximize2Icon />放大 F</>}
            </Button>
          </div>}
          {item && <Muted className="text-center">← → 切换　A 采用　X 淘汰　E 调整{item.cell && '　U 撤销'}</Muted>}
        </div>
      </DialogContent>
    </Dialog>
  )
}

function ReviewSheet({ pid, ch, sheet }: Props & { sheet: SheetRow }) {
  const [ui, setUi] = useState<SheetUi>({})
  const [zoom, setZoom] = useState(false)
  const [edit, setEdit] = useState(false)
  const patch = (value: SheetUi) => setUi(prev => ({ ...prev, ...value }))
  return (
    <>
      <SheetCard reviewing pid={pid} ch={ch} s={sheet} parent={ch.sheets.find(s => s.id === parentOf(sheet))}
        approved={false} onOpen={() => setZoom(true)} ui={ui} onUiChange={patch} />
      <Button data-review-action="edit" size="sm" variant="outline" aria-expanded={edit} onClick={() => setEdit(v => !v)}>
        {edit ? '收起调整' : '调整设计稿'}
      </Button>
      {edit && <Branch pid={pid} ch={ch} from={sheet} ui={ui} onUiChange={patch} referenceIndices={ui.referenceIndices ?? []} />}
      {zoom && <ImageZoom zoom={{ src: api.sheetImage(pid, sheet.id), title: `设计稿 #${sheet.id}` }} onClose={() => setZoom(false)} />}
    </>
  )
}

function ReviewCandidate({ pid, ch, cell, id, playing, scope }: Props & { scope: symbol; cell: Cell; id: number; playing: boolean }) {
  const query = useCandidates(pid, cell.spec_id, cell.status === 'drawing', true)
  const spec = useSpec(pid, cell.spec_id)
  const { data: status } = useStatus()
  const m = useSpecMutations(pid, cell.spec_id, { reviewScope: scope })
  const [ordering, setOrdering] = useState(false)
  const br = useBranching()
  const ask = useConfirm()
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} retrying={query.isFetching} />
  if (!query.isFetchedAfterMount) return <LoadingState label="正在读取候选…" />
  const cand = query.data?.find(c => c.id === id)
  if (!cand || cand.status !== 'pending' || query.data?.some(c => c.status === 'approved')) {
    return <EmptyState title="候选状态已更新" hint="请返回自由浏览，刷新当前角色的待审队列。" />
  }
  const shared = {
    pid, cand, editing: br.isOpen(id), onToggleEdit: () => br.toggle(id), onCloseEdit: () => br.close(id),
  }
  if (cell.clip === 'view') return <CutTile {...shared} dir={cell.direction} focus={null} settled={false}
    busy={m.drawEdits.isPending} deciding={m.reject.isPending || m.approve.isPending || !!cand.busy}
    onApprove={() => m.approve.mutate(id)}
    onReject={async () => {
      if (await ask({ title: `淘汰${DIR_SHORT[cell.direction]} #${id}？`, description: '只淘汰这一面，同组其他方向保留。', confirmLabel: '淘汰', danger: true })) {
        m.reject.mutate({ cid: id, reasons: [] })
      }
    }}
    onEdit={change => m.drawEdits.mutateAsync({ cid: id, change, n: 2 })} />
  return (
    <>
      <CandidateTile {...shared} m={m} playing={playing} ms={spec.data?.clip_def?.ms ?? 120}
        tags={status?.reject_tags ?? []} refView={adoptedView(ch, cell)} onEdit={() => setOrdering(true)} />
      {ordering && <OrderDialog pid={pid} sid={cell.spec_id} cid={id} onClose={() => setOrdering(false)} />}
    </>
  )
}
