// Character page (handbook §59.20, §59.61): one workbench, no second-level page. The step bar picks the full-width workspace: ① the
// design-sheet family tree ② the four views ③ the motions ④ the export summary. Every step is built the same way: pictures are the
// page, actions sit on the picture's corners, drawing floats over the bottom-right corner, no right column and no separate review step.
import { Link } from '@tanstack/react-router'
import { CheckIcon } from 'lucide-react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'
import { MotionsStep } from './MotionsStep'
import { useCharacter } from './queries'
import { SheetStep } from './SheetStep'
import { ViewsStep } from './ViewsStep'
import { PageTitle, row, stack } from '@/components/layout'

type StepKey = 'sheet' | 'views' | 'gview' | 'motions' | 'export'
const STEP_LABEL: Record<StepKey, string> = { sheet: '设计稿', views: '四面', gview: '游戏视角', motions: '动作', export: '导出' }

export function CharacterPage({ pid, cid }: { pid: string; cid: string }) {
  const { data: ch } = useCharacter(pid, cid)
  const [shown, setShown] = useState<StepKey | null>(null)   // null: follow the character's current step
  if (!ch) return <Skeleton className="h-96 w-full max-w-5xl" />

  const { approved, total } = ch.progress
  // Characters that already have approved clips (made before design sheets existed) are past the design step.
  const designed = !!ch.sheet_id || approved > 0
  // order of work: design sheet → four views (one draw, cut apart) → motions (from the view of their direction) → export
  const views = ch.cells.filter(c => c.clip === 'view')
  const gviews = ch.cells.filter(c => c.clip === 'gview')   // the flat views redrawn in the game's camera, between the views and the motions
  const motions = ch.cells.filter(c => c.clip !== 'view' && c.clip !== 'gview')
  const steps: StepKey[] = ['sheet', ...(views.length ? ['views' as const] : []), ...(gviews.length ? ['gview' as const] : []), 'motions', 'export']
  const allDone = (l: typeof views) => l.every(c => c.status === 'approved')
  const now: StepKey = !designed ? 'sheet' : !allDone(views) ? 'views' : !allDone(gviews) ? 'gview' : approved < total ? 'motions' : 'export'
  const step = shown ?? now
  // the count beside the step bar belongs to the step on screen: the four views, or the motions (not the 32 cells of both)
  const scope = step === 'views' ? views : step === 'gview' ? gviews : motions
  const scopeApproved = scope.filter(c => c.status === 'approved').length
  const scopeReview = scope.filter(c => c.status === 'review').length
  const scopeDrawing = scope.filter(c => c.status === 'drawing').length
  const go = (k: StepKey) => setShown(k === now ? null : k)

  // The work flows on by itself: a finished step opens the next one.
  const afterSheet = () => setShown(null)
  const afterViews = () => setShown(null)

  // every step is a full-width workspace (no right column): the pictures are the page
  const left = step === 'sheet'
    ? <SheetStep pid={pid} ch={ch} onApproved={afterSheet} />
    : step === 'views'
      ? <ViewsStep pid={pid} ch={ch} onAdopted={afterViews} onGoSheet={() => go('sheet')} />
      : step === 'gview'
        ? <ViewsStep pid={pid} ch={ch} clip="gview" onAdopted={afterViews} onGoSheet={() => go('views')} />
      : step === 'export'
        ? <ExportStep pid={pid} approved={motions.filter(c => c.status === 'approved').length} total={motions.length} />
        : <MotionsStep pid={pid} ch={ch} />

  return (
    <div className={cn(stack('lg'), 'h-full min-h-0')}>
      <div className={stack('md')}>
        <PageTitle className={row('sm', { align: 'center' })}>
          {ch.name}
          {ch.template_label && <Badge variant="secondary">{ch.template_label}</Badge>}
        </PageTitle>
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2">
          <Steps steps={steps} now={now} shown={step} onPick={go} />
          {/* the design step is about the sheets; the count only means something once the views / motions are on screen */}
          {step !== 'sheet' && <div className={cn(row('sm', { align: 'center' }), 'text-sm text-muted-foreground')}>
            <div className="h-1.5 w-32 overflow-hidden rounded-full bg-muted" role="progressbar" aria-label="资产完成度"
              aria-valuemin={0} aria-valuemax={scope.length} aria-valuenow={scopeApproved}>
              <div className="h-full rounded-full bg-pass transition-[width]" style={{ width: `${scope.length ? (scopeApproved / scope.length) * 100 : 0}%` }} />
            </div>
            <span className="tabular-nums">已采用 {scopeApproved}/{scope.length}</span>
            {scopeReview > 0 && <span className="text-warn">待审 {scopeReview}</span>}
            {scopeDrawing > 0 && <span className="text-primary">生成中 {scopeDrawing}</span>}
          </div>}
        </div>
      </div>

      <div className="flex min-h-0 flex-1">{left}</div>
    </div>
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

/** The last step is a summary: the export itself lives on the project's export page. */
function ExportStep({ pid, approved, total }: { pid: string; approved: number; total: number }) {
  return (
    <Card className="h-fit w-full self-start">
      <CardHeader>
        <CardTitle>导出</CardTitle>
        <CardDescription>四面和已采用的动作会写成 PNG 加 .pixelpipe.json，在「导出到 Unity」页选 Unity 项目目录后导出。</CardDescription>
      </CardHeader>
      <CardContent className={stack('sm')}>
        <span className="text-sm tabular-nums">{approved}/{total} 格动作已采用{approved < total ? '，没采用的格子不会导出' : '，全部就绪'}</span>
        <div><Button render={<Link to="/p/$pid/export" params={{ pid }} />} nativeButton={false}>去导出到 Unity</Button></div>
      </CardContent>
    </Card>
  )
}
