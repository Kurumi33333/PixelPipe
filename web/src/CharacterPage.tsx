// Character page: the closed loop of handbook §21 — ① bible ② identity anchor ③ fill the
// matrix ④ review ⑤ export — plus the asset matrix (clip rows x direction columns).
import { Link } from '@tanstack/react-router'
import { AnchorIcon, CheckIcon, DicesIcon, InboxIcon, SparklesIcon, UploadIcon, WandSparklesIcon } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useMemo, useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Field, FieldDescription, FieldGroup, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Kbd } from '@/components/ui/kbd'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { Page, PageBody, PageHead, Pane } from '@/components/page'
import { cn } from '@/lib/utils'
import { CELL_LABEL, DIR_SHORT, type Cell, type CellStatus, type CharacterDetail } from './api'
import { PixelPlayer, useFramesById } from './pixel'
import { useCharacter, useCharacterMutations } from './queries'

const DIR_ORDER = ['s', 'n', 'e', 'w']

export function CharacterPage({ pid, cid }: { pid: string; cid: string }) {
  const { data: ch } = useCharacter(pid, cid)
  if (!ch) return <PageBody><Skeleton className="h-96 w-full max-w-5xl" /></PageBody>

  const { approved, total, review, drawing } = ch.progress
  const anchorCell = ch.anchor_slot && ch.cells.find(c => c.clip === ch.anchor_slot!.clip && c.direction === ch.anchor_slot!.direction)
  const step = ch.bible_status !== 'confirmed' ? 1 : !ch.anchor_candidate_id ? 2 : approved < total ? (review ? 4 : 3) : 5

  return (
    <Page>
      <PageHead>
        <div className="flex flex-wrap items-end justify-between gap-4">
          <div className="flex flex-col gap-1">
            <h1 className="flex items-center gap-2 text-xl font-semibold">
              {ch.name}
              {ch.template_label && <Badge variant="secondary">{ch.template_label}</Badge>}
            </h1>
            <p className="text-sm text-muted-foreground">
              已采用 {approved} / {total}{review ? ` · 待审 ${review}` : ''}{drawing ? ` · 生成中 ${drawing}` : ''}
            </p>
          </div>
          <div className="h-2 w-72 overflow-hidden rounded-full bg-muted" role="progressbar" aria-label="资产完成度"
            aria-valuemin={0} aria-valuemax={total} aria-valuenow={approved}>
            <div className="h-full rounded-full bg-pass transition-[width]" style={{ width: `${total ? (approved / total) * 100 : 0}%` }} />
          </div>
        </div>
        <Steps step={step} />
      </PageHead>

      {/* Wide screens: matrix and the step cards scroll independently, so the current step stays in view. */}
      <PageBody className="flex flex-col gap-5 lg:grid lg:grid-cols-[minmax(0,1fr)_360px] lg:gap-0 lg:overflow-hidden lg:p-0">
        <Pane className="lg:py-6 lg:pr-3 lg:pl-6 max-lg:overflow-visible">
          <Matrix pid={pid} ch={ch} />
        </Pane>
        <Pane className="flex flex-col gap-5 lg:py-6 lg:pr-6 lg:pl-3 max-lg:overflow-visible [&>*]:shrink-0">
          <BibleCard pid={pid} ch={ch} active={step === 1} />
          <AnchorCard pid={pid} ch={ch} cell={anchorCell ?? null} active={step === 2} />
          <FillCard pid={pid} ch={ch} active={step === 3 || step === 4} />
        </Pane>
      </PageBody>
    </Page>
  )
}

const STEPS = ['确认设定', '选身份锚', '填满资产', '审核', '导出']

