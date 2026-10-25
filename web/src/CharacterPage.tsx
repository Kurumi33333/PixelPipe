// Character page: the closed loop of handbook §21/§23 — ① character design (bible + design sheet) ② fill the
// matrix ③ review ④ export — plus the asset matrix (clip rows x direction columns).
import { Link } from '@tanstack/react-router'
import { CheckIcon, DicesIcon, InboxIcon, SparklesIcon, UploadIcon, WandSparklesIcon, XIcon } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useMemo, useState } from 'react'
import { useDefaultLayout } from 'react-resizable-panels'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardFooter, CardHeader, CardTitle } from '@/components/ui/card'
import { Field, FieldGroup, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Kbd } from '@/components/ui/kbd'
import { ResizableHandle, ResizablePanel, ResizablePanelGroup } from '@/components/ui/resizable'
import { useIsMobile } from '@/hooks/use-mobile'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'
import { api, CELL_LABEL, DIR_SHORT, type Cell, type CellStatus, type CharacterDetail } from './api'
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
  const designed = (ch.bible_status === 'confirmed' && !!ch.sheet_id) || approved > 0
  const step = !designed ? 1 : approved < total ? (review ? 3 : 2) : 4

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

type SetupTab = 'bible' | 'sheet' | 'fill'

// The three setup cards share one fixed-size slot, so switching never changes the layout. The tab follows the
// current step automatically; the others stay mounted so unsaved typing in 设定 survives a switch.
function SetupTabs({ pid, ch, step }: { pid: string; ch: CharacterDetail; step: number }) {
  const forStep: SetupTab = step === 1 ? (ch.bible_status === 'confirmed' ? 'sheet' : 'bible') : 'fill'
  const [tab, setTab] = useState<SetupTab>(forStep)
  useEffect(() => setTab(forStep), [forStep])
  const done = (t: SetupTab) => (t === 'bible' ? ch.bible_status === 'confirmed' : t === 'sheet' ? !!ch.sheet_id : step === 4)
  const items: [SetupTab, string][] = [['bible', '文字设定'], ['sheet', '设定集'], ['fill', '填满']]
  return (
    <Tabs value={tab} onValueChange={v => setTab(v as SetupTab)} className="min-h-0">
      <TabsList className="w-full shrink-0">
        {items.map(([t, label]) => (
          <TabsTrigger key={t} value={t}>{label}{done(t) && <CheckIcon className="text-pass" />}</TabsTrigger>
        ))}
      </TabsList>
      <TabsContent value="bible" keepMounted className="flex min-h-0 flex-col [&[hidden]]:hidden"><BibleCard pid={pid} ch={ch} /></TabsContent>
      <TabsContent value="sheet" keepMounted className="flex min-h-0 flex-col [&[hidden]]:hidden"><SheetCard pid={pid} ch={ch} /></TabsContent>
      <TabsContent value="fill" keepMounted className="flex min-h-0 flex-col [&[hidden]]:hidden"><FillCard pid={pid} ch={ch} /></TabsContent>
    </Tabs>
  )
}

