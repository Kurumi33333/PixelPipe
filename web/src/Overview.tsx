import { Link } from '@tanstack/react-router'
import { CheckIcon, ChevronDownIcon, InboxIcon, MinusIcon, UploadIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Field, FieldDescription, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { cn } from '@/lib/utils'
import { useShelves } from '@/components/nav-characters'
import { api, CATEGORY_LABEL, type AssetCategory, type CharacterSummary } from './api'
import { useCharacters, useProject, useProjectMutations } from './queries'

const DEFAULT_UNITY = 'D:\\Code_project\\PixelPipe\\game\\EchoDemo\\Assets\\Echo\\Characters'

/** Project landing page: every character as a card (thumbnail, progress, to review), then Unity export and the art spec. */
export function Overview({ pid }: { pid: string }) {
  const { data: cfg } = useProject(pid)
  const { data: chars } = useCharacters(pid)

  if (!cfg || !chars) return <Skeleton className="h-64 w-full max-w-5xl" />
  const approved = chars.reduce((n, c) => n + c.progress.approved, 0)
  const total = chars.reduce((n, c) => n + c.progress.total, 0)
  const review = chars.reduce((n, c) => n + c.progress.review, 0)

  return (
    <div className="flex max-w-6xl flex-col gap-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div className="flex flex-col gap-1">
          <h1 className="text-xl font-semibold">{cfg.name}</h1>
          <p className="text-sm text-muted-foreground">
            {chars.length} 个资产 · 已采用 {approved}/{total} 格{review > 0 && <> · <span className="text-warn">待审 {review}</span></>}
          </p>
        </div>
        <div className="flex gap-2">
          {review > 0 && (
            <Button variant="secondary" render={<Link to="/p/$pid/review" params={{ pid }} />} nativeButton={false}>
              <InboxIcon data-icon="inline-start" />去审核（{review}）
            </Button>
          )}
          <Button variant="secondary" render={<a href="#export" />} nativeButton={false}>
            <UploadIcon data-icon="inline-start" />导出到 Unity
          </Button>
        </div>
      </div>

      <CharacterGrid pid={pid} chars={chars} />
      <ExportCard pid={pid} />
      <SpecCard pid={pid} />
    </div>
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
  if (!chars.length) return <p className="text-sm text-muted-foreground">还没有资产。先到「资产设定集」里让 Agent 列出资产、审核后落库，再从设定集创建。</p>
  return (
    <div className="flex flex-col gap-5">
      {shelves.map(([cat, list]) => (
        <section key={cat} className="flex flex-col gap-2" aria-label={CATEGORY_LABEL[cat]}>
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
        className={cn('flex flex-col gap-2 rounded-lg border bg-card p-2 transition-colors hover:bg-accent', done && 'border-pass/50')}>
        <div className="relative grid h-28 place-items-center overflow-hidden rounded-md bg-stage">
          {c.thumb_candidate_id
            ? <img src={api.file(pid, c.thumb_candidate_id, 'preview.gif')} alt="" loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
            : c.sheet_id
              ? <img src={api.sheetImage(pid, c.sheet_id)} alt="" loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
              : <span className="text-xs text-white/40">未生成</span>}
        </div>
        <div className="flex min-w-0 flex-col gap-1.5 px-0.5">
          <span className="truncate text-sm font-medium" title={c.name}>{c.name}</span>
          <div className="h-1 overflow-hidden rounded-full bg-muted" aria-hidden>
            <div className="h-full rounded-full bg-pass" style={{ width: `${total ? (approved / total) * 100 : 0}%` }} />
          </div>
          <div className="flex items-center gap-2 text-xs text-muted-foreground">
            <span className={cn('tabular-nums', done && 'text-pass')}>{approved}/{total}</span>
            {review > 0 && <span className="text-warn">待审 {review}</span>}
            {drawing > 0 && <span className="text-primary">生成中 {drawing}</span>}
          </div>
        </div>
      </Link>
    </li>
  )
}

// --- export --------------------------------------------------------------------------------------
function ExportCard({ pid }: { pid: string }) {
  const { exportUnity } = useProjectMutations(pid)
  const key = `pp.unityDir.${pid}`
  const [dir, setDir] = useState(() => {
    try { return localStorage.getItem(key) || DEFAULT_UNITY } catch { return DEFAULT_UNITY }
  })
  const doExport = () => {
    try { localStorage.setItem(key, dir) } catch { /* private mode */ }
    exportUnity.mutate(dir)
  }
  return (
    <Card id="export" className="max-w-3xl scroll-mt-20">
      <CardHeader>
        <CardTitle>导出到 Unity</CardTitle>
        <CardDescription>把已采用的资产写成 PNG + .pixelpipe.json，由 com.pixelpipe.importer 自动切片并生成动画</CardDescription>
      </CardHeader>
      <CardContent className="flex flex-col gap-3">
        <Field>
          <FieldLabel htmlFor="unity-dir">Unity 项目里的 Assets 目录</FieldLabel>
          <div className="flex gap-2">
            <Input id="unity-dir" value={dir} onChange={e => setDir(e.target.value)} onKeyDown={e => { if (e.key === 'Enter' && dir && !exportUnity.isPending) doExport() }} />
            <Button onClick={doExport} disabled={!dir || exportUnity.isPending}>
              <UploadIcon data-icon="inline-start" />导出
            </Button>
          </div>
          <FieldDescription>每个角色一个子目录，已有的同名片段会被覆盖。路径会记在这台浏览器里。</FieldDescription>
        </Field>
        {exportUnity.data && (
          <ul className="flex max-h-48 flex-col gap-1 overflow-y-auto text-xs">
            {exportUnity.data.written.length === 0 && <li className="text-muted-foreground">还没有已采用的资产。</li>}
            {exportUnity.data.written.map(w => (
              <li key={w} className="flex items-center gap-1.5 text-pass"><CheckIcon className="size-3.5" />{w}</li>
            ))}
            {exportUnity.data.skipped.map(s => (
              <li key={s} className="flex items-center gap-1.5 text-muted-foreground"><MinusIcon className="size-3.5" />跳过（不是工作台格式）：{s}</li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  )
}

// --- art spec (collapsed) ------------------------------------------------------------------------
function SpecCard({ pid }: { pid: string }) {
  const { data: cfg } = useProject(pid)
  if (!cfg) return null
  const rows: [string, string][] = [
    ['风格词', cfg.art.style_tags],
    ['格子 / PPU', `${cfg.art.tile_px}px / ${cfg.art.ppu}`],
    ['调色板', `${cfg.art.palette_colors} 色`],
    ['背景色 / 默认布局', `${cfg.generation.chroma_key} / ${cfg.generation.sheet_layout.join('×')}`],
    ...Object.entries(cfg.classes).map(([k, c]): [string, string] => [
      k,
      [c.cell && `帧格 ${c.cell.join('×')}`, c.native_height_px && `身高 ${c.native_height_px.join('–')}px`, c.pivot].filter(Boolean).join(' · '),
    ]),
  ]
  return (
    <Collapsible className="max-w-3xl rounded-lg border">
      <CollapsibleTrigger className="group flex w-full items-center gap-2 px-4 py-3 text-left text-sm font-medium hover:bg-accent/50">
        <ChevronDownIcon className="size-4 -rotate-90 text-muted-foreground transition-transform group-data-[panel-open]:rotate-0" />
        美术规格
        <span className="text-xs font-normal text-muted-foreground">来自 projects/{pid}/project.json</span>
      </CollapsibleTrigger>
      <CollapsibleContent>
        <dl className="grid grid-cols-[10rem_1fr] gap-x-4 gap-y-1.5 px-4 pb-4 text-xs">
          {rows.map(([k, v]) => (
            <div key={k} className="contents">
              <dt className="text-muted-foreground">{k}</dt>
              <dd>{v || '—'}</dd>
            </div>
          ))}
        </dl>
      </CollapsibleContent>
    </Collapsible>
  )
}