function Steps({ step }: { step: number }) {
  return (
    <ol className="flex flex-wrap items-center gap-2 text-sm" aria-label="流程">
      {STEPS.map((s, i) => {
        const n = i + 1
        const state = n < step ? 'done' : n === step ? 'now' : 'todo'
        return (
          <li key={s} className="flex items-center gap-2" aria-current={state === 'now' ? 'step' : undefined}>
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

// --- ① bible ------------------------------------------------------------------------------------
function BibleCard({ pid, ch, active }: { pid: string; ch: CharacterDetail; active: boolean }) {
  const m = useCharacterMutations(pid, ch.id)
  const b = ch.bible
  const [desc, setDesc] = useState(b.description ?? '')
  const [feats, setFeats] = useState((b.key_features ?? []).join('\n'))
  const [forb, setForb] = useState((b.forbidden ?? []).join(', '))
  useEffect(() => {
    setDesc(b.description ?? ''); setFeats((b.key_features ?? []).join('\n')); setForb((b.forbidden ?? []).join(', '))
  }, [b.description, b.key_features, b.forbidden])
  const fields = () => ({
    description: desc.trim(),
    key_features: feats.split('\n').map(s => s.trim()).filter(Boolean),
    forbidden: forb.split(/[,，\n]/).map(s => s.trim()).filter(Boolean),
  })
  const confirmed = ch.bible_status === 'confirmed'
  const dirty = desc.trim() !== (b.description ?? '').trim()
    || feats !== (b.key_features ?? []).join('\n')
    || forb !== (b.forbidden ?? []).join(', ')
  const confirmNow = () => { if (desc.trim() && !m.updateBible.isPending) m.updateBible.mutate({ fields: fields(), confirm: true }) }
  // Agent 补全 replaces the saved draft: don't throw away unsaved typing without asking.
  const draft = () => {
    if (dirty && !window.confirm('有未保存的修改，Agent 补全会覆盖它们。继续吗？')) return
    m.draftBible.mutate()
  }
  // Ctrl/⌘+Enter confirms from inside any of the fields.
  const onFieldKey = (e: React.KeyboardEvent) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); confirmNow() } }

  return (
    <Card className={cn(active && 'ring-2 ring-primary')}>
      <CardHeader>
        <CardTitle>① 角色设定</CardTitle>
        <CardDescription>每次生图都会带上这段设定。只写风格和关键特征，不写像素尺寸。</CardDescription>
        <CardAction className="flex items-center gap-1">
          {dirty && <Badge variant="outline" className="text-warn">未保存</Badge>}
          {confirmed ? <Badge variant="secondary" className="bg-pass/15 text-pass">已确认</Badge> : <Badge variant="outline">草稿</Badge>}
        </CardAction>
      </CardHeader>
      <CardContent className="flex flex-col gap-3">
        {b.idea && <p className="rounded-md bg-muted px-2 py-1.5 text-xs text-muted-foreground">想法：{b.idea}</p>}
        <FieldGroup className="gap-3" onKeyDown={onFieldKey}>
          <Field>
            <FieldLabel htmlFor="bible-desc">描述</FieldLabel>
            <Textarea id="bible-desc" rows={2} value={desc} onChange={e => setDesc(e.target.value)} placeholder="a young academy mage in a blue hooded robe" />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-feats">关键特征（每行一条，每帧都必须一致）</FieldLabel>
            <Textarea id="bible-feats" rows={3} value={feats} onChange={e => setFeats(e.target.value)} />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-forb">禁止出现</FieldLabel>
            <Input id="bible-forb" value={forb} onChange={e => setForb(e.target.value)} />
            <FieldDescription>用逗号分隔</FieldDescription>
          </Field>
        </FieldGroup>
        <div className="flex flex-wrap gap-2">
          <Button variant="secondary" onClick={draft} disabled={m.draftBible.isPending}>
            {m.draftBible.isPending ? <Spinner data-icon="inline-start" /> : <WandSparklesIcon data-icon="inline-start" />}Agent 补全
          </Button>
          <Button variant="ghost" onClick={() => m.updateBible.mutate({ fields: fields(), confirm: false })} disabled={!dirty}>保存</Button>
          <Button onClick={confirmNow} disabled={!desc.trim() || (confirmed && !dirty)}>
            <CheckIcon data-icon="inline-start" />确认设定 <Kbd>Ctrl</Kbd><Kbd>↵</Kbd>
          </Button>
        </div>
      </CardContent>
    </Card>
  )
}

// --- ② identity anchor ---------------------------------------------------------------------------
function AnchorCard({ pid, ch, cell, active }: { pid: string; ch: CharacterDetail; cell: Cell | null; active: boolean }) {
  const m = useCharacterMutations(pid, ch.id)
  if (!cell) return null
  const label = `${ch.clip_labels[cell.clip] ?? cell.clip} · ${DIR_SHORT[cell.direction]}`
  const approvedId = cell.status === 'approved' ? cell.show_candidate?.id : undefined
  return (
    <Card className={cn(active && 'ring-2 ring-primary')}>
      <CardHeader>
        <CardTitle>② 身份锚</CardTitle>
        <CardDescription>先抽「{label}」，选出最像这个角色的一张，作为其他动作的比例和外观基准。</CardDescription>
        <CardAction>{ch.anchor_candidate_id ? <Badge variant="secondary" className="bg-pass/15 text-pass">已选定</Badge> : null}</CardAction>
      </CardHeader>
      <CardContent className="flex flex-wrap gap-2">
        {cell.status === 'empty' || cell.status === 'rework' ? (
          <Button onClick={() => m.fill.mutate({ only_anchor: true })} disabled={ch.bible_status !== 'confirmed' || m.fill.isPending}>
            <DicesIcon data-icon="inline-start" />抽身份锚（{ch.draws_per_cell} 张）
          </Button>
        ) : cell.status === 'drawing' ? (
          <span className="flex items-center gap-2 text-sm text-muted-foreground"><Spinner />生成中…</span>
        ) : null}
        {cell.status === 'review' && (
          <Button render={<Link to="/p/$pid/spec/$sid" params={{ pid, sid: String(cell.spec_id) }} />} nativeButton={false}>
            <InboxIcon data-icon="inline-start" />去挑选（{cell.to_review} 张待审）
          </Button>
        )}
        {approvedId && !cell.is_anchor && (
          <Button variant="secondary" onClick={() => m.setAnchor.mutate(approvedId)}><AnchorIcon data-icon="inline-start" />用已采用的这张作身份锚</Button>
        )}
        {ch.bible_status !== 'confirmed' && <p className="text-xs text-muted-foreground">先确认角色设定。</p>}
      </CardContent>
    </Card>
  )
}

// --- ③ fill --------------------------------------------------------------------------------------
function FillCard({ pid, ch, active }: { pid: string; ch: CharacterDetail; active: boolean }) {
  const m = useCharacterMutations(pid, ch.id)
  const [perCell, setPerCell] = useState(ch.draws_per_cell)
  const open = ch.cells.filter(c => c.status === 'empty' || c.status === 'rework').length
  const draws = open * perCell
  return (
    <Card className={cn(active && 'ring-2 ring-primary')}>
      <CardHeader>
        <CardTitle>③ 一键填满</CardTitle>
        <CardDescription>Agent 按模板逐格抽卡，Gate 自动筛掉不合格的，结果进入审核收件箱。已采用、待审或生成中的格子会跳过。</CardDescription>
      </CardHeader>
      <CardContent className="flex flex-col gap-3">
        <div className="flex items-end gap-2">
          <Field className="w-24">
            <FieldLabel htmlFor="per-cell">每格抽</FieldLabel>
            <Input id="per-cell" type="number" min={1} max={8} value={perCell} onChange={e => setPerCell(Math.max(1, Math.min(8, +e.target.value || 1)))} />
          </Field>
          <Button onClick={() => m.fill.mutate({ per_cell: perCell })} disabled={!open || m.fill.isPending || ch.bible_status !== 'confirmed'}>
            <SparklesIcon data-icon="inline-start" />填满 {open} 格（{draws} 张）
          </Button>
        </div>
        <p className="text-xs text-muted-foreground">
          {ch.bible_status !== 'confirmed'
            ? '先确认角色设定。'
            : !open
              ? '没有需要抽卡的格子：都已采用、待审或正在生成。'
              : <>预计约 {draws} 分钟、约 {Math.max(1, Math.round(draws / 20))}% 周额度（按每 1% 约 20 张估算）。{!ch.anchor_candidate_id && ' 建议先选好身份锚。'}</>}
        </p>
        {ch.progress.review > 0 && (
          <Button variant="secondary" render={<Link to="/p/$pid/review" params={{ pid }} />} nativeButton={false}>
            <InboxIcon data-icon="inline-start" />④ 去审核（{ch.progress.review} 张）
          </Button>
        )}
        {ch.progress.approved === ch.progress.total && ch.progress.total > 0 && (
          <Button render={<Link to="/p/$pid" params={{ pid }} hash="export" />} nativeButton={false}>
            <UploadIcon data-icon="inline-start" />⑤ 导出到 Unity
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
    <Card>
      <CardHeader>
        <CardTitle>资产矩阵</CardTitle>
        <CardDescription>行是动作，列是方向。点格子查看候选和帧序。</CardDescription>
      </CardHeader>
      <CardContent className="overflow-x-auto">
        <table className="w-full border-separate border-spacing-2" data-testid="asset-matrix">
          <thead>
            <tr>
              <th className="w-24" />
              {dirs.map(d => <th key={d} className="text-xs font-normal text-muted-foreground">{DIR_SHORT[d]}</th>)}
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
        className={cn('flex w-[104px] flex-col items-center gap-1 rounded-lg border p-1.5 transition-colors hover:bg-accent', cell.status === 'approved' && 'border-pass/60')}>
        <div className="grid h-[100px] w-full place-items-center rounded-md bg-stage">
          {sc?.play_order && frames.length
            ? <PixelPlayer frames={frames} order={sc.play_order} ms={140} zoom={1} />
            : cell.status === 'drawing' ? <Spinner className="text-white/70" /> : <span className="text-[11px] text-white/40">—</span>}
        </div>
        <span className={cn('flex w-full items-center justify-center gap-1 rounded px-1 py-0.5 text-[11px]', STATUS_CLS[cell.status])}>
          {cell.is_anchor && <AnchorIcon className="size-3" />}
          {CELL_LABEL[cell.status]}
          {cell.status === 'review' && ` ${cell.to_review}`}
          {cell.status === 'drawing' && cell.pending_draws ? ` ${cell.pending_draws}` : ''}
        </span>
      </Link>
    </motion.div>
  )
}
