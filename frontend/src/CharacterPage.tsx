// Character page (handbook §59.20, §59.61, §352): one workbench, no second-level page. The step bar picks the full-width workspace:
// ① the design-sheet family tree ② the four views ③ the motions ④ the export summary. Every step is built the same way: pictures are the page, actions sit on the picture's corners,
// drawing floats over the bottom-right corner, no right column and no separate review step.
import { Link, useNavigate } from '@tanstack/react-router'
import { StepBar, type StepItem } from '@/components/step-bar'
import { ArrowRightIcon, PackageCheckIcon, PackageOpenIcon, PencilIcon, PlusIcon, RotateCcwIcon } from 'lucide-react'
import { useEffect, useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ContentState, ErrorState, LoadingState } from '@/components/states'
import { Input } from '@/components/ui/input'
import { cn } from '@/lib/utils'
import { Choice } from './common'
import { MotionsStep } from './MotionsStep'
import { PlaytestStep } from './PlaytestStep'
import { joins, leadsFrom, tone, worst } from './playtestLib'
import {
  useCharacter, useCharacterVariantMutations, usePlaytest, useRestartCharacter,
} from './queries'
import { SheetStep } from './SheetStep'
import { ViewsStep } from './ViewsStep'
import { PageTitle, row, stack } from '@/components/layout'

type StepKey = 'sheet' | 'views' | 'motions' | 'play' | 'export'
const STEP_LABEL: Record<StepKey, string> = { sheet: '设计稿', views: '四面', motions: '动作', play: '试玩', export: '资产包' }

