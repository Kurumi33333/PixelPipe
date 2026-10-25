// Character page: the closed loop of handbook §21/§23 — ① character design (bible + design sheet) ② fill the
// matrix ③ review ④ export — plus the asset matrix (clip rows x direction columns).
import { Link } from '@tanstack/react-router'
import { CheckIcon, DicesIcon, InboxIcon, SparklesIcon, UploadIcon } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useMemo, useState } from 'react'
import { useDefaultLayout } from 'react-resizable-panels'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { ResizableHandle, ResizablePanel, ResizablePanelGroup } from '@/components/ui/resizable'
import { useIsMobile } from '@/hooks/use-mobile'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'
import { CELL_LABEL, DIR_SHORT, type Cell, type CellStatus, type CharacterDetail } from './api'
import { PixelPlayer, useFramesById } from './pixel'
import { useCharacter, useCharacterMutations } from './queries'
import { Muted, PageTitle, row, stack } from '@/components/layout'

const DIR_ORDER = ['s', 'n', 'e', 'w']

export function CharacterPage({ pid, cid }: { pid: string; cid: string }) {
  const { data: ch } = useCharacter(pid, cid)
  const isMobile = useIsMobile()
  const layout = useDefaultLayout({ id: 'pixelpipe.character', storage: localStorage })
  if (!ch) return <Skeleton className="h-96 w-full max-w-5xl" />

  const { approved, total, review, drawing } = ch.progress
  // Characters that already have approved clips (made before design sheets existed) are past the design step.
  const designed = !!ch.sheet_id || approved > 0
  // order of work: design sheet → four views (redrawn from the sheet) → motions (from the view of their direction) → review → export
  const views = ch.cells.filter(c => c.clip === 'view')
  const viewsDone = views.every(c => c.status === 'approved')
  const step = !designed ? 1 : !viewsDone ? 2 : approved < total ? (review ? 4 : 3) : 5

  return (
    <div className={cn(stack('lg'), 'h-full min-h-0')}>
      <div className={stack('md')}>
        <PageTitle className={row('sm', { align: 'center' })}>
          {ch.name}
          {ch.template_label && <Badge variant="secondary">{ch.template_label}</Badge>}
        </PageTitle>
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2">
          <Steps step={step} />
          <div className={cn(row('sm', { align: 'center' }), 'text-sm text-muted-foreground')}>
            <div className="h-1.5 w-32 overflow-hidden rounded-full bg-muted" role="progressbar" aria-label="资产完成度"
              aria-valuemin={0} aria-valuemax={total} aria-valuenow={approved}>
              <div className="h-full rounded-full bg-pass transition-[width]" style={{ width: `${total ? (approved / total) * 100 : 0}%` }} />
            </div>
            <span className="tabular-nums">已采用 {approved}/{total}</span>
            {review > 0 && <span className="text-warn">待审 {review}</span>}
            {drawing > 0 && <span className="text-primary">生成中 {drawing}</span>}
          </div>
        </div>
      </div>

      {isMobile
        ? <div className={stack('lg')}><Matrix pid={pid} ch={ch} /><SetupTabs pid={pid} ch={ch} step={step} /></div>
        : (
          <ResizablePanelGroup orientation="horizontal" defaultLayout={layout.defaultLayout} onLayoutChanged={layout.onLayoutChanged} className="min-h-0 flex-1 gap-0">
            <ResizablePanel id="matrix" minSize="35%" className="flex min-h-0 pr-4"><Matrix pid={pid} ch={ch} /></ResizablePanel>
            <ResizableHandle withHandle />
            <ResizablePanel id="setup" defaultSize="30%" minSize={300} maxSize="50%" className="min-h-0 pl-4"><SetupTabs pid={pid} ch={ch} step={step} /></ResizablePanel>
          </ResizablePanelGroup>
        )}
    </div>
  )
}

type SetupTab = 'bible' | 'fill'

