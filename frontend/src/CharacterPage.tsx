// Character page (handbook §59.20, §59.61, §352): one workbench, no second-level page. The step bar picks the full-width workspace:
// ① the design-sheet family tree ② the four views ③ the motions ④ the export summary. Every step is built the same way: pictures are the page, actions sit on the picture's corners,
// drawing floats over the bottom-right corner, no right column and no separate review step.
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { StepBar, type StepItem } from '@/components/step-bar'
import { DownloadIcon, EllipsisIcon, PackageCheckIcon, PackageOpenIcon, PencilIcon, PlusIcon, RotateCcwIcon } from 'lucide-react'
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
import { DownloadButton } from '@/components/download-button'
import { api, type Cell } from './api'
import { DropdownMenu, DropdownMenuTrigger, DropdownMenuItem, DropdownMenuContent } from '@/components/ui/dropdown-menu'
import {
  useCharacter, useCharacterVariantMutations, useRestartCharacter,
} from './queries'
import { CharacterReview } from './CharacterReview'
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
  const [shown, setShown] = useState<StepKey | null>(null)   // null: follow the character's current step
  const [restartOpen, setRestartOpen] = useState(false)
  const [variantOpen, setVariantOpen] = useState(false)
  const [variantMode, setVariantMode] = useState<'create' | 'rename'>('create')
  const [variantName, setVariantName] = useState('')
  useEffect(() => { setShown(null); setRestartOpen(false); setVariantOpen(false) }, [cid])
  const { spec, sheet } = useSearch({ from: '/p/$pid/c/$cid' })
  const requested = ch?.cells.find(c => c.spec_id === spec)
  const targetStep = requested ? (requested.clip === 'view' ? 'views' : 'motions') : sheet ? 'sheet' : null
  useEffect(() => {
    if (!ch || (!spec && !sheet)) return
    if (targetStep) setShown(targetStep)
    void navigate({ to: '/p/$pid/c/$cid', params: { pid, cid }, search: {}, replace: true })
  }, [ch, spec, sheet, targetStep, navigate, pid, cid])
  if (!ch) {
    if (isError) return <ErrorState className="h-full" title="角色加载失败" error={error} onRetry={() => void refetch()} retrying={isFetching} />
    return <LoadingState className="h-full" label="正在加载角色…" />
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
  const step = targetStep ?? shown ?? now
  const at = steps.indexOf(now === 'play' && ch.playtest_locked ? 'export' : now)
  const items: StepItem[] = steps.map((key, i) => ({
    key, label: STEP_LABEL[key],
    state: i < at || (key === 'play' && ch.playtest_locked) ? 'done' : i === at ? 'now' : 'todo',
    hint: key === 'views' ? progressHint(views) : key === 'motions' ? progressHint(motions)
      : key === 'play' && ch.playtest_locked ? '已锁定' : undefined,
  }))
  const go = (k: StepKey) => setShown(k === now ? null : k)
  // The work flows on by itself: a finished step opens the next one.
  const afterSheet = () => setShown(null)
  const afterViews = () => setShown(null)

  // every step is a full-width workspace (no right column): the pictures are the page
  const left = step === 'sheet'
    ? <SheetStep focusTarget={sheet} pid={pid} ch={ch} onApproved={afterSheet} />
    : step === 'views'
      ? <ViewsStep focusTarget={requested?.direction} pid={pid} ch={ch} onAdopted={afterViews} onGoSheet={() => go('sheet')} />
      : step === 'play'
        ? <PlaytestStep key={cid} pid={pid} cid={cid} onGoMotions={() => go('motions')} />
        : step === 'export'
        ? <ExportStep pid={pid} cid={cid} count={ch.pack_clips} onMotions={() => go('motions')} />
        : <MotionsStep focusTarget={spec} pid={pid} ch={ch} onGoViews={() => go('views')} onGoSheet={() => go('sheet')} />

  return (
    <div className={cn(stack('lg'), 'h-full min-h-0')}>
      <div className={stack('md')}>
        <div className={row('sm', { align: 'center', wrap: true })}>
          <PageTitle className={row('sm', { align: 'center' })}>
            {ch.family_name}
            {ch.variants.length <= 1 && <Badge variant="secondary">{ch.variant_name}</Badge>}
            {ch.template_label && <Badge variant="secondary">{ch.template_label}</Badge>}
          </PageTitle>
          <div className={row('xs', { align: 'center', wrap: true })}>
            {ch.variants.length > 1 && <Choice value={cid} onChange={id => navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: id } })}
              items={ch.variants.map(v => ({ value: v.id, label: v.variant_name }))} className="w-36"
              ariaLabel="切换角色变体" />}
            {stageLink?.id && <Button size="sm" variant="outline" render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: stageLink.id }} />}>
              {needsPrevious ? '先做' : stageLink.sheet_id ? '查看' : '继续做'}{stageLink.variant_name}
            </Button>}
          </div>
          <DropdownMenu>
            <DropdownMenuTrigger render={<Button size="icon-sm" variant="ghost" aria-label="管理角色变体" />}>
              <EllipsisIcon />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="start" className="w-44">
              <DropdownMenuItem onClick={() => { setVariantMode('create'); setVariantName(''); setVariantOpen(true) }}>
                <PlusIcon />添加变体
              </DropdownMenuItem>
              {!ch.life_stage && <DropdownMenuItem onClick={() => { setVariantMode('rename'); setVariantName(ch.variant_name); setVariantOpen(true) }}>
                <PencilIcon />重命名当前变体
              </DropdownMenuItem>}
              {hasWork && <DropdownMenuItem variant="destructive" onClick={() => setRestartOpen(true)}>
                <RotateCcwIcon />从设计稿重来
              </DropdownMenuItem>}
            </DropdownMenuContent>
          </DropdownMenu>
        </div>
        <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
          <StepBar items={items} shown={step} onPick={k => go(k as StepKey)} />
          <CharacterReview key={JSON.stringify([pid, cid])} pid={pid} ch={ch} step={step} />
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
          {ch.playtest_locked && <p className="text-sm text-warn">该角色已锁定，请先到试玩页解锁。</p>}
          {restartBusy && <p className="text-sm text-warn">这个变体还有生成任务在排队或处理中，完成后才能重新开始。</p>}
          <DialogFooter>
            <Button variant="outline" onClick={() => setRestartOpen(false)}>取消</Button>
            <Button variant="destructive" disabled={ch.playtest_locked || restartBusy || restart.isPending}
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