const STEPS = ['角色设定', '填满资产', '审核', '导出']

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
const lines = (v?: string[]) => (v ?? []).join('\n')
const splitLines = (v: string) => v.split('\n').map(s => s.trim()).filter(Boolean)
const paletteText = (v?: { name: string; hex: string }[]) => (v ?? []).map(c => `${c.name} ${c.hex}`.trim()).join('\n')
const parsePalette = (v: string) => splitLines(v).flatMap(l => {
  const m = l.match(/^(.*?)\s*(#[0-9a-fA-F]{6})$/)
  return m ? [{ name: m[1].trim(), hex: m[2].toUpperCase() }] : []
})

function bibleForm(b: CharacterDetail['bible']) {
  return {
    desc: b.description ?? '', feats: lines(b.key_features), forb: (b.forbidden ?? []).join(', '),
    prop: b.proportions ?? '', outfit: lines(b.outfit), acc: lines(b.accessories), pal: paletteText(b.palette),
  }
}

function BibleCard({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const b = ch.bible
  const [f, setF] = useState(() => bibleForm(b))
  const saved = JSON.stringify(bibleForm(b))
  useEffect(() => setF(bibleForm(b)), [saved]) // eslint-disable-line react-hooks/exhaustive-deps
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLTextAreaElement | HTMLInputElement>) => setF(p => ({ ...p, [k]: e.target.value }))
  const fields = () => ({
    description: f.desc.trim(),
    key_features: splitLines(f.feats),
    forbidden: f.forb.split(/[,，\n]/).map(s => s.trim()).filter(Boolean),
    proportions: f.prop.trim(),
    outfit: splitLines(f.outfit),
    accessories: splitLines(f.acc),
    palette: parsePalette(f.pal),
  })
  const confirmed = ch.bible_status === 'confirmed'
  const dirty = JSON.stringify(f) !== saved
  const confirmNow = () => { if (f.desc.trim() && !m.updateBible.isPending) m.updateBible.mutate({ fields: fields(), confirm: true }) }
  // Agent 补全 replaces the saved draft: don't throw away unsaved typing without asking.
  const draft = () => {
    if (dirty && !window.confirm('有未保存的修改，Agent 补全会覆盖它们。继续吗？')) return
    m.draftBible.mutate()
  }
  // Ctrl/⌘+Enter confirms from inside any of the fields.
  const onFieldKey = (e: React.KeyboardEvent) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); confirmNow() } }
  const swatches = parsePalette(f.pal)

  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle title="设定会写进每次生图的提示词（设定集和所有动作），让设计趋同。只需写想法，其余可由 Agent 补全。">文字设定</CardTitle>
        <CardAction className={row('xs', { align: 'center' })}>
          {dirty && <Badge variant="outline" className="text-warn">未保存</Badge>}
          {confirmed ? <Badge variant="secondary" className="bg-pass/15 text-pass">已确认</Badge> : <Badge variant="outline">草稿</Badge>}
        </CardAction>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')}>
        {b.idea && <p className="truncate rounded-md bg-muted px-2 py-1.5 text-xs text-muted-foreground" title={b.idea}>想法：{b.idea}</p>}
        {ch.roster_source?.source && (
          <details className="rounded-md border px-2 py-1.5 text-xs text-muted-foreground">
            <summary className="cursor-pointer">资产设定集原文</summary>
            <p className="mt-1 whitespace-pre-wrap">{ch.roster_source.source}</p>
          </details>
        )}
        <FieldGroup className="gap-3" onKeyDown={onFieldKey}>
          <Field>
            <FieldLabel htmlFor="bible-desc">描述（风格和关键特征）</FieldLabel>
            <Textarea id="bible-desc" rows={2} value={f.desc} onChange={set('desc')} placeholder="a young academy mage in a blue hooded robe" />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-feats">关键特征（每行一条，每帧都必须一致）</FieldLabel>
            <Textarea id="bible-feats" rows={2} value={f.feats} onChange={set('feats')} />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-prop">身高与比例（如 3 头身、大头短四肢）</FieldLabel>
            <Input id="bible-prop" value={f.prop} onChange={set('prop')} />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-outfit">服装（每行一件：款式、材质、颜色）</FieldLabel>
            <Textarea id="bible-outfit" rows={3} value={f.outfit} onChange={set('outfit')} />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-acc">装饰与道具（每行一件，写明在哪一侧）</FieldLabel>
            <Textarea id="bible-acc" rows={2} value={f.acc} onChange={set('acc')} />
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-pal">调色板（每行：名称 #RRGGBB）</FieldLabel>
            <Textarea id="bible-pal" rows={4} value={f.pal} onChange={set('pal')} />
            {swatches.length > 0 && (
              <div className={row('xs', { wrap: true })} aria-hidden>
                {swatches.map(c => <span key={c.hex + c.name} title={`${c.name} ${c.hex}`} className="size-4 rounded-sm border" style={{ background: c.hex }} />)}
              </div>
            )}
          </Field>
          <Field>
            <FieldLabel htmlFor="bible-forb">禁止出现（逗号分隔）</FieldLabel>
            <Input id="bible-forb" value={f.forb} onChange={set('forb')} />
          </Field>
        </FieldGroup>
      </CardContent>
      <CardFooter className={row('sm', { wrap: true })}>
          <Button variant="secondary" onClick={draft} disabled={m.draftBible.isPending}>
            {m.draftBible.isPending ? <Spinner data-icon="inline-start" /> : <WandSparklesIcon data-icon="inline-start" />}Agent 补全
          </Button>
          <Button variant="ghost" onClick={() => m.updateBible.mutate({ fields: fields(), confirm: false })} disabled={!dirty}>保存</Button>
          <Button onClick={confirmNow} disabled={!f.desc.trim() || (confirmed && !dirty)}>
            <CheckIcon data-icon="inline-start" />确认设定 <Kbd>Ctrl</Kbd><Kbd>↵</Kbd>
          </Button>
      </CardFooter>
    </Card>
  )
}

