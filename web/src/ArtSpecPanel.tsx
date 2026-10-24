import { ChevronDownIcon } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { useProject } from './queries'

const BOX = 88   // px: the largest class cell is drawn at this size, the rest in proportion

/** Prerequisite of the roster (handbook §50): the project's art spec drawn instead of listed - style, tile and sheet grid,
 *  palette, chroma key, and each asset class's frame cell with its native height range. Read-only, from project.json. */
export function ArtSpecPanel({ pid }: { pid: string }) {
  const { data: cfg } = useProject(pid)
  if (!cfg) return null
  const { art, generation: gen } = cfg
  const [cols, rows] = gen.sheet_layout
  const classes = Object.entries(cfg.classes).filter(([, c]) => c.cell)
  const maxCell = Math.max(1, ...classes.flatMap(([, c]) => c.cell!))
  const tags = art.style_tags.split(',').map(t => t.trim()).filter(Boolean)
  return (
    <Collapsible defaultOpen className="rounded-lg border" data-testid="art-spec">
      <CollapsibleTrigger className="group flex w-full items-center gap-2 px-4 py-3 text-left text-sm font-medium hover:bg-accent/50">
        <ChevronDownIcon className="size-4 -rotate-90 text-muted-foreground transition-transform group-data-[panel-open]:rotate-0" />
        前置条件 · 美术规格
        <span className="text-xs font-normal text-muted-foreground">所有资产都按它来画；来自 projects/{pid}/project.json</span>
      </CollapsibleTrigger>
      <CollapsibleContent className="flex flex-col gap-4 px-4 pb-4">
        <div className="flex flex-wrap gap-1.5" aria-label="风格词">
          {tags.map(t => <Badge key={t} variant="secondary">{t}</Badge>)}
        </div>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Tile title="像素格" note={`${art.tile_px}px 一格 · ${art.ppu} 像素 = 1 个 Unity 单位`}>
            <div className="grid size-16 place-items-center border border-dashed border-foreground/40 bg-stage text-[10px] text-white/60">{art.tile_px}</div>
          </Tile>
          <Tile title="调色板" note={`最多 ${art.palette_colors} 色（场景道具 20、贴花 16）`}>
            <div className="grid w-24 grid-cols-8 gap-0.5" aria-hidden>
              {Array.from({ length: art.palette_colors }, (_, i) => <span key={i} className="aspect-square rounded-[2px] bg-foreground/25" />)}
            </div>
          </Tile>
          <Tile title="背景色" note={`${gen.chroma_key} · 生成时铺底，转换时抠掉`}>
            <span className="size-16 rounded-md border" style={{ background: gen.chroma_key }} />
          </Tile>
          <Tile title="动画表布局" note={`${cols}×${rows} 格，一张图 ${cols * rows} 帧`}>
            <div className="grid w-24 gap-0.5" style={{ gridTemplateColumns: `repeat(${cols}, 1fr)` }} aria-hidden>
              {Array.from({ length: cols * rows }, (_, i) => <span key={i} className="grid aspect-square place-items-center rounded-[2px] bg-foreground/15 text-[9px] tabular-nums text-muted-foreground">{i + 1}</span>)}
            </div>
          </Tile>
        </div>
        <section className="flex flex-col gap-2" aria-label="资产类别的帧格">
          <h3 className="text-xs font-medium text-muted-foreground">各类资产的帧格（浅色是帧格，深色是身高范围，按同一比例）</h3>
          <ul className="flex flex-wrap items-end gap-4">
            {classes.map(([name, c]) => {
              const [w, h] = c.cell!
              const [lo, hi] = c.native_height_px ?? [0, 0]
              return (
                <li key={name} className="flex flex-col items-center gap-1 text-center">
                  <div className="relative flex items-end justify-center rounded-[3px] border border-dashed bg-muted/40"
                    style={{ width: Math.max(8, (w / maxCell) * BOX), height: Math.max(8, (h / maxCell) * BOX) }}
                    title={`${name}：帧格 ${w}×${h}${hi ? `，身高 ${lo}–${hi}px` : ''}`}>
                    {hi > 0 && <span className="w-1/3 rounded-t-[2px] bg-primary/60" style={{ height: `${Math.min(100, (hi / h) * 100)}%` }} />}
                  </div>
                  <span className="text-[11px] leading-tight">{name}</span>
                  <span className="text-[10px] tabular-nums leading-tight text-muted-foreground">{w}×{h}{hi > 0 && ` · ${lo}–${hi}px`}</span>
                </li>
              )
            })}
          </ul>
        </section>
      </CollapsibleContent>
    </Collapsible>
  )
}

function Tile({ title, note, children }: { title: string; note: string; children: React.ReactNode }) {
  return (
    <div className="flex items-center gap-3 rounded-md border bg-card p-3">
      <div className="grid min-w-24 place-items-center">{children}</div>
      <div className="flex min-w-0 flex-col gap-0.5">
        <span className="text-xs font-medium">{title}</span>
        <span className="text-[11px] text-muted-foreground">{note}</span>
      </div>
    </div>
  )
}