export function CharacterPage({ pid, cid }: { pid: string; cid: string }) {
  const navigate = useNavigate()
  const { data: ch, isError, error, isFetching, refetch } = useCharacter(pid, cid)
  const restart = useRestartCharacter(pid, cid)
  const variantMutations = useCharacterVariantMutations(pid, cid)
  // the playtest step is ticked when the person marks it passed, or once no action's join is over the red line (§176); read only after all motions are adopted
  const { data: pt } = usePlaytest(pid, cid, !!ch && ch.progress.total > 0 && ch.progress.approved >= ch.progress.total)
  const [shown, setShown] = useState<StepKey | null>(null)   // null: follow the character's current step
  const [restartOpen, setRestartOpen] = useState(false)
  const [variantOpen, setVariantOpen] = useState(false)
  const [variantMode, setVariantMode] = useState<'create' | 'rename'>('create')
  const [variantName, setVariantName] = useState('')
  useEffect(() => { setShown(null); setRestartOpen(false); setVariantOpen(false) }, [cid])
  if (!ch) {
    if (isError) return <ErrorState className="h-full" title="角色加载失败" error={error} onRetry={() => void refetch()} retrying={isFetching} />
    return <LoadingState centered className="h-full" label="正在加载角色…" />
  }

  const { approved, total } = ch.progress
  const previous = ch.life_stage?.previous
  const needsPrevious = !!previous && !previous.sheet_id
  const stageLink = needsPrevious ? previous : ch.sheet_id ? ch.life_stage?.next : null
  // Characters that already have approved clips (made before design sheets existed) are past the design step.
  const designed = !!ch.sheet_id || approved > 0
  // order of work: design sheet → four views (one draw, cut apart) → motions (from the view of their direction) → export
  const views = ch.cells.filter(c => c.clip === 'view')
  const motions = ch.cells.filter(c => c.clip !== 'view')
  const hasWork = ch.cells.some(c => c.candidates > 0)
  const restartBusy = ch.sheets.some(s => s.status === 'queued' || s.status === 'running') || ch.cells.some(c => c.status === 'drawing')
  const steps: StepKey[] = ['sheet', ...(views.length ? ['views' as const] : []), 'motions', 'play', 'export']
  const now: StepKey = !designed ? 'sheet' : !views.every(c => c.status === 'approved') ? 'views' : approved < total ? 'motions' : 'play'
  const byName = new Map((pt?.cells ?? []).map(c => [c.name, c]))
  const joinsOk = !!pt && pt.cells.length > 0 && pt.cells.every(c => tone(worst(joins(c, leadsFrom(c, byName), pt.tuning))) !== 'fail')
  const playPassed = !!pt && (pt.passed || joinsOk)
  const step = shown ?? now
  // the count beside the step bar belongs to the step on screen: the four views, or the motions (not the 32 cells of both)
  const scope = step === 'views' ? views : motions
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
      : step === 'play'
        ? <PlaytestStep pid={pid} cid={cid} onGoMotions={() => go('motions')} />
        : step === 'export'
        ? <ExportStep pid={pid} hasApproved={scopeApproved > 0} />
        : <MotionsStep pid={pid} ch={ch} onGoViews={() => go('views')} onGoSheet={() => go('sheet')} />

  return (
    <div className={cn(stack('lg'), 'h-full min-h-0')}>
      <div className={stack('md')}>
        <div className={row('sm', { align: 'center', wrap: true })}>
          <PageTitle className={row('sm', { align: 'center' })}>
            {ch.family_name}
            <Badge variant="secondary">{ch.variant_name}</Badge>
            {ch.template_label && <Badge variant="secondary">{ch.template_label}</Badge>}
          </PageTitle>
          <div className={row('xs', { align: 'center', wrap: true })}>
            {ch.variants.length > 1 && <Choice value={cid} onChange={id => navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: id } })}
              items={ch.variants.map(v => ({ value: v.id, label: v.variant_name }))} className="w-36"
              ariaLabel="切换角色变体" />}
            <Button size="sm" variant="outline" onClick={() => { setVariantMode('create'); setVariantName(''); setVariantOpen(true) }}>
              <PlusIcon data-icon="inline-start" />添加变体
            </Button>
            {!ch.life_stage && <Button size="icon-sm" variant="ghost" aria-label="重命名当前变体" title="重命名当前变体"
              onClick={() => { setVariantMode('rename'); setVariantName(ch.variant_name); setVariantOpen(true) }}>
              <PencilIcon />
            </Button>}
            {stageLink?.id && <Button size="sm" variant="outline" render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: stageLink.id }} />}>
              {needsPrevious ? '先做' : stageLink.sheet_id ? '查看' : '继续做'}{stageLink.variant_name}
            </Button>}
          </div>
          <div className={row('sm', { align: 'center' })}>
            {hasWork && <Button size="sm" variant="outline" onClick={() => setRestartOpen(true)}>
              <RotateCcwIcon data-icon="inline-start" />从设计稿重来
            </Button>}
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2">
          <Steps steps={steps} now={now} shown={step} onPick={go} playPassed={playPassed} />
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
      <Dialog open={restartOpen} onOpenChange={setRestartOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>从设计稿重新开始？</DialogTitle>
            <DialogDescription>
              会清掉这个变体已做的四面、动作、采用资源和试玩调整。现有设计稿和草稿会保留，你可以接着选、添加或删除设计稿；其他变体不受影响。这个操作不能撤销。
            </DialogDescription>
          </DialogHeader>
          {restartBusy && <p className="text-sm text-warn">这个变体还有生成任务在排队或处理中，完成后才能重新开始。</p>}
          <DialogFooter>
            <Button variant="outline" onClick={() => setRestartOpen(false)}>取消</Button>
            <Button variant="destructive" disabled={restartBusy || restart.isPending}
              onClick={() => restart.mutate(undefined, { onSuccess: () => { setRestartOpen(false); setShown('sheet') } })}>
              {restart.isPending ? '清理中…' : '清掉后续并继续'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
      <Dialog open={variantOpen} onOpenChange={setVariantOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{variantMode === 'create' ? '添加角色变体' : '重命名角色变体'}</DialogTitle>
            <DialogDescription>
              {variantMode === 'create' ? '如果当前角色已有设计稿或已采用素材，会用它们作参考来生成这个阶段的形象；新变体有独立的制作进度。' : '只修改这个变体的名称。'}
            </DialogDescription>
          </DialogHeader>
          <Input autoFocus value={variantName} onChange={e => setVariantName(e.target.value)} placeholder="例如：青年、年少、幼年" maxLength={40} />
          <DialogFooter>
            <Button variant="outline" onClick={() => setVariantOpen(false)}>取消</Button>
            <Button disabled={!variantName.trim() || variantMutations.create.isPending || variantMutations.rename.isPending}
              onClick={() => variantMode === 'create'
                ? variantMutations.create.mutate(variantName.trim(), { onSuccess: v => { setVariantOpen(false); navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: v.id } }) } })
                : variantMutations.rename.mutate(variantName.trim(), { onSuccess: () => setVariantOpen(false) })}>
              {variantMode === 'create' ? '创建变体' : '保存名称'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  )
}

/** The order of work. Every step can be opened (the left side shows it); the circles say how far the character is. */
function Steps({ steps, now, shown, onPick, playPassed }: { steps: StepKey[]; now: StepKey; shown: StepKey; onPick: (k: StepKey) => void; playPassed: boolean }) {
  const at = steps.indexOf(now)
  const items: StepItem[] = steps.map((k, i) => ({
    key: k, label: STEP_LABEL[k],
    state: i < at || (k === 'play' && i === at && playPassed) ? 'done' : i === at ? 'now' : 'todo',
  }))
  return <StepBar items={items} shown={shown} onPick={k => onPick(k as StepKey)} />
}

function ExportStep({ pid, hasApproved }: { pid: string; hasApproved: boolean }) {
  const StatusIcon = hasApproved ? PackageCheckIcon : PackageOpenIcon
  return (
    <ContentState title={hasApproved ? '已有可导出动作' : '暂无可导出动作'}
      icon={<StatusIcon className={cn('size-8', hasApproved ? 'text-pass' : 'text-muted-foreground')} />}
      action={<Button render={<Link to="/p/$pid/export" params={{ pid }} />} nativeButton={false}>
        前往导出 <ArrowRightIcon data-icon="inline-end" />
      </Button>} />
  )
}
