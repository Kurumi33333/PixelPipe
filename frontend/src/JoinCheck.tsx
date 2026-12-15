// Join check (handbook §180): an action is judged where it meets the one before it. The stage plays "last frame of the previous action →
// this action → first frame of the previous action" in a loop on one ground line, with the previous frame's height drawn as a line, so
// a jump in size shows. The list names what is off; the buttons under the stage make the action fatter / thinner and taller / shorter -
// the same hand edit as the pixel workbench (§144), which the approved pictures and previews follow.
import { useEffect, useMemo, useRef, useState } from 'react'
import { ArrowLeftIcon, ArrowRightIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Press } from '@/components/press'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { api, type CellFix, type PlayCell } from './api'
import { ScaleControls } from './PixelEditPage'
import { baseClip, fixOf, heightAt, joins, label, leadsFrom, tone, worst } from './playtestLib'
import { withBlackEdges } from './pixel'

export const DIRS = [{ d: 'n', label: '↑ 背面' }, { d: 's', label: '↓ 正面' }, { d: 'w', label: '← 左' }]
const HOLD = 600   // ms the previous action's frame stays on screen
export const ORDER = ['idle', 'walk', 'run', 'stance', 'battle_idle', 'attack', 'cast', 'hurt', 'interact']
const DOT = { pass: 'bg-pass', warn: 'bg-warn', fail: 'bg-fail' }

export type Body = { sw: number; sh: number; dx: number }
type Edit = (names: string[], f: (cur: Body, c: PlayCell) => Body) => void
const clamp = (v: number) => Math.min(150, Math.max(50, Math.round(v)))

type Live = { cur?: PlayCell; prev: PlayCell | null; tuning: Record<string, CellFix>; wide: Record<string, number>; moved: Record<string, number>; cells: PlayCell[] }
type Mode = 'play' | 'side' | 'ghost'
const MODES: { m: Mode; label: string; hint: string }[] = [
  { m: 'play', label: '连续播放', hint: '前一个动作 → 这个动作 → 回去，循环' },
  { m: 'side', label: '并排对比', hint: '衔接处的几帧排成一排，站在同一条地线上' },
  { m: 'ghost', label: '叠影', hint: '前一个动作的最后一帧和这个动作的第一帧叠在一起' },
]

