// Normal maps (handbook §479): what the export bakes into `<clip>_n.png`, seen here before it goes to the game. One action plays three
// times side by side: the picture, its normal map, and the picture lit by a light you move with the pointer. The normal map is made by the
// same tool and strength as the export; "what the game does now" shows the shader's own estimate for comparison.
import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { EmptyState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Slider } from '@/components/ui/slider'
import { Press } from '@/components/press'
import { Muted, row, stack } from '@/components/layout'
import { notify } from '@/lib/notify'
import { cn } from '@/lib/utils'
import { api, type PlayCell } from './api'
import { DIRS, ORDER } from './JoinCheck'
import { baseClip, label } from './playtestLib'

type Source = 'baked' | 'estimated'
const SOURCES: { s: Source; label: string; hint: string }[] = [
  { s: 'baked', label: '烘焙法线', hint: '导出时随动作一起交给游戏的那张法线图' },
  { s: 'estimated', label: '游戏现在用的', hint: '没有烘焙图时，游戏着色器从相邻像素的明暗估出来的法线' },
]
const AMBIENT = 0.35

/** pixels of an image, read once and kept (the frames are small) */
const pixels = new WeakMap<HTMLImageElement, ImageData>()
function dataOf(im: HTMLImageElement): ImageData {
  let d = pixels.get(im)
  if (!d) {
    const c = document.createElement('canvas'); c.width = im.naturalWidth; c.height = im.naturalHeight
    const x = c.getContext('2d', { willReadFrequently: true })!
    x.drawImage(im, 0, 0)
    d = x.getImageData(0, 0, c.width, c.height); pixels.set(im, d)
  }
  return d
}

/** the picture lit from `light` (x right, y up, both -1..1; the light also stands in front of the picture). The same lighting the
 *  game's sprite shader uses: normal · light, softened, plus a flat ambient. */
function lit(color: ImageData, normals: ImageData | null, light: { x: number; y: number }): ImageData {
  const { width: w, height: h } = color, out = new ImageData(w, h), c = color.data, o = out.data
  const lz = Math.sqrt(Math.max(0.12, 1 - light.x * light.x - light.y * light.y)), ll = Math.hypot(light.x, light.y, lz)
  const L = [light.x / ll, light.y / ll, lz / ll]
  const luma = (i: number) => (c[i] * 0.3 + c[i + 1] * 0.59 + c[i + 2] * 0.11) / 255 * (c[i + 3] / 255)
  const alpha = (x: number, y: number) => x < 0 || y < 0 || x >= w || y >= h ? 0 : c[(y * w + x) * 4 + 3] / 255
  const height = (x: number, y: number) => x < 0 || y < 0 || x >= w || y >= h ? 0 : luma((y * w + x) * 4)
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const i = (y * w + x) * 4
    if (c[i + 3] < 128) continue
    let nx: number, ny: number, nz: number
    if (normals) {   // OpenGL tangent space: x right, y up, z toward the viewer
      nx = normals.data[i] / 127.5 - 1; ny = normals.data[i + 1] / 127.5 - 1; nz = normals.data[i + 2] / 127.5 - 1
    } else {   // what the shader estimates: brightness and silhouette as a height, its gradient as the normal
      const hx = height(x + 1, y) - height(x - 1, y) + (alpha(x + 1, y) - alpha(x - 1, y)) * 0.9
      const hy = height(x, y - 1) - height(x, y + 1) + (alpha(x, y - 1) - alpha(x, y + 1)) * 0.9
      nx = -hx * 2.2; ny = -hy * 2.2; nz = 0.9
    }
    ny += 0.3
    const nl = Math.hypot(nx, ny, nz) || 1
    const d = (nx * L[0] + ny * L[1] + nz * L[2]) / nl
    const k = Math.min(1.3, AMBIENT + Math.min(1, Math.max(0, d * 0.6 + 0.4)) * 0.8 * 1.3)
    o[i] = Math.min(255, c[i] * k); o[i + 1] = Math.min(255, c[i + 1] * k); o[i + 2] = Math.min(255, c[i + 2] * k); o[i + 3] = 255
  }
  return out
}