// The three setup cards share one fixed-size slot, so switching never changes the layout. The tab follows the
// current step automatically; the others stay mounted so unsaved typing in 设定 survives a switch.
function SetupTabs({ pid, ch, step }: { pid: string; ch: CharacterDetail; step: number }) {
  const forStep: SetupTab = step === 1 ? 'bible' : 'fill'
  const [tab, setTab] = useState<SetupTab>(forStep)
  useEffect(() => setTab(forStep), [forStep])
  const done = (t: SetupTab) => (t === 'bible' ? !!ch.sheet_id : step === 5)
  const items: [SetupTab, string][] = [['bible', '文字设定'], ['fill', '填满']]
  return (
    <Tabs value={tab} onValueChange={v => setTab(v as SetupTab)} className="h-full min-h-0">
      <TabsList className="w-full shrink-0">
        {items.map(([t, label]) => (
          <TabsTrigger key={t} value={t}>{label}{done(t) && <CheckIcon className="text-pass" />}</TabsTrigger>
        ))}
      </TabsList>
      <TabsContent value="bible" keepMounted className="flex min-h-0 flex-1 flex-col [&[hidden]]:hidden"><BibleCard pid={pid} ch={ch} /></TabsContent>
      <TabsContent value="fill" keepMounted className="flex min-h-0 flex-1 flex-col [&[hidden]]:hidden"><FillCard pid={pid} ch={ch} /></TabsContent>
    </Tabs>
  )
}

const STEPS = ['设计稿', '四面', '动作', '审核', '导出']

function Steps({ step }: { step: number }) {
  return (
    <ol className={cn(row('sm', { align: 'center', wrap: true }), 'text-sm')} aria-label="流程">
      {STEPS.map((s, i) => {
        const n = i + 1
        const state = n < step ? 'done' : n === step ? 'now' : 'todo'
        return (
          <li key={s} className={row('sm', { align: 'center' })} aria-current={state === 'now' ? 'step' : undefined}>
            <span className={cn('flex size-6 items-center justify-center rounded-full border text-xs',
              state === 'done' && 'border-pass bg-pass text-background', state === 'now' && 'border-primary bg-primary text-primary-foreground',
              state === 'todo' && 'text-muted-foreground')}>
              {state === 'done' ? <CheckIcon className="size-3.5" /> : n}
            </span>
            <span className={cn(state === 'todo' && 'text-muted-foreground', state === 'now' && 'font-medium')}>{s}</span>
            {n < STEPS.length && <span className="mx-1 h-px w-6 bg-border" />}
          </li>
        )
      })}
    </ol>
  )
}

// --- ① design: bible ------------------------------------------------------------------------------------
function BibleCard({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle title="设计稿和动画的提示词默认就是资产在世界观里的原文；正向 / 负向提示词只是额外的提示。">文字设定</CardTitle>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')}>
        <SheetPrompts pid={pid} ch={ch} />
      </CardContent>
    </Card>
  )
}

