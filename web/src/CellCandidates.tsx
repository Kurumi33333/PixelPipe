// The character page's 候选 tab (handbook §59.20): everything about the active matrix cell without leaving the workbench — draw,
// look at the candidates, adopt one into the cell. Four-view cells show whole drawn rows (one draw = all four views, cut apart).
import { Link, useNavigate } from '@tanstack/react-router'
import { CheckIcon, DicesIcon, ImagesIcon, MousePointerClickIcon, XIcon } from 'lucide-react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardFooter, CardHeader, CardTitle } from '@/components/ui/card'
import { Empty, EmptyDescription, EmptyHeader, EmptyMedia, EmptyTitle } from '@/components/ui/empty'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { DIR_SHORT, ENGINE_LABEL, type Candidate, type Cell, type CharacterDetail, type Engine } from './api'
import { CandidateCard } from './CandidateCard'
import { VERDICT_TEXT, VerdictBadge } from './common'
import { PixelPlayer, frameBust, useFramesById } from './pixel'
import { useCandidates, useCharacterMutations, useGenerations, useSpec, useSpecMutations, useStatus, useViewSets } from './queries'
import { rank } from './SpecView'
import { Muted, ScrollColumn, row, stack } from '@/components/layout'

const VIEW_ORDER = ['s', 'w', 'e', 'n']   // left to right in a drawn row, as on the design sheet

export function CellCandidates({ pid, ch, cell }: { pid: string; ch: CharacterDetail; cell: Cell | null }) {
  if (!cell) {
    return (
      <Empty className="flex-1 border">
        <EmptyHeader>
          <EmptyMedia variant="icon"><MousePointerClickIcon /></EmptyMedia>
          <EmptyTitle>没有选中的格子</EmptyTitle>
          <EmptyDescription>点左侧矩阵里的一格，在这里抽图、审核、采用。</EmptyDescription>
        </EmptyHeader>
      </Empty>
    )
  }
  return cell.clip === 'view' ? <ViewSets key={cell.spec_id} pid={pid} ch={ch} cell={cell} /> : <MotionCandidates key={cell.spec_id} pid={pid} ch={ch} cell={cell} />
}

/** Why a cell cannot be drawn yet, in the order of work. */
function blocked(ch: CharacterDetail, cell: Cell) {
  if (cell.ready) return null
  return cell.clip === 'view' || !ch.cells.some(c => c.clip === 'view')
    ? '先在「设计稿」里定稿，之后的图都从它重绘。'
    : `先采用「${DIR_SHORT[cell.direction]}」那一面，这个方向的动作以它为参考。`
}

function DrawBar({ label, unit, busy, disabled, onDraw }: { label: string; unit: string; busy: boolean; disabled: boolean; onDraw: (n: number, engine: Engine) => void }) {
  const [n, setN] = useState(2)
  const { data: status } = useStatus()
  // the engine picked on the full candidate wall (SpecView) is remembered there; follow it here
  const engine: Engine = (() => { try { return localStorage.getItem('pp.engine') === 'nanobanana' ? 'nanobanana' : 'codex' } catch { return 'codex' } })()
  return (
    <div className={row('sm', { align: 'end', wrap: true })}>
      <Field className="w-20">
        <FieldLabel htmlFor="cell-draw-n">抽几{unit}</FieldLabel>
        <Input id="cell-draw-n" type="number" min={1} max={8} value={n} onChange={e => setN(Math.max(1, Math.min(8, +e.target.value || 1)))} />
      </Field>
      <Button onClick={() => onDraw(n, engine)} disabled={disabled || busy}>
        {busy ? <Spinner data-icon="inline-start" /> : <DicesIcon data-icon="inline-start" />}{label}（{n} {unit}）
      </Button>
      <Muted className="pb-2">{ENGINE_LABEL[engine]} · 队列 {status?.queue ?? 0}</Muted>
    </div>
  )
}