export function NormalView({ pid, cid, cells, locked }: { locked: boolean; pid: string; cid: string; cells: PlayCell[] }) {
  const qc = useQueryClient()
  const strengthQ = useQuery({ queryKey: ['normal-strength', pid, cid], queryFn: () => api.normalStrength(pid, cid) })
  const [dir, setDir] = useState('s')
  const [pick, setPick] = useState<string | null>(null)
  const [source, setSource] = useState<Source>('baked')
  const [dragging, setDragging] = useState<number | null>(null)   // the strength while the slider is held; saved when let go
  const mine = useMemo(() => cells.filter(c => c.direction === dir).sort((a, b) => ORDER.indexOf(baseClip(a)) - ORDER.indexOf(baseClip(b)) || (a.grip ?? '').localeCompare(b.grip ?? '')), [cells, dir])
  const cur = mine.find(c => c.clip === pick) ?? mine.find(c => c.clip === 'idle') ?? mine[0]
  const saved = strengthQ.data?.strength ?? 1.5
  const shown = dragging ?? saved

  const save = async (v: number | null) => {
    try {
      const r = await api.setNormalStrength(pid, cid, v)
      qc.setQueryData(['normal-strength', pid, cid], r)
      notify.ok(v === null ? '法线强度回到默认' : `法线强度 ${r.strength}，导出时按这个烘焙`)
    } catch (e) { notify.fail('没存上', e) } finally { setDragging(null) }
  }

  const colorCv = useRef<HTMLCanvasElement>(null), normalCv = useRef<HTMLCanvasElement>(null), litCv = useRef<HTMLCanvasElement>(null)
  const light = useRef({ x: -0.55, y: 0.6 })
  const live = useRef({ cur, source, strength: saved })
  live.current = { cur, source, strength: saved }
  const available = strengthQ.data?.available

  useEffect(() => {
    if (!available) return
    let raf = 0, t0 = performance.now(), name = ''
    const images = new Map<string, HTMLImageElement>()
    const load = (url: string) => {
      let im = images.get(url)
      if (!im) { im = new Image(); im.src = url; images.set(url, im) }
      return im
    }
    const ready = (im: HTMLImageElement) => im.complete && im.naturalWidth > 0
    const kept = { color: null as HTMLImageElement | null, normal: null as HTMLImageElement | null }   // the last pictures drawn, kept while the next load
    const size = (cv: HTMLCanvasElement) => {
      const wrap = cv.parentElement!
      if (cv.width !== wrap.clientWidth || cv.height !== wrap.clientHeight) { cv.width = wrap.clientWidth; cv.height = wrap.clientHeight }
      return cv.getContext('2d')!
    }
    const put = (cv: HTMLCanvasElement, src: CanvasImageSource | ImageData, w: number, h: number, Z: number) => {
      const ctx = size(cv)
      ctx.imageSmoothingEnabled = false
      ctx.clearRect(0, 0, cv.width, cv.height)
      const x = Math.round((cv.width - w * Z) / 2), y = Math.round((cv.height - h * Z) / 2)
      if (src instanceof ImageData) {
        const t = document.createElement('canvas'); t.width = w; t.height = h; t.getContext('2d')!.putImageData(src, 0, 0)
        ctx.drawImage(t, x, y, w * Z, h * Z)
      } else ctx.drawImage(src, x, y, w * Z, h * Z)
      return { ctx, x, y }
    }
    const frame = (now: number) => {
      raf = requestAnimationFrame(frame)
      const { cur: c, source: src, strength } = live.current
      const [a, b, d] = [colorCv.current, normalCv.current, litCv.current]
      if (!c || !a || !b || !d) return
      if (name !== c.name) { name = c.name; t0 = now; kept.color = kept.normal = null }
      const total = c.ms.reduce((p, q) => p + q, 0)
      const t = (now - t0) % total
      let ix = 0, acc = 0
      while (ix < c.ms.length - 1 && acc + c.ms[ix] <= t) acc += c.ms[ix++]
      const n = c.order[ix]
      const im = load(api.approvedFrame(pid, cid, c.name, n, c.rev)), nm = load(api.approvedNormal(pid, cid, c.name, n, strength, c.rev))
      if (ready(im)) kept.color = im
      if (ready(nm)) kept.normal = nm
      const col = kept.color
      if (!col) return
      const [w, h] = [col.naturalWidth, col.naturalHeight]
      const wrap = a.parentElement!
      const Z = Math.max(1, Math.floor(Math.min(wrap.clientHeight / (h * 1.1), wrap.clientWidth / (w * 1.1))))
      put(a, col, w, h, Z)
      if (kept.normal) put(b, kept.normal, w, h, Z)
      else size(b).clearRect(0, 0, b.width, b.height)
      if (src === 'baked' && !kept.normal) { size(d).clearRect(0, 0, d.width, d.height); return }
      const L = light.current
      const { ctx } = put(d, lit(dataOf(col), src === 'baked' ? dataOf(kept.normal!) : null, L), w, h, Z)
      // the light, as a small ring on the stage: where the pointer is
      const cx = d.width / 2 + L.x * d.width * 0.45, cy = d.height / 2 - L.y * d.height * 0.45
      ctx.strokeStyle = 'rgba(255,210,90,0.95)'; ctx.lineWidth = 2
      ctx.beginPath(); ctx.arc(cx, cy, 6, 0, Math.PI * 2); ctx.stroke()
    }
    raf = requestAnimationFrame(frame)
    return () => cancelAnimationFrame(raf)
  }, [pid, cid, available])

  const moveLight = (e: React.PointerEvent<HTMLDivElement>) => {
    const r = e.currentTarget.getBoundingClientRect()
    light.current = { x: Math.max(-1, Math.min(1, ((e.clientX - r.left) / r.width * 2 - 1) / 0.9)), y: Math.max(-1, Math.min(1, (1 - (e.clientY - r.top) / r.height * 2) / 0.9)) }
  }

  if (strengthQ.isSuccess && !available) return <EmptyState title="法线工具还没编译，先把 spritefusion-sprite-normals 放进 local/bin" />

  const pane = (title: string, ref: React.RefObject<HTMLCanvasElement | null>, testid: string, extra?: Partial<React.ComponentProps<'div'>>) => (
    <div className={cn(stack('xs'), 'min-h-0 min-w-0')}>
      <span className="text-xs text-muted-foreground">{title}</span>
      <div className="relative min-h-40 flex-1 overflow-hidden rounded-lg bg-muted/30" {...extra}>
        <canvas ref={ref} className="pixel absolute inset-0 size-full" data-testid={testid} />
      </div>
    </div>
  )

  return (
    <div className="grid min-h-0 w-full flex-1 gap-4 lg:grid-cols-[14rem_minmax(0,1fr)_16rem]">
      <div className={cn(stack('sm'), 'min-h-0')}>
        <div className={row('xs', { wrap: true })}>
          {DIRS.map(x => <Button key={x.d} size="sm" variant={x.d === dir ? 'default' : 'outline'} onClick={() => setDir(x.d)}>{x.label}</Button>)}
        </div>
        <ul className={cn(stack('xs'), 'min-h-0 overflow-y-auto overflow-x-hidden')}>
          {mine.map(c => (
            <li key={c.name}>
              <Press onClick={() => setPick(c.clip)} data-testid="normal-row"
                className={cn('block w-full truncate rounded-md px-2 py-1.5 text-left text-sm hover:bg-accent', cur?.name === c.name && 'bg-accent')}>{label(c)}</Press>
            </li>
          ))}
        </ul>
      </div>

      <div className="grid min-h-0 min-w-0 grid-cols-3 gap-3">
        {pane('原图', colorCv, 'normal-color')}
        {pane('法线', normalCv, 'normal-map')}
        {pane('打光', litCv, 'normal-lit', { onPointerMove: moveLight, onPointerDown: moveLight, title: '光源跟着指针走', className: 'relative min-h-40 flex-1 cursor-crosshair overflow-hidden rounded-lg bg-muted/30' })}
      </div>

      <div className={cn(stack('md'), 'min-h-0')}>
        <div className={stack('xs')}>
          <span className="text-xs font-medium">打光用哪种法线</span>
          <div className={row('xs', { wrap: true })}>
            {SOURCES.map(x => <Button key={x.s} size="sm" title={x.hint} variant={source === x.s ? 'default' : 'outline'} onClick={() => setSource(x.s)}>{x.label}</Button>)}
          </div>
        </div>
        <div className={stack('xs')}>
          <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
            <span className="text-xs font-medium" title="凹凸感的强弱；这个角色导出法线图时也按它烘焙">法线强度</span>
            <Button size="sm" variant="ghost" disabled={locked || (saved === 1.5 && dragging === null)} onClick={() => save(null)}>还原</Button>
          </div>
          <div className={row('xs', { align: 'center' })}>
            <Slider disabled={locked} className="min-w-24 flex-1" min={0.2} max={4} step={0.1} value={[shown]} aria-label="法线强度"
              onValueChange={v => setDragging(Array.isArray(v) ? v[0] : v)}
              onValueCommitted={v => { const n = Array.isArray(v) ? v[0] : v; if (n === saved) setDragging(null); else void save(n) }} />
            <span className="w-8 text-right text-xs tabular-nums">{shown.toFixed(1)}</span>
          </div>
          <Muted>只影响烘焙的法线；放开滑块后保存</Muted>
        </div>
      </div>
    </div>
  )
}
