import { Link } from '@tanstack/react-router'
import { InboxIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'
import { useShelves } from '@/components/nav-characters'
import { api, CATEGORY_LABEL, type AssetCategory, type CharacterSummary } from './api'
import { ClearLibraryCard } from './ClearLibraryCard'
import { useCharacters, useProject } from './queries'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'

/** Project landing page: every character as a card (thumbnail, progress, to review), (the art spec lives on the roster page, export has its own page). */
export function Overview({ pid }: { pid: string }) {
  const { data: cfg } = useProject(pid)
  const { data: chars } = useCharacters(pid)

  if (!cfg || !chars) return <Skeleton className="h-64 w-full max-w-5xl" />
  const approved = chars.reduce((n, c) => n + c.progress.approved, 0)
  const total = chars.reduce((n, c) => n + c.progress.total, 0)
  const review = chars.reduce((n, c) => n + c.progress.review, 0)

  return (
    <Page width="wide">
      <div className={cn(row('lg', { align: 'end', wrap: true }), 'justify-between')}>
        <div className={stack('xs')}>
          <PageTitle>{cfg.name}</PageTitle>
          <Muted size="sm">
            {chars.length} 个资产 · 已采用 {approved}/{total} 格{review > 0 && <> · <span className="text-warn">待审 {review}</span></>}
          </Muted>
        </div>
        {review > 0 && (
          <Button variant="secondary" render={<Link to="/p/$pid/review" params={{ pid }} />} nativeButton={false}>
            <InboxIcon data-icon="inline-start" />去审核（{review}）
          </Button>
        )}
      </div>

      <CharacterGrid pid={pid} chars={chars} />
      <details className={stack('sm')}>
        <summary className="w-fit cursor-pointer text-xs text-muted-foreground">危险操作</summary>
        <ClearLibraryCard pid={pid} />
      </details>
    </Page>
  )
}

// --- character cards -----------------------------------------------------------------------------
// in Unity's 3D scene, buildings and terrain are 3D kit models; the pixel buildings are for the 2D scene only
const SHELF_NOTE: Partial<Record<AssetCategory, string>> = {
  building: 'Unity 3D 场景里所有建筑都用 3D 模型；这些像素建筑只用于 2D 场景',
}

function CharacterGrid({ pid, chars }: { pid: string; chars: CharacterSummary[] }) {
  // one section per shelf (人物, 生物, 建筑, 植物, 场景道具, 贴花)
  const shelves = useShelves(chars)
  if (!chars.length) return <Muted size="sm">还没有资产。先到「资产设定集」里让 Agent 列出资产、审核后落库，再从设定集创建。</Muted>
  return (
    <div className={stack('lg')}>
      {shelves.map(([cat, list]) => (
        <section key={cat} className={stack('sm')} aria-label={CATEGORY_LABEL[cat]}>
          <h2 className="text-sm font-medium text-muted-foreground">
            {CATEGORY_LABEL[cat]} <span className="tabular-nums">· {list.filter(c => c.progress.approved === c.progress.total && c.progress.total > 0).length}/{list.length} 完成</span>
            {SHELF_NOTE[cat] && <span className="ml-2 text-xs font-normal">{SHELF_NOTE[cat]}</span>}
          </h2>
          <ul className="grid grid-cols-[repeat(auto-fill,minmax(9.5rem,1fr))] gap-3">
            {list.map(c => <CharacterCard key={c.id} pid={pid} c={c} />)}
          </ul>
        </section>
      ))}
    </div>
  )
}

function CharacterCard({ pid, c }: { pid: string; c: CharacterSummary }) {
  const { approved, total, review, drawing } = c.progress
  const done = total > 0 && approved === total
  return (
    <li>
      <Link to="/p/$pid/c/$cid" params={{ pid, cid: c.id }} data-testid="character-card"
        className={cn(stack('sm'), 'rounded-lg border bg-card p-2 transition-colors hover:bg-accent', done && 'border-pass/50')}>
        <div className={cn('relative grid h-28 place-items-center overflow-hidden rounded-md', !c.thumb_candidate_id && c.sheet_id ? 'bg-sheet-key' : 'bg-stage')}>
          {c.thumb_candidate_id
            ? <img src={api.file(pid, c.thumb_candidate_id, 'preview.gif')} alt="" loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
            : c.sheet_id
              ? <img src={api.sheetImage(pid, c.sheet_id)} alt="" loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
              : <span className="text-xs text-white/40">未生成</span>}
        </div>
        <div className={cn(stack('xs'), 'min-w-0 px-0.5')}>
          <span className="truncate text-sm font-medium" title={c.name}>{c.name}</span>
          <div className="h-1 overflow-hidden rounded-full bg-muted" aria-hidden>
            <div className="h-full rounded-full bg-pass" style={{ width: `${total ? (approved / total) * 100 : 0}%` }} />
          </div>
          <div className={cn(row('sm', { align: 'center' }), 'text-xs text-muted-foreground')}>
            <span className={cn('tabular-nums', done && 'text-pass')}>{approved}/{total}</span>
            {review > 0 && <span className="text-warn">待审 {review}</span>}
            {drawing > 0 && <span className="text-primary">生成中 {drawing}</span>}
          </div>
        </div>
      </Link>
    </li>
  )
}