function Header({ title, cell, children }: { title: string; cell: Cell; children?: React.ReactNode }) {
  return (
    <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
      <h3 className="text-sm font-medium" data-testid="active-cell">{title}</h3>
      <div className={row('sm', { align: 'center' })}>
        {cell.pending_draws > 0 && <span className={cn(row('xs', { align: 'center' }), 'text-xs text-primary')}><Spinner />生成中 {cell.pending_draws}</span>}
        {children}
      </div>
    </div>
  )
}

// --- a motion cell: its candidates, best first ----------------------------------------------------------------------------
function MotionCandidates({ pid, ch, cell }: { pid: string; ch: CharacterDetail; cell: Cell }) {
  const navigate = useNavigate()
  const { data: gens = [] } = useGenerations(pid)
  const pending = gens.filter(g => g.spec_id === cell.spec_id && (g.status === 'queued' || g.status === 'running'))
  const { data: cands } = useCandidates(pid, cell.spec_id, pending.length > 0)
  const { data: spec } = useSpec(pid, cell.spec_id)
  const { data: status } = useStatus()
  const m = useSpecMutations(pid, cell.spec_id)
  const sorted = [...(cands ?? [])].sort((a, b) => rank(a) - rank(b) || b.id - a.id)
  const why = blocked(ch, cell)
  const title = `${ch.clip_labels[cell.clip] ?? cell.clip} · ${DIR_SHORT[cell.direction]}`
  return (
    <ScrollColumn gap="md" className="pr-1" data-testid="cell-candidates">
      <Header title={title} cell={cell}>
        <Link to="/p/$pid/spec/$sid" params={{ pid, sid: String(cell.spec_id) }} className="text-xs text-muted-foreground hover:text-foreground">完整候选墙</Link>
      </Header>
      <DrawBar label="抽图" unit="张" busy={m.draw.isPending} disabled={!!why} onDraw={(n, engine) => m.draw.mutate({ n, engine })} />
      {why && <Muted size="sm">{why}</Muted>}
      {pending.map(g => (
        <Skeleton key={g.id} className="grid h-24 w-[260px] place-items-center text-xs text-muted-foreground">
          <span className={row('sm', { align: 'center' })}><Spinner />生成 #{g.id} · {g.status === 'running' ? '进行中' : '排队中'}</span>
        </Skeleton>
      ))}
      {cands && !sorted.length && !pending.length && <Muted size="sm">还没有候选。</Muted>}
      {sorted.map(c => (
        <CandidateCard key={c.id} pid={pid} cand={c} ms={spec?.clip_def?.ms ?? 120} tags={status?.reject_tags ?? []} mutations={m}
          onEdit={() => navigate({ to: '/p/$pid/spec/$sid', params: { pid, sid: String(cell.spec_id) }, search: { edit: c.id } })} />
      ))}
    </ScrollColumn>
  )
}

