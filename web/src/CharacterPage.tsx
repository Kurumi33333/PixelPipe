// Character page (handbook §59.20): one workbench, no second-level page. The step bar picks what the left side shows — ① the
// design-sheet draws ② the four views ③-⑤ the motion matrix — and a clicked cell becomes active: its draws, candidates and the
// adopt button live in the right column's 候选 tab.
import { Link } from '@tanstack/react-router'
import { CheckIcon, DicesIcon, InboxIcon, SparklesIcon, UploadIcon, XIcon } from 'lucide-react'
import { motion } from 'motion/react'
import { useMemo, useState } from 'react'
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
import { api, CELL_LABEL, DIR_SHORT, type Cell, type CellStatus, type CharacterDetail } from './api'
import { CellCandidates } from './CellCandidates'
import { PixelPlayer, useFramesById } from './pixel'
import { useCharacter, useCharacterMutations } from './queries'
import { Muted, PageTitle, row, stack } from '@/components/layout'

const DIR_ORDER = ['s', 'n', 'e', 'w']

type StepKey = 'sheet' | 'views' | 'motions' | 'review' | 'export'
const STEP_LABEL: Record<StepKey, string> = { sheet: '设计稿', views: '四面', motions: '动作', review: '审核', export: '导出' }

export function CharacterPage({ pid, cid }: { pid: string; cid: string }) {
  const { data: ch } = useCharacter(pid, cid)
  const isMobile = useIsMobile()
  const layout = useDefaultLayout({ id: 'pixelpipe.character', storage: localStorage })
  const [shown, setShown] = useState<StepKey | null>(null)   // null: follow the character's current step
  const [active, setActive] = useState<number | null>(null)
  const [tab, setTab] = useState<SetupTab | null>(null)
  if (!ch) return <Skeleton className="h-96 w-full max-w-5xl" />

  const { approved, total, review, drawing } = ch.progress
  // Characters that already have approved clips (made before design sheets existed) are past the design step.
  const designed = !!ch.sheet_id || approved > 0
  // order of work: design sheet → four views (one draw, cut apart) → motions (from the view of their direction) → review → export
  const views = ch.cells.filter(c => c.clip === 'view')
  const motions = ch.cells.filter(c => c.clip !== 'view')
  const steps: StepKey[] = views.length ? ['sheet', 'views', 'motions', 'review', 'export'] : ['sheet', 'motions', 'review', 'export']
  const now: StepKey = !designed ? 'sheet' : !views.every(c => c.status === 'approved') ? 'views' : approved < total ? (review ? 'review' : 'motions') : 'export'
  const step = shown ?? now
  const activeCell = ch.cells.find(c => c.spec_id === active) ?? null
  const pick = (c: Cell) => { setActive(c.spec_id); setTab('cands') }
  const go = (k: StepKey) => { setShown(k === now ? null : k); setActive(null); setTab(null) }

  const left = step === 'sheet'
    ? <SheetGallery pid={pid} ch={ch} />
    : step === 'views'
      ? <Matrix pid={pid} ch={ch} cells={views} active={active} onPick={pick} title="四面"
          description="从定稿的设计稿一次抽出四面，自动裁切填进这四格；之后各方向的动作以对应的那一面为参考。点格子在右侧抽图、审核。" />
      : <Matrix pid={pid} ch={ch} cells={motions} active={active} onPick={pick} title="动作矩阵"
          description="行是动作，列是方向。每格以该方向已采用的那一面和动作参考为输入。点格子在右侧抽图、审核。" />
  const right = <SetupTabs pid={pid} ch={ch} step={step} cell={activeCell} tab={tab} setTab={setTab} />

  return (
    <div className={cn(stack('lg'), 'h-full min-h-0')}>
      <div className={stack('md')}>
        <PageTitle className={row('sm', { align: 'center' })}>
          {ch.name}
          {ch.template_label && <Badge variant="secondary">{ch.template_label}</Badge>}
        </PageTitle>
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2">
          <Steps steps={steps} now={now} shown={step} onPick={go} />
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
        ? <div className={stack('lg')}>{left}{right}</div>
        : (
          <ResizablePanelGroup orientation="horizontal" defaultLayout={layout.defaultLayout} onLayoutChanged={layout.onLayoutChanged} className="min-h-0 flex-1 gap-0">
            <ResizablePanel id="matrix" minSize="35%" className="flex min-h-0 pr-4">{left}</ResizablePanel>
            <ResizableHandle withHandle />
            <ResizablePanel id="setup" defaultSize="30%" minSize={300} maxSize="50%" className="flex min-h-0 pl-4">{right}</ResizablePanel>
          </ResizablePanelGroup>
        )}
    </div>
  )
}

type SetupTab = 'bible' | 'fill' | 'cands'