// One stage: the same frames drawn three ways (playing, side by side, overlaid). Each stage has its own canvas and loop.
function Stage({ pid, cid, mode, live }: { pid: string; cid: string; mode: Mode; live: Live }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const images = useRef(new Map<string, HTMLImageElement>())
  const now = useRef(live)
  now.current = live
  const [seg, setSeg] = useState('')

  useEffect(() => {
    let raf = 0, t0 = performance.now(), key = '', lastSeg = ''
    const img = (c: PlayCell, n: number) => {
      const k = `${c.name}/${c.rev}/${n}`
      let im = images.current.get(k)
      if (!im) { im = new Image(); im.src = api.approvedFrame(pid, cid, c.name, n, c.rev); images.current.set(k, im) }
      return im
    }
    const ready = new Map<string, HTMLImageElement>()   // the last picture that was loaded, per cell and frame, so a reload does not flicker
    const frame = (t1: number) => {
      raf = requestAnimationFrame(frame)
      const cv = canvas.current
      const { cur: c, prev: p, tuning: tn, wide: wd, moved: mv, cells } = now.current
      if (!cv || !c) return
      const wrap = cv.parentElement!
      if (cv.width !== wrap.clientWidth || cv.height !== wrap.clientHeight) { cv.width = wrap.clientWidth; cv.height = wrap.clientHeight }
      if (key !== c.name) {   // another action chosen: its frames and the previous action's are loaded now, the other 40 cells are not
        key = c.name; t0 = t1
        for (const o of p ? [c, p] : [c]) for (let n = 1; n <= Math.max(...o.order); n++) img(o, n)
      }
      const ctx = cv.getContext('2d')!
      ctx.imageSmoothingEnabled = false
      ctx.clearRect(0, 0, cv.width, cv.height)
      const tallest = Math.max(...cells.map(o => o.body_h)), widest = Math.max(...cells.map(o => o.cell[0]))
      const py = cv.height - 22
      const draw = (who: PlayCell, k: number, cx: number, Z: number, alpha = 1) => {
        const fx = fixOf(tn, who.name)
        const w = who.cell[0] * (wd[who.name] ?? 1) * Z, h = who.cell[1] * fx.scale * Z
        const im = img(who, who.order[k]), lk = `${who.name}/${k}`
        if (im.complete && im.naturalWidth) ready.set(lk, im)
        const shown = ready.get(lk)
        ctx.globalAlpha = alpha
        if (shown) ctx.drawImage(withBlackEdges(shown), cx - w / 2 + (mv[who.name] ?? 0) * Z, py - h, w, h)
        ctx.globalAlpha = 1
      }
      const lines = (Z: number, x0: number, x1: number) => {
        // the height the previous action hands over, as a line: the figure should reach it
        const ref = (p ? heightAt(p, tn, p.order.length - 1) : heightAt(c, tn, 0)) * Z
        ctx.setLineDash([5, 4]); ctx.strokeStyle = 'rgba(80,160,255,0.85)'; ctx.lineWidth = 1
        ctx.beginPath(); ctx.moveTo(x0, py - ref); ctx.lineTo(x1, py - ref); ctx.stroke()
        ctx.setLineDash([]); ctx.strokeStyle = 'rgba(255,255,255,0.35)'
        ctx.beginPath(); ctx.moveTo(x0, py); ctx.lineTo(x1, py); ctx.stroke()
      }
      const tag = (text: string, cx: number) => {
        ctx.fillStyle = 'rgba(200,200,200,0.8)'; ctx.font = '12px sans-serif'; ctx.textAlign = 'center'
        ctx.fillText(text, cx, py + 16)
      }
      const lastN = c.order.length - 1
      const single = Math.max(1, Math.min(8, Math.floor(Math.min(cv.height / (tallest * 1.25), cv.width / (widest * 1.4)))))
      if (mode === 'play') {
        const total = c.ms.reduce((a, b) => a + b, 0)
        const lenB = total * (c.loop ? 2 : 1)
        const t = (t1 - t0) % ((p ? HOLD * 2 : 0) + lenB)
        let who: PlayCell = c, k = 0, name = `${label(c)}（${c.loop ? '循环 2 遍' : '播放一遍'}）`
        if (p && t < HOLD) { who = p; k = p.order.length - 1; name = `前一个动作 ${label(p)}：最后一帧` }
        else if (p && t >= HOLD + lenB) { who = p; k = 0; name = `回到 ${label(p)}：第一帧` }
        else {
          const tt = (t - (p ? HOLD : 0)) % total
          let acc = 0
          while (k < c.ms.length - 1 && acc + c.ms[k] <= tt) acc += c.ms[k++]
        }
        if (name !== lastSeg) { lastSeg = name; setSeg(name) }
        lines(single, cv.width / 2 - 40 * single, cv.width / 2 + 40 * single)
        draw(who, k, cv.width / 2, single)
      } else if (mode === 'side') {
        // in: previous last | this first;   out: this last | previous first (a loop: this last | this first)
        const slots: { who: PlayCell; k: number; text: string }[] = []
        if (p) slots.push({ who: p, k: p.order.length - 1, text: `${label(p)} 末帧` })
        slots.push({ who: c, k: 0, text: `${label(c)} 首帧` })
        slots.push({ who: c, k: lastN, text: `${label(c)} 末帧` })
        if (p && !c.loop) slots.push({ who: p, k: 0, text: `${label(p)} 首帧` })
        else if (c.loop) slots.push({ who: c, k: 0, text: `${label(c)} 首帧·循环` })
        const sw = cv.width / slots.length
        const Z = Math.max(1, Math.min(8, Math.floor(Math.min(cv.height / (tallest * 1.25), sw / (widest * 1.1)))))
        lines(Z, 0, cv.width)
        slots.forEach((sl, n) => { draw(sl.who, sl.k, sw * (n + 0.5), Z); tag(sl.text, sw * (n + 0.5)) })
        if (lastSeg !== 'side') { lastSeg = 'side'; setSeg('') }
      } else {
        lines(single, cv.width / 2 - 40 * single, cv.width / 2 + 40 * single)
        if (p) draw(p, p.order.length - 1, cv.width / 2, single, 0.55)
        draw(c, 0, cv.width / 2, single, p ? 0.55 : 1)
        if (lastSeg !== 'ghost') { lastSeg = 'ghost'; setSeg(p ? `${label(p)} 最后一帧 + ${label(c)} 第一帧` : `${label(c)} 第一帧`) }
      }
    }
    raf = requestAnimationFrame(frame)
    return () => cancelAnimationFrame(raf)
  }, [pid, cid, mode])

  return (
    <div className="relative min-h-40 flex-1 overflow-hidden rounded-lg bg-muted/30">
      <canvas ref={canvas} className="pixel absolute inset-0 size-full" data-testid="join-stage" />
      <span className="absolute left-3 top-2 text-xs text-muted-foreground">{seg}</span>
    </div>
  )
}

