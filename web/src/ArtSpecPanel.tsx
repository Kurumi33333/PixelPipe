import { useProject } from './queries'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** Chinese names for the asset classes and style words in project.json (shown as-is when not listed). */
const CLASS_NAME: Record<string, string> = {
  humanoid_adult: '成人', humanoid_child: '儿童', humanoid_elder: '老人', creature_small: '小型生物', creature_medium: '中型生物',
  creature_large: '大型生物', flying: '飞行生物', echo_entity: '回响体', vfx: '特效', env_prop: '场景道具', env_prop_large: '大型道具', env_decal: '贴花',
}
const STYLE_WORD: Record<string, string> = {
  'semi-chibi pixel art': '半 Q 版像素画', cute: '可爱', 'slightly big head but not super-deformed': '头略大，但不夸张变形',
  'crisp hard-edged pixels': '像素边缘清晰利落', 'limited palette': '颜色数量受限', 'dark 1px outline': '深色 1 像素描边', 'no anti-aliasing': '不做抗锯齿（无模糊过渡）',
}
const viewText = (v?: string) => (v?.includes('three-quarter top-down')
  ? '斜俯视，像经典 16 位 RPG：镜头略高于角色，能看到头顶和肩膀，角色直立站在地上。不是纯侧视，不是正俯视，也不是等距。'
  : v || '')

const CHART_H = 190   // px for the tallest height range in the lineup

/** Step 1 of the roster (handbook §50): the project's art rules in plain words, plus a height lineup that shows how big each kind
 *  of asset is next to the others and next to the 32px tile grid. Read-only, from project.json. */
export function ArtSpecPanel({ pid }: { pid: string }) {
  const { data: cfg } = useProject(pid)
  if (!cfg) return null
  const { art, generation: gen } = cfg
  const [cols, rows] = gen.sheet_layout
  const tile = art.tile_px
  // classes with the same frame cell and height share one bar (all people are locked to the same size)
  const groups = new Map<string, { names: string[]; range: [number, number] }>()
  for (const [name, c] of Object.entries(cfg.classes)) {
    if (!c.native_height_px) continue
    const key = `${c.cell?.join('x')}:${c.native_height_px.join('-')}`
    const g = groups.get(key) ?? { names: [], range: c.native_height_px }
    g.names.push(CLASS_NAME[name] ?? name)
    groups.set(key, g)
  }
  const sized = [...groups.values()]
  const top = Math.max(1, ...sized.map(g => g.range[1]))
  const k = CHART_H / top
  const styleList = art.style_tags.split(',').map(t => t.trim()).filter(Boolean)
  return (
    <div className={stack('lg')} data-testid="art-spec">
      <section className={stack('sm')}>
        <h3 className="text-sm font-medium">这套资产长什么样</h3>
        <ul className={cn(stack('xs'), 'text-sm')}>
          {styleList.map(t => <li key={t} className={row('sm')}><span className="text-muted-foreground">·</span>{STYLE_WORD[t] ?? t}</li>)}
          {art.view && <li className={row('sm')}><span className="text-muted-foreground">·</span><span><b className="font-medium">视角：</b>{viewText(art.view)}</span></li>}
        </ul>
      </section>

      <section className={stack('sm')}>
        <h3 className="text-sm font-medium">一个资产有多大</h3>
        <Muted>
          下图把各类资产的身高范围摆在一起比较；横线是格子线，相邻两条之间是 1 格（{tile} 像素）。柱子亮的部分是这一类最矮的身高，暗的部分延伸到最高，也就是身高的范围。
          在 Unity 里 {art.ppu} 像素 = 1 个单位，所以 1 格 = 1 个单位。
        </Muted>
        <div className="overflow-x-auto pb-1">
          <div className={cn(row('md', { align: 'end' }), 'relative min-w-max border-b px-2 pt-2')} style={{ height: CHART_H + 56 }}>
            {Array.from({ length: Math.floor(top / tile) }, (_, i) => (
              <span key={i} className="pointer-events-none absolute inset-x-0 border-t border-dashed border-foreground/10"
                style={{ bottom: 56 + (i + 1) * tile * k }}>
                <span className="absolute left-0 -translate-y-full text-[9px] tabular-nums text-muted-foreground">{i + 1} 格</span>
              </span>
            ))}
            {sized.map(({ names, range: [lo, hi] }) => {
              const label = names.length > 2 ? '人形角色' : names.join('、')
              return (
                <div key={names.join()} className={cn(stack('xs', 'center'), 'relative z-10 w-[4.5rem] justify-end')} title={`${names.join('、')}：${lo}–${hi} 像素`}>
                  <div className="relative w-8 overflow-hidden rounded-t-[3px] bg-primary/20" style={{ height: hi * k }}>
                    <span className="absolute inset-x-0 bottom-0 bg-primary/70" style={{ height: lo * k }} />
                  </div>
                  <div className="flex h-12 flex-col items-center text-center">
                    <span className="text-xs leading-tight">{label}</span>
                    <span className="text-[10px] tabular-nums leading-tight text-muted-foreground">{lo}–{hi} px</span>
                    <span className="text-[10px] tabular-nums leading-tight text-muted-foreground">{+(lo / tile).toFixed(1)}–{+(hi / tile).toFixed(1)} 格</span>
                  </div>
                </div>
              )
            })}
          </div>
        </div>
      </section>

            <Muted>人形角色（成人、儿童、老人）统一锁定 64×64 的帧格、52–58 像素高，不做高度差异；人物之间靠造型、服饰和胖瘦来区分。</Muted>

<section className={stack('sm')}>
        <h3 className="text-sm font-medium">出图的规则</h3>
        <ul className={cn(stack('sm'), 'text-sm')}>
          <Rule label="动画表">一张图 {cols * rows} 帧，{cols} 列 × {rows} 行，按从左到右、从上到下的顺序排列。
            <span className="ml-2 inline-grid align-middle" style={{ gridTemplateColumns: `repeat(${cols}, 1.1rem)`, gap: 2 }} aria-hidden>
              {Array.from({ length: cols * rows }, (_, i) => <span key={i} className="grid h-4 place-items-center rounded-[2px] bg-muted text-[9px] tabular-nums text-muted-foreground">{i + 1}</span>)}
            </span>
          </Rule>
          <Rule label="背景色">
            生成时整张图铺一层
            <span className="mx-1.5 inline-flex items-center gap-1 align-middle"><span className="inline-block size-4 rounded-sm border" style={{ background: gen.chroma_key }} /><code className="text-xs">{gen.chroma_key}</code></span>
            （品红），转成成品时会把它抠成透明，所以角色身上不能出现这种颜色。
          </Rule>
          <Rule label="颜色数">整套资产最多 {art.palette_colors} 种颜色；场景道具 20 种，贴花 16 种。颜色越少，风格越统一。</Rule>
          <Rule label="像素格">{tile} 像素为一格，画面里的最小单位是一个像素，不能有半个像素的模糊边缘。</Rule>
        </ul>
      </section>
      <Muted>以上都来自 projects/{pid}/project.json，在这里只读。</Muted>
    </div>
  )
}

function Rule({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <li className={row('md')}>
      <span className="w-14 shrink-0 text-xs font-medium text-muted-foreground">{label}</span>
      <span className="min-w-0">{children}</span>
    </li>
  )
}