// --- the four views: whole drawn rows ---------------------------------------------------------------------------------------
function ViewSets({ pid, ch, cell }: { pid: string; ch: CharacterDetail; cell: Cell }) {
  const cm = useCharacterMutations(pid, ch.id)
  const m = useSpecMutations(pid, cell.spec_id)
  const { data: sets } = useViewSets(pid, ch.id, cell.pending_draws > 0)
  const why = blocked(ch, cell)
  const rejectSet = async (cuts: Candidate[]) => {
    const ids = cuts.filter(c => c.status === 'pending').map(c => c.id)
    await Promise.all(ids.map(cid => m.reject.mutateAsync({ cid, reasons: [], quiet: true })))
    m.withUndo(`已淘汰这组（${ids.length} 面）`, () => ids.forEach(cid => m.unreject.mutate(cid)))
  }
  return (
    <ScrollColumn gap="md" className="pr-1" data-testid="cell-candidates">
      <Header title={`四面 · 选中${DIR_SHORT[cell.direction]}`} cell={cell} />
      <Muted size="sm">一次抽出正、左、右、背四面，自动裁切。「采用这组」把四面一起填进矩阵；也可以只采用其中一面。</Muted>
      <DrawBar label="抽四面" unit="组" busy={m.draw.isPending} disabled={!!why} onDraw={(n, engine) => m.draw.mutate({ n, engine })} />
      {why && <Muted size="sm">{why}</Muted>}
      {Array.from({ length: cell.pending_draws }, (_, i) => (
        <Skeleton key={i} className="grid h-24 w-full place-items-center text-xs text-muted-foreground">
          <span className={row('sm', { align: 'center' })}><Spinner />生成中</span>
        </Skeleton>
      ))}
      {sets && !sets.length && !cell.pending_draws && <Muted size="sm">还没有抽过四面。</Muted>}
      {sets?.map((s, i) => {
        const cuts = VIEW_ORDER.map(d => s.views[d]).filter(Boolean)
        const all = cuts.length > 0 && cuts.every(c => c.status === 'approved')
        const dead = cuts.every(c => c.status === 'rejected' || c.status === 'error')
        return (
          <Card key={s.key} size="sm" className={cn(all && 'ring-2 ring-inset ring-pass', dead && 'opacity-50')} data-testid="view-set">
            <CardHeader>
              <CardTitle className={row('sm', { align: 'center' })}>
                第 {sets.length - i} 组
                {s.engine === 'nanobanana' && <Badge variant="outline" className="text-[10px] font-normal">Nano Banana</Badge>}
                {all && <Badge variant="secondary" className="bg-pass/20 text-pass">已采用</Badge>}
              </CardTitle>
            </CardHeader>
            <CardContent className="grid grid-cols-4 gap-2">
              {VIEW_ORDER.map(d => s.views[d]
                ? <ViewCut key={d} pid={pid} cand={s.views[d]} dir={d} active={d === cell.direction} onApprove={() => m.approve.mutate(s.views[d].id)} />
                : <div key={d} />)}
            </CardContent>
            <CardFooter className={row('xs')}>
              <Button size="sm" disabled={all || dead || cm.approveSet.isPending} onClick={() => cm.approveSet.mutate(cuts[0].id)}>
                <CheckIcon data-icon="inline-start" />采用这组
              </Button>
              <Button size="sm" variant="ghost" className="text-fail" disabled={!cuts.some(c => c.status === 'pending')} onClick={() => rejectSet(cuts)}>
                <XIcon data-icon="inline-start" />淘汰这组
              </Button>
            </CardFooter>
          </Card>
        )
      })}
      {sets && sets.length > 0 && <Muted><ImagesIcon className="inline size-3.5" /> 单独一面不满意，可以只采用其余几面，再抽一组补那一面。</Muted>}
    </ScrollColumn>
  )
}

function ViewCut({ pid, cand, dir, active, onApprove }: { pid: string; cand: Candidate; dir: string; active: boolean; onApprove: () => void }) {
  const frames = useFramesById(pid, cand.report ? cand.id : null, 1, frameBust(cand))
  const v = cand.report?.overall
  return (
    <div className={stack('xs', 'center')}>
      <div className={cn('grid h-28 w-full place-items-center overflow-hidden rounded-md bg-stage', active && 'ring-2 ring-inset ring-foreground',
        cand.status === 'approved' && 'ring-2 ring-inset ring-pass', cand.status === 'rejected' && 'opacity-40')}>
        {!cand.report ? <Spinner className="text-white/70" />
          : cand.status === 'error' ? <span className="px-1 text-center text-[10px] text-white/60">转换失败</span>
            : <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={2} className="max-h-full max-w-full" />}
      </div>
      <span className="text-[11px] text-muted-foreground">{DIR_SHORT[dir]}</span>
      {v && cand.status !== 'approved' && <VerdictBadge v={v}>{VERDICT_TEXT[v]}</VerdictBadge>}
      {cand.status === 'approved'
        ? <span className="text-[11px] text-pass">已采用</span>
        : cand.status === 'pending' && (
          <Button size="xs" variant="secondary" onClick={onApprove} aria-label={`只采用${DIR_SHORT[dir]}`}>只用这面</Button>
        )}
    </div>
  )
}

