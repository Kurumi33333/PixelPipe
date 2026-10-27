// Review inbox (handbook §21 step ④): every gated candidate across characters, best first.
// Keyboard: A approve · R reject · E frame order · J/K or ←/→ move. Acting advances to the next item.
import { Link } from '@tanstack/react-router'
import { CheckIcon, ChevronLeftIcon, ChevronRightIcon, InboxIcon, ListOrderedIcon, XIcon } from 'lucide-react'
import { OrderDialog } from '@/components/order-dialog'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { useDefaultLayout } from 'react-resizable-panels'
import { useIsMobile } from '@/hooks/use-mobile'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardFooter, CardHeader, CardTitle } from '@/components/ui/card'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Kbd } from '@/components/ui/kbd'
import { ResizableHandle, ResizablePanel, ResizablePanelGroup } from '@/components/ui/resizable'
import { Skeleton } from '@/components/ui/skeleton'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { DIR_SHORT, GATE_LABEL, type ReviewItem, type Verdict } from './api'
import { Choice, GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { runUndo } from './undo'
import { frameH, frameW } from './frameEdit'
import { ScrollArea } from '@/components/ui/scroll-area'
import { PixelPlayer, frameBust, useFramesById } from './pixel'
import { useCharacter, useReview, useSpecMutations, useStatus } from './queries'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'
import { OriginButton } from '@/components/origin-button'

export function ReviewPage({ pid }: { pid: string }) {
  const { data: all } = useReview(pid)
  const [currentId, setCurrentId] = useState<number | null>(null)
  const [who, setWho] = useState('all')
  const [verdicts, setVerdicts] = useState<string[]>([])
  const items = all?.filter(i => (who === 'all' || i.character_id === who) && (!verdicts.length || verdicts.includes(i.report.overall ?? '')))
  const isMobile = useIsMobile()
  // Card / queue split is draggable and remembered between visits.
  const layout = useDefaultLayout({ id: 'pixelpipe.review', storage: localStorage })
  if (!items || !all) return <Skeleton className="h-96 w-full max-w-5xl" />
  if (!all.length) {
    return (
      <Empty className="max-w-3xl border">
        <EmptyHeader>
          <EmptyMedia variant="icon"><InboxIcon /></EmptyMedia>
          <EmptyTitle>收件箱是空的</EmptyTitle>
          <EmptyDescription>在角色页的格子里抽图，生成并通过 Gate 的候选会出现在这里。</EmptyDescription>
        </EmptyHeader>
      </Empty>
    )
  }
  const chars = [...new Map(all.map(i => [i.character_id, i.character_name])).entries()]
  const filters = (
    <div className={row('sm', { align: 'center', wrap: true })} data-testid="review-filters">
      {chars.length > 1 && (
        <Choice className="w-40" ariaLabel="按角色筛选" value={who} onChange={setWho}
          items={[{ value: 'all', label: '全部角色' }, ...chars.map(([id, name]) => ({ value: id, label: name }))]} />
      )}
      <ToggleGroup multiple variant="outline" size="sm" spacing={1} value={verdicts} onValueChange={v => setVerdicts(v as string[])} aria-label="按 Gate 结果筛选">
        {(['pass', 'warn', 'fail'] as const).map(v => <ToggleGroupItem key={v} value={v}>{VERDICT_TEXT[v]}</ToggleGroupItem>)}
      </ToggleGroup>
      {(who !== 'all' || verdicts.length > 0) && <Button size="sm" variant="ghost" onClick={() => { setWho('all'); setVerdicts([]) }}>清除筛选</Button>}
    </div>
  )
  if (!items.length) {
    return (
      <Page width="wide" gap="lg">
        {filters}
        <Empty className="border"><EmptyHeader><EmptyTitle>没有符合筛选的候选</EmptyTitle><EmptyDescription>共有 {all.length} 张待审，放宽筛选条件看看。</EmptyDescription></EmptyHeader></Empty>
      </Page>
    )
  }
  // Keep the position when the list refetches; fall back to the first item once the current one is handled.
  const idx = Math.max(0, items.findIndex(i => i.id === currentId))
  const item = items[idx]
  const go = (d: number) => setCurrentId(items[(idx + d + items.length) % items.length].id)
  // Same cell = same spec: once one is approved the others are spares.
  const siblings = items.filter(i => i.spec_id === item.spec_id && i.id !== item.id)
  // Move on to the next item after this one, skipping ids that are about to disappear.
  const next = (skip: number[] = []) => {
    const rest = items.filter(i => i.id !== item.id && !skip.includes(i.id))
    setCurrentId((rest.find(i => items.indexOf(i) > idx) ?? rest[0])?.id ?? null)
  }

  return (
    <div className={cn(stack('md'), 'h-full min-h-0')}>
      <div className="flex flex-wrap items-end justify-between gap-x-3 gap-y-2">
        <div>
          <PageTitle>审核收件箱</PageTitle>
          <Muted size="sm">{items.length}{items.length !== all.length ? ` / ${all.length}` : ''} 张待审 · 按 Gate 结果排序，最好的在前</Muted>
        </div>
        <div className="order-last w-full">{filters}</div>
        <p className="flex max-w-full flex-wrap items-center gap-x-1.5 gap-y-1 text-xs text-muted-foreground">
          <Kbd>A</Kbd>采用 <Kbd>R</Kbd>淘汰 <Kbd>E</Kbd>帧序 <Kbd>J</Kbd><Kbd>K</Kbd>切换 <Kbd>⇧A</Kbd>采用并淘汰同格其余 <Kbd>U</Kbd>撤销
        </p>
      </div>
      {(() => {
        const card = (
          <AnimatePresence mode="wait" initial={false}>
            <motion.div key={item.id} className="h-full" initial={{ opacity: 0, x: 12 }} animate={{ opacity: 1, x: 0 }} exit={{ opacity: 0, x: -12 }} transition={{ duration: 0.15 }}>
              <ReviewCard pid={pid} item={item} siblings={siblings} pos={idx + 1} total={items.length} onPrev={() => go(-1)} onNext={() => go(1)} onDone={next} />
            </motion.div>
          </AnimatePresence>
        )
        const queue = <QueueList items={items} current={item.id} onPick={setCurrentId} />
        if (isMobile) return <div className={stack('lg')}>{card}{queue}</div>
        return (
          <ResizablePanelGroup orientation="horizontal" defaultLayout={layout.defaultLayout} onLayoutChanged={layout.onLayoutChanged} className="min-h-0 flex-1 gap-0">
            <ResizablePanel id="card" minSize="40%" className="min-h-0 pr-4">{card}</ResizablePanel>
            <ResizableHandle withHandle />
            <ResizablePanel id="queue" defaultSize="26%" minSize={200} maxSize="45%" className="min-h-0 pl-4">{queue}</ResizablePanel>
          </ResizablePanelGroup>
        )
      })()}
    </div>
  )
}

function QueueList({ items, current, onPick }: { items: ReviewItem[]; current: number; onPick: (id: number) => void }) {
  return (
    <Card size="sm" className="h-full min-h-0">
      <CardHeader><CardTitle>队列</CardTitle></CardHeader>
      <CardContent className="min-h-0 flex-1">
       <ScrollArea className="h-full"><div className={stack('xs')}>
        {items.map(i => (
          <button key={i.id} type="button" onClick={() => onPick(i.id)}
            className={cn('flex items-center justify-between rounded-md px-2 py-1.5 text-left text-sm hover:bg-accent', i.id === current && 'bg-accent')}>
            <span className="truncate">{i.character_name} · {i.clip_label} · {DIR_SHORT[i.direction] ?? i.direction}</span>
            {i.report.overall && <VerdictBadge v={i.report.overall}>{VERDICT_TEXT[i.report.overall]}</VerdictBadge>}
          </button>
        ))}
       </div></ScrollArea>
      </CardContent>
    </Card>
  )
}

function ReviewCard({ pid, item, siblings, pos, total, onPrev, onNext, onDone }: {
  pid: string; item: ReviewItem; siblings: ReviewItem[]; pos: number; total: number; onPrev: () => void; onNext: () => void
  onDone: (skip?: number[]) => void
}) {
  const m = useSpecMutations(pid, item.spec_id)
  const { data: ch } = useCharacter(pid, item.character_id)
  const { data: status } = useStatus()
  const r = item.report
  const frames = useFramesById(pid, item.id, r.conversion?.native_sizes.length ?? 0, frameBust(item))
  // Integer zoom that fits the stage, so the card never needs the page to scroll.
  const stageRef = useRef<HTMLDivElement>(null)
  const [stage, setStage] = useState<{ w: number; h: number } | null>(null)
  useEffect(() => {
    const el = stageRef.current
    if (!el) return
    const ro = new ResizeObserver(([e]) => setStage({ w: e.contentRect.width, h: e.contentRect.height }))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  const fw = frames[0] ? frameW(frames[0]) : 64
  const fh = frames[0] ? frameH(frames[0]) : 80
  const zoom = stage ? Math.max(1, Math.min(5, Math.floor(Math.min((stage.h - 8) / fh, (stage.w - 8) / fw)))) : 3
  const [rejecting, setRejecting] = useState(false)
  const [reasons, setReasons] = useState<string[]>([])
  const clipLabel = ch?.clip_labels[item.clip] ?? item.clip
  const busy = m.approve.isPending || m.reject.isPending

  const approve = () => m.approve.mutate(item.id, { onSuccess: () => onDone() })
  // Approve and drop the cell's other pending candidates in one go (no rework hints: nothing was wrong with them).
  const approveClear = () => m.approve.mutate(item.id, {
    onSuccess: async () => {
      await Promise.all(siblings.map(s => m.reject.mutateAsync({ cid: s.id, reasons: [], quiet: true })))
      onDone(siblings.map(s => s.id))
    },
  })
  const reject = () => m.reject.mutate({ cid: item.id, reasons }, { onSuccess: () => { setRejecting(false); setReasons([]); onDone() } })
  const [ordering, setOrdering] = useState(false)
  const editOrder = () => setOrdering(true)

  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      const t = e.target as HTMLElement
      if (e.ctrlKey || e.metaKey || e.altKey || t.closest('input, textarea, [role=dialog]')) return
      const k = e.key.toLowerCase()
      if (rejecting) { if (k === 'escape') setRejecting(false); return }
      if (busy) return
      if (k === 'a') (e.shiftKey && siblings.length ? approveClear : approve)()
      else if (k === 'r') setRejecting(true)
      else if (k === 'u') { if (!runUndo()) return }
      else if (k === 'e') editOrder()
      else if (k === 'j' || k === 'arrowright') onNext()
      else if (k === 'k' || k === 'arrowleft') onPrev()
      else return
      e.preventDefault()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  return (
    <Card data-testid="review-card" className="h-full min-h-0">
      <CardHeader>
        <CardTitle className={row('sm', { align: 'center' })}>
          <Link to="/p/$pid/c/$cid" params={{ pid, cid: item.character_id }} className="hover:underline">{item.character_name}</Link>
          <span className="text-muted-foreground">·</span>{clipLabel} · {DIR_SHORT[item.direction] ?? item.direction}
        </CardTitle>
        <CardDescription>候选 #{item.id} · 第 {pos} / {total} 张</CardDescription>
        <CardAction className={row('xs', { align: 'center' })}>
          {r.overall && <VerdictBadge v={r.overall}>{VERDICT_TEXT[r.overall]}</VerdictBadge>}
          <Button size="icon-sm" variant="ghost" aria-label="上一张" onClick={onPrev}><ChevronLeftIcon /></Button>
          <Button size="icon-sm" variant="ghost" aria-label="下一张" onClick={onNext}><ChevronRightIcon /></Button>
        </CardAction>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1')}>
        <div ref={stageRef} className="grid min-h-[220px] flex-1 place-items-center overflow-hidden rounded-lg bg-stage py-3">
          {frames.length ? <PixelPlayer frames={frames} order={item.play_order} ms={120} durations={item.play_ms} zoom={zoom} /> : <span className="text-white/50">…</span>}
        </div>
        {r.gates && (
          <div className={row('xs', { wrap: true })}>
            {Object.entries(r.gates).map(([k, g]) => (
              <VerdictBadge key={k} v={g.verdict as Verdict} detail={JSON.stringify(g, null, 1)}>{GATE_LABEL[k] ?? k}</VerdictBadge>
            ))}
          </div>
        )}
        <GateIssues report={r} className="text-xs" />
        {r.order && (
          <Muted>
            步长 均 {r.order.mean_step} / 最大 {r.order.max_step} · 左右平衡 {r.order.cycle.amp_balance}
            {r.conversion && <> · 帧格 {r.conversion.cell.join('×')}</>}
          </Muted>
        )}
        <AnimatePresence initial={false}>
          {rejecting && (
            <motion.div initial={{ height: 0, opacity: 0 }} animate={{ height: 'auto', opacity: 1 }} exit={{ height: 0, opacity: 0 }}
              className={cn(stack('sm'), 'overflow-hidden')}>
              <p className="text-sm">淘汰原因（会作为修正提示带进这一格的下一轮抽卡）：</p>
              <ToggleGroup multiple variant="outline" size="sm" spacing={1} value={reasons} onValueChange={v => setReasons(v as string[])}
                className="flex-wrap" aria-label="淘汰原因">
                {(status?.reject_tags ?? []).map(t => <ToggleGroupItem key={t} value={t}>{t}</ToggleGroupItem>)}
              </ToggleGroup>
              <div className={row('xs')}>
                <Button size="sm" variant="destructive" onClick={reject} disabled={busy}>确认淘汰</Button>
                <Button size="sm" variant="ghost" onClick={() => setRejecting(false)}>取消 <Kbd>Esc</Kbd></Button>
              </div>
            </motion.div>
          )}
        </AnimatePresence>
      </CardContent>
      {!rejecting && (
        <CardFooter className={row('sm', { wrap: true })}>
          <Button onClick={approve} disabled={busy}><CheckIcon data-icon="inline-start" />采用 <Kbd>A</Kbd></Button>
          {siblings.length > 0 && (
            <Button variant="secondary" onClick={approveClear} disabled={busy}>
              <CheckIcon data-icon="inline-start" />采用并淘汰同格其余 {siblings.length} 张 <Kbd>⇧A</Kbd>
            </Button>
          )}
          <Button variant="secondary" onClick={editOrder}><ListOrderedIcon data-icon="inline-start" />帧序 <Kbd>E</Kbd></Button>
          <Button variant="ghost" className="text-fail" onClick={() => setRejecting(true)}><XIcon data-icon="inline-start" />淘汰 <Kbd>R</Kbd></Button>
          <OriginButton origin={item.origin} title={`候选 #${item.id}`} />
        </CardFooter>
      )}
      {ordering && <OrderDialog pid={pid} sid={item.spec_id} cid={item.id} onClose={() => setOrdering(false)} />}
    </Card>
  )
}