// The design-sheet prompt: the asset's own text from the world is the preset; a positive / negative prompt can replace / extend it.
function SheetPrompts({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [n, setN] = useState(2)
  const [pos, setPos] = useState(ch.bible.sheet_prompt ?? '')
  const [neg, setNeg] = useState(ch.bible.sheet_negative ?? '')
  const save = () => {
    if (pos.trim() !== (ch.bible.sheet_prompt ?? '') || neg.trim() !== (ch.bible.sheet_negative ?? ''))
      m.updateBible.mutate({ fields: { sheet_prompt: pos.trim(), sheet_negative: neg.trim() }, confirm: false })
  }
  const origin = ch.roster_source?.source || ch.bible.idea
  return (
    <div className={stack('sm')}>
      {origin && (
        <div className={stack('xs')}>
          <FieldLabel>资产原文（预置提示词）</FieldLabel>
          <p className="whitespace-pre-wrap rounded-md bg-muted px-2 py-1.5 text-xs text-muted-foreground">{origin}</p>
        </div>
      )}
      <Field>
        <FieldLabel htmlFor="sheet-pos">正向提示词</FieldLabel>
        <Textarea id="sheet-pos" rows={3} value={pos} onChange={e => setPos(e.target.value)} onBlur={save} placeholder="留空就用上面的资产原文；填了就替换它" />
      </Field>
      <Field>
        <FieldLabel htmlFor="sheet-neg">负向提示词</FieldLabel>
        <Input id="sheet-neg" value={neg} onChange={e => setNeg(e.target.value)} onBlur={save} placeholder="可留空" />
      </Field>
      <div className={row('sm', { align: 'end', wrap: true })}>
        <Field className="w-20">
          <FieldLabel htmlFor="sheet-n">抽几张</FieldLabel>
          <Input id="sheet-n" type="number" min={1} max={8} value={n} onChange={e => setN(Math.max(1, Math.min(8, +e.target.value || 1)))} />
        </Field>
        <Button onClick={() => m.drawSheets.mutate(n)} disabled={m.drawSheets.isPending}>
          <DicesIcon data-icon="inline-start" />抽设计稿（{n} 张）
        </Button>
      </div>
      <Muted size="sm">抽出来的设计稿在「资产设定集」总览里选定稿。</Muted>
    </div>
  )
}

// --- ② fill --------------------------------------------------------------------------------------
function FillCard({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [perCell, setPerCell] = useState(ch.draws_per_cell)
  // same rule as the server (Workbench.cell_ready): views need the approved sheet, motions need the approved view of their direction
  const hasViews = ch.cells.some(c => c.clip === 'view')
  const viewOk = (d: string) => ch.cells.some(c => c.clip === 'view' && c.direction === d && c.status === 'approved')
  const ready = (c: CharacterDetail['cells'][number]) => c.clip === 'view' ? !!ch.sheet_id : !hasViews || viewOk(c.direction)
  const open = ch.cells.filter(c => (c.status === 'empty' || c.status === 'rework') && ready(c)).length
  const waiting = ch.cells.filter(c => (c.status === 'empty' || c.status === 'rework') && !ready(c)).length
  const draws = open * perCell
  const complete = ch.progress.approved === ch.progress.total && ch.progress.total > 0
  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle>一键填满</CardTitle>
        <CardDescription>先画四面（从定稿的设计稿重绘），四面采用后，各方向的动作以对应的那一面为参考。Gate 自动筛掉不合格的，结果进入审核收件箱。已采用、待审或生成中的格子会跳过。</CardDescription>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')}>
        {complete && <p className={cn(row('xs', { align: 'center' }), 'text-sm text-pass')}><CheckIcon className="size-4" />所有格子都已采用，可以导出。</p>}
        {!complete && open === 0 && <Muted size="sm">{waiting > 0
          ? (!ch.sheet_id ? '先在「资产设定集」里选定设计稿，四面才能画。' : `还有 ${waiting} 格在等对应方向的那一面被采用（先去审核四面）。`)
          : '没有需要抽卡的格子：剩下的在待审或生成中。'}</Muted>}
        {open > 0 && <>
        <div className={row('sm', { align: 'end' })}>
          <Field className="w-24">
            <FieldLabel htmlFor="per-cell">每格抽</FieldLabel>
            <Input id="per-cell" type="number" min={1} max={8} value={perCell} onChange={e => setPerCell(Math.max(1, Math.min(8, +e.target.value || 1)))} />
          </Field>
          <Button onClick={() => m.fill.mutate({ per_cell: perCell })} disabled={!open || m.fill.isPending}>
            <SparklesIcon data-icon="inline-start" />填满 {open} 格（{draws} 张）
          </Button>
        </div>
        <Muted>
          预计约 {draws} 分钟、约 {Math.max(1, Math.round(draws / 20))}% 周额度（按每 1% 约 20 张估算）。
          {waiting > 0 && ` 另有 ${waiting} 格要等四面采用后才能画。`}
        </Muted>
        </>}
        {ch.progress.review > 0 && (
          <Button variant="secondary" render={<Link to="/p/$pid/review" params={{ pid }} />} nativeButton={false}>
            <InboxIcon data-icon="inline-start" />去审核（{ch.progress.review} 张）
          </Button>
        )}
        {complete && (
          <Button render={<Link to="/p/$pid/export" params={{ pid }} />} nativeButton={false}>
            <UploadIcon data-icon="inline-start" />导出到 Unity
          </Button>
        )}
      </CardContent>
    </Card>
  )
}

// --- matrix ----------------------------------------------------------------------------------------
const STATUS_CLS: Record<CellStatus, string> = {
  empty: 'text-muted-foreground',
  drawing: 'bg-primary/10 text-primary',
  review: 'bg-warn/15 text-warn',
  rework: 'bg-fail/15 text-fail',
  approved: 'bg-pass/15 text-pass',
}

function Matrix({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const clips = useMemo(() => [...new Set(ch.cells.map(c => c.clip))], [ch.cells])
  const dirs = useMemo(() => DIR_ORDER.filter(d => ch.cells.some(c => c.direction === d)), [ch.cells])
  return (
    <Card className="h-fit max-h-full min-h-0 w-full self-start">
      <CardHeader>
        <CardTitle>资产矩阵</CardTitle>
        <CardDescription>行是动作，列是方向。点格子查看候选和帧序。</CardDescription>
      </CardHeader>
      <CardContent className="min-h-0 overflow-auto">
        <table className="border-separate border-spacing-2" data-testid="asset-matrix">
          <thead>
            <tr>
              <th className="w-20" />
              {dirs.map(d => <th key={d} className="w-[112px] text-xs font-normal text-muted-foreground">{DIR_SHORT[d]}</th>)}
            </tr>
          </thead>
          <tbody>
            {clips.map(clip => (
              <tr key={clip}>
                <th className="text-left text-sm font-normal">{ch.clip_labels[clip] ?? clip}</th>
                {dirs.map(d => {
                  const cell = ch.cells.find(c => c.clip === clip && c.direction === d)
                  return <td key={d} className="align-top">{cell ? <MatrixCell pid={pid} cell={cell} label={`${ch.clip_labels[clip] ?? clip} · ${DIR_SHORT[d]}`} /> : null}</td>
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </CardContent>
    </Card>
  )
}

function MatrixCell({ pid, cell, label }: { pid: string; cell: Cell; label: string }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0)
  return (
    <motion.div layout>
      <Link to="/p/$pid/spec/$sid" params={{ pid, sid: String(cell.spec_id) }} aria-label={`${label}：${CELL_LABEL[cell.status]}`}
        data-testid="matrix-cell" data-status={cell.status}
        className={cn(stack('xs', 'center'), 'w-[104px] rounded-lg border p-1.5 transition-colors hover:bg-accent', cell.status === 'approved' && 'border-pass/60')}>
        <div className="relative grid h-[100px] w-full place-items-center overflow-hidden rounded-md bg-stage">
          {/* big creatures (128-256 px frames) shrink to fit instead of spilling out of the cell */}
          {sc?.play_order && frames.length
            ? <PixelPlayer frames={frames} order={sc.play_order} ms={140} zoom={1} className="max-h-full max-w-full" />
            : cell.status === 'drawing' ? <Spinner className="text-white/70" /> : <span className="text-[11px] text-white/40">—</span>}
          {cell.is_anchor && (
            <span className="absolute left-1 top-1 rounded bg-primary/90 px-1 text-[10px] leading-4 text-primary-foreground" title="锚点：其他片段以它为准保持同一人">锚点</span>
          )}
        </div>
        <span className={cn(row('xs', { align: 'center' }), 'w-full justify-center rounded px-1 py-0.5 text-[11px]', STATUS_CLS[cell.status])}>
          {CELL_LABEL[cell.status]}
          {cell.status === 'review' && ` ${cell.to_review}`}
          {cell.status === 'drawing' && cell.pending_draws ? ` ${cell.pending_draws}` : ''}
        </span>
      </Link>
    </motion.div>
  )
}