// The right column: 文字设定 (draw design sheets), 填满 (queue every open cell), 候选 (the active cell). It follows the step and
// jumps to 候选 when a cell is picked; 文字设定 and 填满 stay mounted so unsaved typing survives a switch.
function SetupTabs({ pid, ch, step, cell, tab, setTab }: {
  pid: string; ch: CharacterDetail; step: StepKey; cell: Cell | null; tab: SetupTab | null; setTab: (t: SetupTab) => void
}) {
  const current: SetupTab = tab ?? (step === 'sheet' ? 'bible' : 'fill')
  const done = (t: SetupTab) => (t === 'bible' ? !!ch.sheet_id : t === 'fill' && ch.progress.approved === ch.progress.total)
  const cellLabel = cell && (cell.clip === 'view' ? '四面' : `${ch.clip_labels[cell.clip] ?? cell.clip}·${DIR_SHORT[cell.direction]}`)
  const items: [SetupTab, string][] = [['bible', '文字设定'], ['fill', '填满'], ['cands', cellLabel ? `候选 · ${cellLabel}` : '候选']]
  return (
    <Tabs value={current} onValueChange={v => setTab(v as SetupTab)} className="h-full min-h-0 w-full">
      <TabsList className="w-full shrink-0">
        {items.map(([t, label]) => (
          <TabsTrigger key={t} value={t}>{label}{done(t) && <CheckIcon className="text-pass" />}</TabsTrigger>
        ))}
      </TabsList>
      <TabsContent value="bible" keepMounted className="flex min-h-0 flex-1 flex-col [&[hidden]]:hidden"><BibleCard pid={pid} ch={ch} /></TabsContent>
      <TabsContent value="fill" keepMounted className="flex min-h-0 flex-1 flex-col [&[hidden]]:hidden"><FillCard pid={pid} ch={ch} /></TabsContent>
      <TabsContent value="cands" className="flex min-h-0 flex-1 flex-col [&[hidden]]:hidden"><CellCandidates pid={pid} ch={ch} cell={cell} /></TabsContent>
    </Tabs>
  )
}

/** The order of work. Every step can be opened (the left side shows it); the circles say how far the character is. */
function Steps({ steps, now, shown, onPick }: { steps: StepKey[]; now: StepKey; shown: StepKey; onPick: (k: StepKey) => void }) {
  const at = steps.indexOf(now)
  return (
    <ol className={cn(row('sm', { align: 'center', wrap: true }), 'text-sm')} aria-label="流程">
      {steps.map((k, i) => {
        const state = i < at ? 'done' : i === at ? 'now' : 'todo'
        return (
          <li key={k} className={row('sm', { align: 'center' })} aria-current={state === 'now' ? 'step' : undefined}>
            <button type="button" onClick={() => onPick(k)} aria-pressed={k === shown}
              className={cn(row('sm', { align: 'center' }), 'rounded-md px-1.5 py-0.5 transition-colors hover:bg-accent', k === shown && 'bg-accent')}>
              <span className={cn('flex size-6 items-center justify-center rounded-full border text-xs',
                state === 'done' && 'border-pass bg-pass text-background', state === 'now' && 'border-primary bg-primary text-primary-foreground',
                state === 'todo' && 'text-muted-foreground')}>
                {state === 'done' ? <CheckIcon className="size-3.5" /> : i + 1}
              </span>
              <span className={cn(state === 'todo' && k !== shown && 'text-muted-foreground', k === shown && 'font-medium')}>{STEP_LABEL[k]}</span>
            </button>
            {i < steps.length - 1 && <span className="mx-1 h-px w-6 bg-border" />}
          </li>
        )
      })}
    </ol>
  )
}