export function JoinCheck({ locked, pid, cid, cells, byName, body, edit }: {
  pid: string; cid: string; cells: PlayCell[]; byName: Map<string, PlayCell>; body: Record<string, Body>; edit: Edit; locked: boolean
}) {
  const effOf = (c: PlayCell): Body => body[c.name] ?? { sw: c.sw, sh: c.sh, dx: c.dx }
  // the pictures on screen are drawn at the server's width/height; a change not saved yet is shown by stretching them (and counted in the heights)
  const tuning = useMemo(() => Object.fromEntries(cells.map(c => [c.name, { scale: (body[c.name]?.sh ?? c.sh) / c.sh, dx: 0, dy: 0 }])) as Record<string, CellFix>, [cells, body])
  const wide = useMemo(() => Object.fromEntries(cells.map(c => [c.name, (body[c.name]?.sw ?? c.sw) / c.sw])), [cells, body])
  const moved = useMemo(() => Object.fromEntries(cells.map(c => [c.name, (body[c.name]?.dx ?? c.dx) - c.dx])), [cells, body])   // px not saved yet
  const [dir, setDir] = useState('w')
  const [pick, setPick] = useState<string | null>(null)   // the action's name without direction, e.g. 'walk' or 'attack@onehand'
  const [views, setViewsNow] = useState<Mode[]>(() => {   // the stages shown; remembered across reloads
    try {
      const v = (JSON.parse(localStorage.getItem('pp.joinViews') ?? 'null') as string[] | null)?.filter((m): m is Mode => MODES.some(x => x.m === m))
      if (v?.length) return v
    } catch { /* not remembered */ }
    return ['play', 'side']
  })
  const setViews = (f: (v: Mode[]) => Mode[]) => setViewsNow(v => {
    const next = f(v)
    try { localStorage.setItem('pp.joinViews', JSON.stringify(next)) } catch { /* not remembered */ }
    return next
  })
  const doneKey = `pp.joinDone2.${pid}.${cid}`
  const [done, setDoneNow] = useState<string[]>(() => { try { return JSON.parse(localStorage.getItem(doneKey) ?? '[]') } catch { return [] } })   // cells (one action in one direction) the user has finished adjusting
  const toggleDone = (name: string) => setDoneNow(d => {
    const next = d.includes(name) ? d.filter(x => x !== name) : [...d, name]
    try { localStorage.setItem(doneKey, JSON.stringify(next)) } catch { /* not remembered */ }
    return next
  })
  const [all, setAll] = useState(false)                    // change the editable directions together
  const mine = useMemo(() => cells.filter(c => c.direction === dir).sort((a, b) => ORDER.indexOf(baseClip(a)) - ORDER.indexOf(baseClip(b)) || (a.grip ?? '').localeCompare(b.grip ?? '')), [cells, dir])
  const cur = mine.find(c => c.clip === pick) ?? mine.find(c => c.clip === 'walk') ?? mine[0]
  const prev = cur ? leadsFrom(cur, byName) : null
  const js = cur ? joins(cur, prev, tuning) : []

  const live = { cur, prev, tuning, wide, moved, cells }

  const names = !cur ? [] : all ? cells.filter(c => c.clip === cur.clip).map(c => c.name) : [cur.name]
  const set = (k: 'sw' | 'sh', v: number) => edit(names, f => ({ ...f, [k]: clamp(v) }))
  const slide = (d: number) => edit(names, f => ({ ...f, dx: Math.max(-40, Math.min(40, f.dx + d)) }))   // a taller figure makes the server add rows to the top of the frame
  const resetAll = () => edit(cells.filter(c => c.sw !== 100 || c.sh !== 100 || c.dx !== 0).map(c => c.name), () => ({ sw: 100, sh: 100, dx: 0 }))
  const fix = cur ? effOf(cur) : { sw: 100, sh: 100, dx: 0 }

  return (
    <div className="grid min-h-0 w-full flex-1 gap-4 lg:grid-cols-[14rem_minmax(0,1fr)_19rem]">
      <div className={cn(stack('sm'), 'min-h-0')}>
        <div className={row('xs', { wrap: true })}>
          {DIRS.map(x => <Button key={x.d} size="sm" variant={x.d === dir ? 'default' : 'outline'} onClick={() => setDir(x.d)}>{x.label}</Button>)}
        </div>
        <div className={cn(row('sm', { align: 'center', wrap: true }), 'px-2 text-xs text-muted-foreground')} data-testid="join-legend" title="每一行右边的数字是这个动作和前后衔接处的身高差；勾选框表示这一面已经调整完">
          <span>衔接身高差</span>
          {([['pass', '≤3%'], ['warn', '3–6%'], ['fail', '>6%']] as const).map(([t, text]) => <span key={t} className={row('xs', { align: 'center' })}><span className={cn('size-2 rounded-full', DOT[t])} />{text}</span>)}
        </div>
        <ul className={cn(stack('xs'), 'min-h-0 overflow-y-auto overflow-x-hidden')}>
          {mine.map(c => {
            const d = worst(joins(c, leadsFrom(c, byName), tuning))
            const tn = tone(d)
            return (
              <li key={c.name} className={cn(row('xs', { align: 'center' }), 'rounded-md pr-2 hover:bg-accent', cur?.name === c.name && 'bg-accent')}>
                <Press onClick={() => setPick(c.clip)} data-testid="join-row"
                  className={cn(row('sm', { align: 'center' }), 'min-w-0 flex-1 px-2 py-1.5 text-left text-sm')}>
                  <span className={cn('size-2 shrink-0 rounded-full', DOT[tn])} />
                  <span className="flex-1 truncate">{label(c)}</span>
                  <span className={cn('text-xs tabular-nums', tn === 'pass' ? 'text-muted-foreground' : tn === 'warn' ? 'text-warn' : 'text-fail')}>
                    {tn === 'pass' ? '正常' : `${d > 0 ? '+' : ''}${d.toFixed(0)}%`}
                  </span>
                </Press>
                <Checkbox checked={done.includes(c.name)} onCheckedChange={() => toggleDone(c.name)} title="这一面已调整完成" aria-label={`${label(c)} 已调整完成`} />
              </li>
            )
          })}
        </ul>
      </div>

      <div className={cn(stack('sm'), 'min-h-0 min-w-0')}>
        <div className={row('xs', { align: 'center', wrap: true })}>
          <span className="text-xs text-muted-foreground">视图</span>
          {MODES.map(x => (
            <Button key={x.m} size="sm" title={x.hint} variant={views.includes(x.m) ? 'default' : 'outline'}
              onClick={() => setViews(v => v.includes(x.m) ? (v.length > 1 ? v.filter(y => y !== x.m) : v) : MODES.map(y => y.m).filter(y => y === x.m || v.includes(y)))}>{x.label}</Button>
          ))}
          <Muted>可多选，同时看</Muted>
        </div>
        {/* playing and overlay need little width and share a row; the side-by-side row needs all of it, so it gets a row of its own */}
        <div className={cn(stack('sm'), 'min-h-0 flex-1')}>
          {views.some(m => m !== 'side') && (
            <div className="grid min-h-0 flex-1 grid-cols-[repeat(auto-fit,minmax(14rem,1fr))] gap-3">
              {views.filter(m => m !== 'side').map(m => <Stage key={m} pid={pid} cid={cid} mode={m} live={live} />)}
            </div>
          )}
          {views.includes('side') && (
            <div className={cn('grid min-h-0 grid-cols-1', views.length > 1 ? 'h-[40%] min-h-48' : 'flex-1')}>
              <Stage pid={pid} cid={cid} mode="side" live={live} />
            </div>
          )}
        </div>
        <ul className={cn(stack('xs'), 'text-sm')}>
          {js.length === 0 && <li className="text-muted-foreground">这个动作前面没有可以衔接的动作。</li>}
          {js.map(j => (
            <li key={j.text} className={row('sm', { align: 'center' })}>
              <span className={cn('size-2 shrink-0 rounded-full', DOT[tone(j.diff)])} />
              <span className="tabular-nums">{j.text}</span>
              <span className={cn('tabular-nums', tone(j.diff) === 'pass' ? 'text-muted-foreground' : tone(j.diff) === 'warn' ? 'text-warn' : 'text-fail')}>
                {j.diff > 0 ? '+' : ''}{j.diff.toFixed(1)}%
              </span>
            </li>
          ))}
        </ul>
      </div>

      <fieldset disabled={locked} className={cn(stack('sm'), 'min-h-0 overflow-y-auto')}>
        <label className={cn(row('xs', { align: 'center' }), 'text-sm font-medium')}>
          <Checkbox checked={all} onCheckedChange={v => setAll(v === true)} /> 四个方向一起调
        </label>
        <ScaleControls sw={fix.sw} sh={fix.sh} label="胖瘦 / 高矮" onChange={set} />
        <div className={row('xs', { align: 'center' })}>
          <span className="text-xs font-medium">左右移动</span>
          <Button size="icon-sm" variant="secondary" aria-label="左移 1 像素" onClick={() => slide(-1)}><ArrowLeftIcon /></Button>
          <span className="w-16 text-center text-xs tabular-nums">{fix.dx > 0 ? '右' : fix.dx < 0 ? '左' : ''} {Math.abs(fix.dx)} px</span>
          <Button size="icon-sm" variant="secondary" aria-label="右移 1 像素" onClick={() => slide(1)}><ArrowRightIcon /></Button>
          <Button size="sm" variant="ghost" disabled={fix.dx === 0} onClick={() => edit(names, f => ({ ...f, dx: 0 }))}>还原</Button>
        </div>
        <Button size="sm" variant="outline" className="self-start" onClick={resetAll}>全部还原</Button>
      </fieldset>
    </div>
  )
}