function progressHint(cells: Cell[]) {
  const count = (status: Cell['status']) => cells.filter(c => c.status === status).length
  const review = count('review'), drawing = count('drawing')
  return [`已采用 ${count('approved')}/${cells.length}`, review && `待审 ${review}`, drawing && `生成中 ${drawing}`].filter(Boolean).join(' · ')
}

function ExportStep({ pid, cid, count, onMotions }: { pid: string; cid: string; count: number; onMotions: () => void }) {
  const StatusIcon = count ? PackageCheckIcon : PackageOpenIcon
  return (
    <ContentState title={count ? `当前角色 · ${count} 个动作片段` : '暂无可导出动作'}
      hint={count ? '包含已采用动作及镜像方向。下载不会验收或写入游戏。' : '采用动作后即可下载。四面参考图不参与打包。'}
      icon={<StatusIcon className={cn('size-8', count ? 'text-pass' : 'text-muted-foreground')} />}
      action={<div className={row('sm', { wrap: true })}>
        {count ? <DownloadButton href={api.packUrl(pid, cid)} disabled={false}>
          <DownloadIcon data-icon="inline-start" />下载当前角色
        </DownloadButton> : <Button onClick={onMotions}>前往动作</Button>}
        <Button variant="outline" render={<Link to="/p/$pid/export" params={{ pid }} />} nativeButton={false}>
          全项目下载与导出详情
        </Button>
      </div>} />
  )
}