// --- ① design sheets: every draw, pick one --------------------------------------------------------------------------------
function SheetGallery({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const sheets = [...ch.sheets].reverse()
  return (
    <Card className="h-fit max-h-full min-h-0 w-full self-start">
      <CardHeader>
        <CardTitle>设计稿</CardTitle>
        <CardDescription>在右侧「文字设定」里抽设计稿，选一张定稿。它是这个资产唯一的外观来源：四面从它重绘，动作再以四面为参考。</CardDescription>
      </CardHeader>
      <CardContent className="min-h-0 overflow-y-auto">
        {!sheets.length && <Muted size="sm">还没有设计稿。</Muted>}
        <div className="grid grid-cols-[repeat(auto-fill,minmax(260px,1fr))] gap-3" data-testid="sheet-gallery">
          {sheets.map(s => {
            const approved = s.id === ch.sheet_id
            return (
              <div key={s.id} data-testid="sheet-tile"
                className={cn(stack('sm'), 'rounded-lg border p-2', approved && 'border-pass ring-1 ring-inset ring-pass', s.pick === 'rejected' && 'opacity-50')}>
                <div className="relative grid aspect-[3/2] place-items-center overflow-hidden rounded-md bg-stage">
                  {s.status === 'done'
                    ? <a href={api.sheetImage(pid, s.id)} target="_blank" rel="noreferrer" className="absolute inset-0" aria-label={`打开设计稿 #${s.id}`}>
                        <img src={api.sheetImage(pid, s.id)} alt={`设计稿 #${s.id}`} loading="lazy" className="pixel size-full object-contain" />
                      </a>
                    : s.status === 'failed'
                      ? <span className="px-2 text-center text-xs text-white/70">失败：{s.error}</span>
                      : <span className={cn(row('xs', { align: 'center' }), 'text-xs text-white/70')}><Spinner />{s.status === 'running' ? '生成中' : '排队中'}</span>}
                </div>
                <div className={row('xs', { align: 'center' })}>
                  <span className="text-xs text-muted-foreground">#{s.id}</span>
                  {approved && <Badge variant="secondary" className="bg-pass/20 text-pass">已定稿</Badge>}
                  <span className="flex-1" />
                  {s.status === 'done' && !approved && (
                    <Button size="sm" onClick={() => m.approveSheet.mutate(s.id)} disabled={m.approveSheet.isPending}><CheckIcon data-icon="inline-start" />定稿</Button>
                  )}
                  {s.status === 'done' && s.pick !== 'rejected' && (
                    <Button size="icon-sm" variant="ghost" className="text-fail" onClick={() => m.rejectSheet.mutate(s.id)} aria-label={`淘汰设计稿 #${s.id}`}><XIcon /></Button>
                  )}
                </div>
              </div>
            )
          })}
        </div>
      </CardContent>
    </Card>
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
      <Muted size="sm">抽出来的设计稿在左侧「设计稿」里选定稿。</Muted>
    </div>
  )
}

// --- ② fill --------------------------------------------------------------------------------------
function FillCard({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [perCell, setPerCell] = useState(ch.draws_per_cell)
  const openCells = ch.cells.filter(c => (c.status === 'empty' || c.status === 'rework') && c.ready)
  const open = openCells.length
  const waiting = ch.cells.filter(c => (c.status === 'empty' || c.status === 'rework') && !c.ready).length
  // the four views are one draw (a row of all four, cut apart), so they count once
  const groups = openCells.filter(c => c.clip !== 'view').length + (openCells.some(c => c.clip === 'view') ? 1 : 0)
  const draws = groups * perCell
  const complete = ch.progress.approved === ch.progress.total && ch.progress.total > 0
  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle>一键填满</CardTitle>
        <CardDescription>先画四面（从定稿的设计稿一次画出四面再裁切），四面采用后，各方向的动作以对应的那一面加动作参考为输入。Gate 自动筛掉不合格的，结果进入审核收件箱。已采用、待审或生成中的格子会跳过。</CardDescription>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')}>
        {complete && <p className={cn(row('xs', { align: 'center' }), 'text-sm text-pass')}><CheckIcon className="size-4" />所有格子都已采用，可以导出。</p>}
        {!complete && open === 0 && <Muted size="sm">{waiting > 0
          ? (!ch.sheet_id ? '先在「设计稿」里定稿，之后的图都从它重绘。' : `还有 ${waiting} 格在等对应方向的那一面被采用（先去审核四面）。`)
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

function Matrix({ pid, ch, cells, active, onPick, title, description }: {
  pid: string; ch: CharacterDetail; cells: Cell[]; active: number | null; onPick: (c: Cell) => void; title: string; description: string
}) {
  const clips = useMemo(() => [...new Set(cells.map(c => c.clip))], [cells])
  const dirs = useMemo(() => DIR_ORDER.filter(d => cells.some(c => c.direction === d)), [cells])
  return (
    <Card className="h-fit max-h-full min-h-0 w-full self-start">
      <CardHeader>
        <CardTitle>{title}</CardTitle>
        <CardDescription>{description}</CardDescription>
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
                  const cell = cells.find(c => c.clip === clip && c.direction === d)
                  return <td key={d} className="align-top">{cell
                    ? <MatrixCell pid={pid} cell={cell} label={`${ch.clip_labels[clip] ?? clip} · ${DIR_SHORT[d]}`} active={cell.spec_id === active} onPick={() => onPick(cell)} />
                    : null}</td>
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </CardContent>
    </Card>
  )
}

// A cell is picked, not opened: it becomes active (white border) and the right column's 候选 tab works on it.
function MatrixCell({ pid, cell, label, active, onPick }: { pid: string; cell: Cell; label: string; active: boolean; onPick: () => void }) {
  const sc = cell.show_candidate
  const frames = useFramesById(pid, sc?.id ?? null, sc?.frames ?? 0)
  return (
    <motion.div layout>
      <button type="button" onClick={onPick} aria-label={`${label}：${CELL_LABEL[cell.status]}`} aria-pressed={active}
        data-testid="matrix-cell" data-status={cell.status}
        className={cn(stack('xs', 'center'), 'w-[104px] rounded-lg border p-1.5 transition-colors hover:bg-accent',
          cell.status === 'approved' && 'border-pass/60', active && 'border-foreground ring-1 ring-inset ring-foreground')}>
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
      </button>
    </motion.div>
  )
}
