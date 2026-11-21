// Size comparison on one stage: figures stand on one baseline at one pixel scale, with a ruler in art pixels, so "bigger than the reference" can be seen and read off.
import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { frameH, frameW, type Frame } from '@/frameEdit'
import { opaqueBox } from '@/pixel'

export type CompareItem = {
  label: string
  /** the frames of this figure (one for a still) and the order they play in; sprites are one art pixel per image pixel */
  frames: Frame[]
  order?: number[]
  ms?: number
  color: string
}

const STAGE = '#3a4048'
const PAD_L = 34, PAD_T = 22, PAD_B = 14, GAP = 18

const bounds = opaqueBox

/** Measures every frame of every figure once. */
function useMeasure(items: CompareItem[]) {
  return useMemo(() => items.map(it => {
    const bs = it.frames.map(bounds)
    const hs = bs.map(b => b?.height ?? 0)
    return { bs, min: hs.length ? Math.min(...hs) : 0, max: hs.length ? Math.max(...hs) : 0 }
  }), [items])
}

export function SizeCompare({ items, band, className }: { items: CompareItem[]; band?: [number, number] | null; className?: string }) {
  const ref = useRef<HTMLCanvasElement>(null)
  const [mode, setMode] = useState<'side' | 'over'>('side')
  const [pos, setPos] = useState(0)
  const m = useMeasure(items)
  const tallest = Math.max(1, ...m.map(x => x.max), band?.[1] ?? 0)
  const z = Math.max(2, Math.min(8, Math.floor(420 / (tallest + 4))))   // one integer scale for every figure
  const widths = items.map(it => Math.max(0, ...it.frames.map(frameW)))
  const bodyW = mode === 'over' ? Math.max(...widths, 1) * z : widths.reduce((a, w) => a + w * z, 0) + GAP * Math.max(0, items.length - 1)
  const W = PAD_L + bodyW + 12, H = PAD_T + (tallest + 2) * z + PAD_B
  const longest = Math.max(1, ...items.map(it => it.order?.length ?? it.frames.length))
  const ms = items.find(it => (it.order?.length ?? it.frames.length) > 1)?.ms ?? 120

  useEffect(() => {
    if (longest < 2) return
    const t = setInterval(() => setPos(p => p + 1), ms)
    return () => clearInterval(t)
  }, [longest, ms])

  useEffect(() => {
    const c = ref.current
    if (!c) return
    const ctx = c.getContext('2d')!
    ctx.imageSmoothingEnabled = false
    ctx.fillStyle = STAGE
    ctx.fillRect(0, 0, W, H)
    const base = PAD_T + (tallest + 1) * z   // y of the ground line (the row below the feet)
    const bodyX = PAD_L
    // the class band, as a faint strip behind everything
    if (band) {
      ctx.fillStyle = 'rgba(120, 220, 160, 0.14)'
      ctx.fillRect(bodyX, base - band[1] * z, W - bodyX - 6, (band[1] - band[0]) * z)
    }
    // ruler: a line every 8 art pixels, a number every 16
    ctx.font = '10px ui-monospace, monospace'
    ctx.textBaseline = 'middle'
    for (let v = 0; v <= tallest + 1; v += 8) {
      const y = base - v * z
      ctx.fillStyle = v % 16 === 0 ? 'rgba(255,255,255,.22)' : 'rgba(255,255,255,.09)'
      ctx.fillRect(bodyX - 5, y, W - bodyX, 1)
      if (v % 16 === 0) { ctx.fillStyle = 'rgba(255,255,255,.7)'; ctx.textAlign = 'right'; ctx.fillText(String(v), bodyX - 8, y) }
    }
    ctx.fillStyle = 'rgba(255,255,255,.7)'
    ctx.fillRect(bodyX - 1, PAD_T, 1, base - PAD_T)
    ctx.fillStyle = 'rgba(255,255,255,.9)'
    ctx.fillRect(bodyX - 5, base, W - bodyX, 1)   // the ground
    // figures, standing on the ground line
    let x = bodyX
    items.forEach((it, i) => {
      const n = it.order?.length ?? it.frames.length
      const f = it.frames[(it.order ? it.order[pos % n] - 1 : pos % n)] ?? it.frames[0]
      if (!f) return
      const fw = frameW(f), fh = frameH(f)
      const b = m[i].bs[it.frames.indexOf(f)]
      const x0 = mode === 'over' ? bodyX + Math.round((widths[i] ? (Math.max(...widths) - fw) / 2 : 0) * z) : x
      ctx.globalAlpha = mode === 'over' && i > 0 ? 0.6 : 1
      const dy = b ? fh - 1 - b.bottom : 0   // the figure's feet go on the ground line even when its frame has empty rows below
      ctx.drawImage(f, x0, base - (fh - dy) * z, fw * z, fh * z)
      ctx.globalAlpha = 1
      // top-of-head line for this figure's tallest frame, labelled with its pixel height
      const hh = m[i].max
      const ty = base - hh * z
      ctx.fillStyle = it.color
      ctx.fillRect(bodyX, ty, W - bodyX - 6, 1)
      ctx.textAlign = mode === 'over' ? (i % 2 ? 'right' : 'left') : 'left'
      const lx = mode === 'over' ? (i % 2 ? W - 10 : bodyX + 4) : x0 + 2
      ctx.fillText(`${it.label} ${hh} px`, lx, ty - 7)
      if (mode === 'side') x += widths[i] * z + GAP
    })
  }, [items, m, mode, pos, W, H, z, tallest, band, widths])

  const lines = items.map((it, i) => `${it.label} ${m[i].min === m[i].max ? m[i].max : `${m[i].min}–${m[i].max}`} px`)
  const a = m[0]?.max, b = m[1]?.max
  const diff = a && b ? Math.round((b / a - 1) * 100) : null
  return (
    <div className={cn(stack('sm'), className)}>
      <div className={cn(row('sm', { align: 'center', wrap: true }), 'justify-between')}>
        <span className="text-sm" data-testid="size-compare-summary">
          {lines.join(' · ')}{diff != null && <span className={Math.abs(diff) > 12 ? 'text-fail' : 'text-pass'}>（{diff > 0 ? '大' : '小'} {Math.abs(diff)}%）</span>}
        </span>
        <div className={row('xs')}>
          <Button size="sm" variant={mode === 'side' ? 'default' : 'outline'} onClick={() => setMode('side')}>并排</Button>
          <Button size="sm" variant={mode === 'over' ? 'default' : 'outline'} onClick={() => setMode('over')}>叠放</Button>
        </div>
      </div>
      <div className="overflow-auto rounded-md bg-stage">
        <canvas ref={ref} width={W} height={H} className="pixel mx-auto block" data-testid="size-compare" />
      </div>
      <Muted size="sm">
        刻度单位是「像素画里的 1 个像素」，参考图和这张用同一个比例、站在同一条地平线上。
        {band && ` 绿色带是这类角色的合格身高 ${band[0]}–${band[1]} px。`}
        {mode === 'over' ? '叠放：后面的半透明盖在前面上。' : '横线是各自的头顶。'}
      </Muted>
    </div>
  )
}

export function SizeCompareDialog({ open, onClose, title, footer, actions, ...rest }: { open: boolean; onClose: () => void; title: string; items: CompareItem[]; band?: [number, number] | null; footer?: ReactNode; /** 取消 / 保存, bottom right */ actions?: ReactNode }) {
  return (
    <Dialog open={open} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="max-w-4xl sm:max-w-4xl">
        <DialogHeader><DialogTitle>{title}</DialogTitle></DialogHeader>
        {open && <SizeCompare {...rest} />}
        {open && footer}
        {open && actions && <DialogFooter>{actions}</DialogFooter>}
      </DialogContent>
    </Dialog>
  )
}