// --- ① design: sheet (§23) ---------------------------------------------------------------------------
function SheetCard({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [n, setN] = useState(2)
  const [pos, setPos] = useState(ch.bible.sheet_prompt ?? '')
  const [neg, setNeg] = useState(ch.bible.sheet_negative ?? '')
  const saveSheetPrompts = () => {
    if (pos.trim() !== (ch.bible.sheet_prompt ?? '') || neg.trim() !== (ch.bible.sheet_negative ?? ''))
      m.updateBible.mutate({ fields: { sheet_prompt: pos.trim(), sheet_negative: neg.trim() }, confirm: false })
  }
  const ready = ch.bible_status === 'confirmed'
  const shown = ch.sheets.filter(s => s.pick !== 'rejected')
  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle>设定集</CardTitle>
        <CardDescription>出正面 / 左侧 / 右侧 / 背面四视角的设计稿，选定一张后，所有动作都以它为参考。</CardDescription>
        <CardAction>{ch.sheet_id ? <Badge variant="secondary" className="bg-pass/15 text-pass">已定稿</Badge> : null}</CardAction>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')}>
        <div className={row('sm', { align: 'end' })}>
          <Field className="w-24">
            <FieldLabel htmlFor="sheet-n">抽几张</FieldLabel>
            <Input id="sheet-n" type="number" min={1} max={8} value={n} onChange={e => setN(Math.max(1, Math.min(8, +e.target.value || 1)))} />
          </Field>
          <Button onClick={() => m.drawSheets.mutate(n)} disabled={!ready || m.drawSheets.isPending}>
            <DicesIcon data-icon="inline-start" />抽设定集（{n} 张）
          </Button>
        </div>
        <Field>
          <FieldLabel htmlFor="sheet-pos">正向提示词</FieldLabel>
          <Textarea id="sheet-pos" rows={3} value={pos} onChange={e => setPos(e.target.value)} onBlur={saveSheetPrompts}
            placeholder={ch.roster_source?.source || ch.bible.idea || '留空则直接用世界观里这个角色的描述'} />
          <Muted size="sm">留空就把世界观里这个角色的描述原样交给模型，不另加外观设定。</Muted>
        </Field>
        <Field>
          <FieldLabel htmlFor="sheet-neg">负向提示词（可留空）</FieldLabel>
          <Input id="sheet-neg" value={neg} onChange={e => setNeg(e.target.value)} onBlur={saveSheetPrompts} />
        </Field>
        {!ready && <Muted>先确认角色设定。</Muted>}
        {shown.map(s => (
          <figure key={s.id} data-testid="sheet-item" data-pick={s.pick}
            className={cn(stack('sm'), 'rounded-lg border p-1.5', s.pick === 'approved' && 'border-pass/60')}>
            {s.status === 'done'
              ? <a href={api.sheetImage(pid, s.id)} target="_blank" rel="noreferrer" title="点击看原图">
                  <img src={api.sheetImage(pid, s.id)} alt={`设定集 #${s.id}`} className="pixel w-full rounded-md bg-stage" />
                </a>
              : s.status === 'queued' || s.status === 'running'
                ? <div className="grid aspect-[3/2] place-items-center rounded-md bg-stage"><Spinner className="text-white/70" /></div>
                : <p className="rounded-md bg-fail/10 p-2 text-xs text-fail">生成失败{s.error ? `：${s.error}` : ''}</p>}
            {s.status === 'done' && (
              <figcaption className={row('sm', { align: 'center' })}>
                {s.pick === 'approved'
                  ? <Badge variant="secondary" className="bg-pass/15 text-pass">已定稿</Badge>
                  : <Button size="sm" onClick={() => m.approveSheet.mutate(s.id)} disabled={m.approveSheet.isPending}><CheckIcon data-icon="inline-start" />定稿</Button>}
                <Button size="sm" variant="ghost" className="text-fail" onClick={() => m.rejectSheet.mutate(s.id)}><XIcon data-icon="inline-start" />淘汰</Button>
              </figcaption>
            )}
          </figure>
        ))}
      </CardContent>
    </Card>
  )
}

// --- ② fill --------------------------------------------------------------------------------------
function FillCard({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [perCell, setPerCell] = useState(ch.draws_per_cell)
  const open = ch.cells.filter(c => c.status === 'empty' || c.status === 'rework').length
  const draws = open * perCell
  const complete = ch.progress.approved === ch.progress.total && ch.progress.total > 0
  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle>一键填满</CardTitle>
        <CardDescription>Agent 按模板逐格抽卡，Gate 自动筛掉不合格的，结果进入审核收件箱。已采用、待审或生成中的格子会跳过。</CardDescription>
      </CardHeader>
      <CardContent className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')}>
        {complete && <p className={cn(row('xs', { align: 'center' }), 'text-sm text-pass')}><CheckIcon className="size-4" />所有格子都已采用，可以导出。</p>}
        {!complete && open === 0 && <Muted size="sm">没有需要抽卡的格子：剩下的在待审或生成中。</Muted>}
        {open > 0 && <>
        <div className={row('sm', { align: 'end' })}>
          <Field className="w-24">
            <FieldLabel htmlFor="per-cell">每格抽</FieldLabel>
            <Input id="per-cell" type="number" min={1} max={8} value={perCell} onChange={e => setPerCell(Math.max(1, Math.min(8, +e.target.value || 1)))} />
          </Field>
          <Button onClick={() => m.fill.mutate({ per_cell: perCell })} disabled={!open || m.fill.isPending || ch.bible_status !== 'confirmed'}>
            <SparklesIcon data-icon="inline-start" />填满 {open} 格（{draws} 张）
          </Button>
        </div>
        <Muted>
          预计约 {draws} 分钟、约 {Math.max(1, Math.round(draws / 20))}% 周额度（按每 1% 约 20 张估算）。
          {!ch.sheet_id && ' 建议先定稿设定集。'}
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
