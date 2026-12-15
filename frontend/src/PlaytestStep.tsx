// Playtest review (handbook §176, §180). Two ways to look at the approved cells:
//  - 衔接检查 (default, JoinCheck.tsx): each action is judged where it meets the one before it - height and size across the join,
//    looped on one ground line, with 胖瘦 / 高矮 buttons (the pixel workbench's edit, §144) to fix it.
//  - 键盘试玩: walk the character around with the keyboard like a player and watch the cuts between animations.
import { ArrowRightIcon, Gamepad2Icon, MinusIcon, PlusIcon } from 'lucide-react'
import { EmptyState, ErrorState, InlineState, LoadingState } from '@/components/states'
import { notify } from '@/lib/notify'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Kbd } from '@/components/ui/kbd'
import { useConfirm } from '@/components/confirm'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { api, type CellFix, type PlayCell, type PlaytestVerdict } from './api'
import { usePlaytest } from './queries'
import { JoinCheck, type Body } from './JoinCheck'
import { NormalView } from './NormalView'
import { CLIP_LABEL, GRIP_LABEL, PER_GRIP, fixOf, joins, leadsFrom, tone, worst, label } from './playtestLib'
import { withBlackEdges } from './pixel'

type Dir = 'n' | 's' | 'e' | 'w'
const WALK_PX = 44, RUN_PX = 88   // cell pixels per second

/** The keys, one place: the legend on the page is drawn from this too. */
const KEYMAP = [
  { keys: ['W', 'A', 'S', 'D'], also: '方向键', does: '走（上 左 下 右）' },
  { keys: ['Shift'], does: '按住：跑' },
  { keys: ['J'], also: '空格', does: '攻击' },
  { keys: ['K'], does: '施法' },
  { keys: ['E'], does: '互动' },
  { keys: ['H'], does: '受击' },
  { keys: ['F'], does: '战斗姿态 开/关' },
  { keys: ['G'], does: '换握法' },
  { keys: ['Q', 'R'], does: '放大/缩小画面' },
]

export function PlaytestStep({ pid, cid, onGoMotions }: { pid: string; cid: string; onGoMotions: () => void }) {
  const { data, error, refetch, isFetching } = usePlaytest(pid, cid)
  if (!data && error) return <ErrorState error={error} onRetry={() => void refetch()} retrying={isFetching} />
  if (!data) return <LoadingState inline label="正在读取已采用的动作…" />
  if (!data.passed && !data.cells.some(c => c.clip === 'idle' || c.clip === 'walk')) {
    return <EmptyState title="暂无可试玩动作" hint="采用待机或行走动作后即可试玩。"
      icon={<Gamepad2Icon className="size-8 text-muted-foreground" />}
      action={<Button onClick={onGoMotions}>前往动作 <ArrowRightIcon data-icon="inline-end" /></Button>} />
  }
  return <Playtest pid={pid} cid={cid} cells={data.cells} initial={data.tuning} verdict={data} />
}

function Playtest({ pid, cid, cells, initial, verdict }: { pid: string; cid: string; cells: PlayCell[]; initial: Record<string, CellFix>; verdict: PlaytestVerdict }) {
  const byName = useMemo(() => new Map(cells.map(c => [c.name, c])), [cells])
  const sourceCells = useMemo(() => cells.filter(c => !c.mirror_from), [cells])
  const [mode, setMode] = useState<'join' | 'play' | 'normal'>('join')
  const qc = useQueryClient()
  const ask = useConfirm()
  const [submitting, setSubmitting] = useState(false)
  const [saving, setSaving] = useState(false)
  const [failure, setFailure] = useState('')
  const { passed, publish } = verdict
  const locked = passed || submitting
  const [body, setBody] = useState<Record<string, Body>>({})   // changes not saved yet
  const timer = useRef<number>(0)

  // a change is sent once clicking stops; the approved pictures and previews are re-made by the server, then re-read here
  const pending = useRef<Record<string, Body>>({})   // the same as `body`, but up to date between two clicks of one render
  const sourceName = (c: PlayCell) => c.mirror_from ? `${c.clip}_${c.mirror_from}` : c.name
  const edit = (names: string[], f: (cur: Body, c: PlayCell) => Body) => {
    if (locked) return
    const next = { ...pending.current }
    for (const n of names) {
      const c = byName.get(n)
      if (!c || c.mirror_from) continue
      next[n] = f(next[n] ?? { sw: c.sw, sh: c.sh, dx: c.dx }, c)
    }
    pending.current = next
    setBody(next)
    window.clearTimeout(timer.current)
    timer.current = window.setTimeout(async () => {
      try {
        for (const [n, v] of Object.entries(next)) await api.setCellBody(pid, cid, n, v.sw, v.sh, v.dx)
        // read the new numbers, load and decode the new pictures, and only then switch the page over: the old picture stays on screen
        // until the new one can be drawn, so there is no blank frame and no jump between the two
        const fresh = await api.playtest(pid, cid)
        await Promise.all(fresh.cells.filter(c => sourceName(c) in next).flatMap(c => Array.from({ length: Math.max(...c.order) }, (_, i) => {
          const im = new Image(); im.src = api.approvedFrame(pid, cid, c.name, i + 1, c.rev)
          return im.decode().catch(() => {})
        })))
        qc.setQueryData(['playtest', pid, cid], fresh)
        void qc.invalidateQueries({ queryKey: ['project', pid], refetchType: 'none' })   // the motion cells' previews: re-read when that page is opened, not now (it refetched the whole app)
        pending.current = Object.fromEntries(Object.entries(pending.current).filter(([n, v]) => next[n] !== v))
        setBody(pending.current)
      } catch (e) { notify.fail('没存上', e) }
    }, 500)
  }
  // this character's own standing height; empty = taken from its four views
  const heightQ = useQuery({ queryKey: ['playtest-height', pid, cid], queryFn: () => api.standardHeight(pid, cid) })
  const saveHeight = async (text: string) => {
    const v = text.trim() === '' ? null : Number(text)
    if (v !== null && !(v >= 40 && v <= 400)) { notify.fail('身高要在 40 到 400 之间'); return }
    if (v === (heightQ.data?.height ?? null)) return
    setSaving(true)
    try {
      await api.setStandardHeight(pid, cid, v)
      await qc.invalidateQueries({ queryKey: ['playtest-height', pid, cid] })
      notify.ok(v === null ? '身高改回自动（取四面图）' : `标准身高 ${v}，点「统一身高」生效`)
    } catch (e) { notify.fail('没存上', e) } finally { setSaving(false) }
  }
  const normalize = async (undo: boolean) => {
    setSaving(true)
    try {
      const done = undo ? await api.undoNormalize(pid, cid) : await api.normalizeHeights(pid, cid)
      await qc.invalidateQueries({ queryKey: ['playtest', pid, cid] })
      await qc.invalidateQueries({ queryKey: ['project', pid] })
      notify.ok(done.length ? `${undo ? '已撤销' : '已统一'} ${done.length} 个格子` : '没有需要改的格子')
    } catch (e) { notify.fail('没成功', e) } finally { setSaving(false) }
  }
  const tuning = initial
  const checks = sourceCells.map(c => joins(c, leadsFrom(c, byName), tuning)).filter(js => js.length)
  const flagged = checks.filter(js => tone(worst(js)) === 'fail').length
  const check = !checks.length ? '暂无可检查的衔接' : flagged ? `${flagged} 个动作衔接需复核` : '衔接检查通过'
  const result = !passed ? '待人工验收' : !publish ? '无历史写入记录'
    : publish.note || (publish.written ? `上次写入 ${publish.written} 个文件` : '文件一致，无需更新')
  const pendingChanges = saving || Object.keys(body).length > 0

  const confirmVerdict = async () => {
    const confirmed = await ask(passed
      ? { title: '解锁这个角色？', description: '解锁后可以调整动作。游戏里已有的文件会保留。', confirmLabel: '解锁' }
      : { title: '确认验收当前已采用的动作？', description: `${check}。确认后将锁定此变体，并更新游戏中的同名角色文件。尚未首次导入的角色只会锁定，需要另行导入。`, confirmLabel: '验收并锁定' })
    if (!confirmed) return
    setSubmitting(true)
    setFailure('')
    try {
      const r = await api.setPlaytestPassed(pid, cid, !passed)
      if (r.publish?.note) notify.warn(r.publish.note)
      else notify.ok(r.passed ? '已验收并锁定' : '已解锁')
    } catch (e) {
      const message = passed ? '解锁失败' : '验收未完成，请检查写入结果后重试'
      setFailure(message)
      notify.fail(message, e)
    } finally {
      await Promise.all([qc.invalidateQueries({ queryKey: ['playtest', pid, cid] }), qc.invalidateQueries({ queryKey: ['project', pid] })])
      setSubmitting(false)
    }
  }

  return (
    <div className={cn(stack('sm'), 'min-h-0 w-full flex-1')}>
      <div className={row('xs', { align: 'center', wrap: true })}>
        <Button size="sm" variant={mode === 'join' ? 'default' : 'outline'} onClick={() => setMode('join')}>衔接检查</Button>
        <Button size="sm" variant={mode === 'play' ? 'default' : 'outline'} onClick={() => setMode('play')}>键盘试玩</Button>
        <Button size="sm" variant={mode === 'normal' ? 'default' : 'outline'} onClick={() => setMode('normal')}>法线</Button>
        <span className="ml-auto" />
        <label className={cn(row('xs', { align: 'center' }), 'text-sm')} title="这个角色站立时的身高（像素）。留空 = 自动取四面图的身高，这是全部动作唯一的标准。大人高、小孩矮就在这里分别设。">
          标准身高
          <Input disabled={locked || saving} key={heightQ.data?.height ?? 'auto'} className="h-8 w-20" type="number" min={40} max={400} placeholder="自动" defaultValue={heightQ.data?.height ?? ''} onBlur={e => saveHeight(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') e.currentTarget.blur() }} />
        </label>
        <Button size="sm" variant="secondary" disabled={locked || saving} title="直立动作（待机、走、跑、互动）统一到标准身高，标准默认取四面图；蹲姿、战斗类只在同一动作的各方向间对齐，其余靠手调（相差 2% 内的不动）" onClick={() => normalize(false)}>统一身高</Button>
        <Button size="sm" variant="ghost" disabled={locked || saving} title="回到统一之前" onClick={() => normalize(true)}>撤销统一</Button>
      </div>
      <div className={row('sm', { align: 'center', wrap: true })}>
        <InlineState>{pendingChanges ? '调整尚未保存' : check}</InlineState>
        <InlineState>{passed && '已验收 · 已锁定 · '}{result}</InlineState>
        {failure && <span role="alert" className="text-sm text-destructive">{failure}</span>}
        <Button className="ml-auto" size="sm" variant={passed ? 'outline' : 'default'} disabled={submitting || pendingChanges} onClick={confirmVerdict}>
          {submitting ? '处理中…' : passed ? '解锁' : '确认验收'}
        </Button>
      </div>
      {mode === 'join' && <JoinCheck locked={locked} pid={pid} cid={cid} cells={sourceCells} byName={byName} body={body} edit={edit} />}
      {mode === 'play' && <KeyPlay pid={pid} cid={cid} cells={cells} byName={byName} tuning={tuning} />}
      {mode === 'normal' && <NormalView locked={locked} pid={pid} cid={cid} cells={sourceCells} />}
    </div>
  )
}

function KeyPlay({ pid, cid, cells, byName, tuning }: { pid: string; cid: string; cells: PlayCell[]; byName: Map<string, PlayCell>; tuning: Record<string, CellFix> }) {
  const grips = useMemo(() => ['', ...new Set(cells.map(c => c.grip).filter((g): g is string => !!g))], [cells])
  const [zoom, setZoom] = useState(3)
  const [gripIx, setGripIx] = useState(0)
  const [battle, setBattle] = useState(false)

  // the game state lives in a ref: the loop reads it every frame, React only gets what the buttons show
  const game = useRef({ x: 0, y: 0, dir: 's' as Dir, action: null as null | { clip: string; t0: number }, held: [] as string[], t0: 0, name: '', sized: false })
  const live$ = useRef({ tuning, zoom, gripIx, battle, grips })
  live$.current = { tuning, zoom, gripIx, battle, grips }
  const canvas = useRef<HTMLCanvasElement>(null)
  const images = useRef(new Map<string, HTMLImageElement>())

  const idleH = (d: string) => (byName.get(`idle_${d}`) ?? byName.get('idle_s') ?? cells[0]).body_h

  // --- keys ---------------------------------------------------------------------------------
  useEffect(() => {
    const MOVE: Record<string, Dir> = { w: 'n', arrowup: 'n', s: 's', arrowdown: 's', a: 'w', arrowleft: 'w', d: 'e', arrowright: 'e' }
    const down = (e: KeyboardEvent) => {
      if (e.defaultPrevented || e.isComposing || e.ctrlKey || e.metaKey || e.altKey) return
      if (e.target instanceof Element && (e.target.closest('input, textarea, select, [contenteditable="true"], [role="dialog"], [role="menu"], [role="listbox"], [role="combobox"], [role="slider"]') ||
        (e.key === ' ' && e.target.closest('button, a, [role="tab"]')))) return
      const k = e.key.toLowerCase()
      const g = game.current
      if (MOVE[k] || k === ' ') e.preventDefault()
      if (MOVE[k]) { if (!g.held.includes(k)) g.held.push(k); return }
      if (e.repeat) return
      const act = (clip: string) => { if (!g.action) g.action = { clip, t0: performance.now() } }
      if (k === 'j' || k === ' ') act('attack')
      else if (k === 'k') act('cast')
      else if (k === 'e') act('interact')
      else if (k === 'h') act('hurt')
      else if (k === 'f') setBattle(b => !b)
      else if (k === 'g') setGripIx(i => (i + 1) % live$.current.grips.length)
      else if (k === 'q') setZoom(z => Math.min(6, z + 1))
      else if (k === 'r') setZoom(z => Math.max(1, z - 1))
    }
    const up = (e: KeyboardEvent) => { game.current.held = game.current.held.filter(h => h !== e.key.toLowerCase()) }
    const blur = () => { game.current.held = [] }
    window.addEventListener('keydown', down); window.addEventListener('keyup', up); window.addEventListener('blur', blur)
    return () => { window.removeEventListener('keydown', down); window.removeEventListener('keyup', up); window.removeEventListener('blur', blur) }
  }, [])

  // --- the loop -----------------------------------------------------------------------------
  useEffect(() => {
    let raf = 0, last = performance.now(), shift = false
    const sh = (e: KeyboardEvent) => { shift = e.shiftKey }
    window.addEventListener('keydown', sh); window.addEventListener('keyup', sh)
    const img = (cell: string, n: number) => {
      const key = `${cell}/${n}`
      let im = images.current.get(key)
      if (!im) { im = new Image(); im.src = api.approvedFrame(pid, cid, cell, n); images.current.set(key, im) }
      return im
    }
    // every frame of every cell is loaded up front: a frame that is still loading draws nothing, which showed as flicker
    for (const c of cells) for (let n = 1; n <= Math.max(...c.order); n++) img(c.name, n)
    let shown: HTMLImageElement | null = null   // the last picture drawn: kept on screen while the next one loads
    const frame = (now: number) => {
      raf = requestAnimationFrame(frame)
      const dt = Math.min(0.05, (now - last) / 1000); last = now
      const cv = canvas.current
      if (!cv) return
      const L = live$.current, g = game.current
      const wrap = cv.parentElement!
      if (cv.width !== wrap.clientWidth || cv.height !== wrap.clientHeight) { cv.width = wrap.clientWidth; cv.height = wrap.clientHeight }
      const ctx = cv.getContext('2d')!
      ctx.imageSmoothingEnabled = false
      if (!g.sized && cv.height > 100) { g.sized = true; setZoom(Math.max(1, Math.min(5, Math.floor(cv.height / (idleH('s') * 1.5))))) }   // the first size that fits the stage
      const Z = L.zoom
      const grip = L.grips[L.gripIx]
      const has = (n: string) => byName.has(n)
      const named = (clip: string, d: Dir) => {
        const withGrip = grip && PER_GRIP.has(clip) ? `${clip}@${grip}_${d}` : ''
        return withGrip && has(withGrip) ? withGrip : `${clip}_${d}`
      }

      // what plays now
      let name: string, loop = true
      const moving = g.held.length > 0 && !g.action
      if (moving) {
        const ax = g.held.filter(k => ['a', 'd', 'arrowleft', 'arrowright'].includes(k)), ay = g.held.filter(k => ['w', 's', 'arrowup', 'arrowdown'].includes(k))
        const vx = (ax.includes('d') || ax.includes('arrowright') ? 1 : 0) - (ax.includes('a') || ax.includes('arrowleft') ? 1 : 0)
        const vy = (ay.includes('s') || ay.includes('arrowdown') ? 1 : 0) - (ay.includes('w') || ay.includes('arrowup') ? 1 : 0)
        const lastKey = g.held[g.held.length - 1]
        const horizontal = ['a', 'd', 'arrowleft', 'arrowright'].includes(lastKey)
        if (vx || vy) g.dir = horizontal && vx ? (vx > 0 ? 'e' : 'w') : vy ? (vy > 0 ? 's' : 'n') : vx > 0 ? 'e' : 'w'
        const sp = (shift && has(`run_${g.dir}`) ? RUN_PX : WALK_PX) * Z * dt / Math.hypot(vx || 0.0001, vy || 0.0001)
        const mx = Math.max(0, cv.width / 2 - 40 * Z), top = Math.min(0, -cv.height / 2 + idleH(g.dir) * Z + 14), bottom = cv.height / 2 - 14
        g.x = Math.max(-mx, Math.min(mx, g.x + vx * sp))
        g.y = Math.max(top, Math.min(bottom, g.y + vy * sp))
        name = shift && has(`run_${g.dir}`) ? `run_${g.dir}` : `walk_${g.dir}`
      } else if (g.action) {
        name = named(g.action.clip, g.dir)
        if (!has(name)) { notify.warn(`没有这个动作：${CLIP_LABEL[g.action.clip] ?? g.action.clip}${grip ? ' · ' + (GRIP_LABEL[grip] ?? grip) : ''}`); g.action = null; name = `idle_${g.dir}` }
        loop = false
      } else name = L.battle ? named('battle_idle', g.dir) : `idle_${g.dir}`
      if (!has(name)) name = has(`idle_${g.dir}`) ? `idle_${g.dir}` : cells[0].name
      const c = byName.get(name)!
      if (name !== g.name) { g.name = name; g.t0 = now }
      let t = now - (g.action && !g.held.length ? g.action.t0 : g.t0)
      const total = c.ms.reduce((a, b) => a + b, 0)
      if (!loop && t >= total) { g.action = null; t = total - 1 }
      if (loop) t %= total
      let ix = 0, acc = 0
      while (ix < c.ms.length - 1 && acc + c.ms[ix] <= t) acc += c.ms[ix++]
      const fr = img(c.name, c.order[ix])

      // stage
      ctx.clearRect(0, 0, cv.width, cv.height)
      const tile = 16 * Z
      for (let ty = 0; ty < cv.height / tile + 1; ty++) for (let tx = 0; tx < cv.width / tile + 1; tx++) {
        ctx.fillStyle = (tx + ty) % 2 ? 'rgba(128,128,128,0.10)' : 'rgba(128,128,128,0.04)'
        ctx.fillRect(tx * tile, ty * tile, tile, tile)
      }
      const px = cv.width / 2 + g.x, py = cv.height / 2 + g.y   // the pivot: bottom centre of the cell, like the game's
      const f = fixOf(L.tuning, c.name)
      const w = c.cell[0] * f.scale * Z, h = c.cell[1] * f.scale * Z
      if (fr.complete && fr.naturalWidth > 0) shown = fr
      if (shown) ctx.drawImage(withBlackEdges(shown), px - w / 2 + f.dx * Z, py - h - f.dy * Z, w, h)
      ctx.font = '12px ui-monospace, monospace'
      ctx.fillStyle = 'rgba(200,200,200,0.9)'
      ctx.fillText(`${label(c)} ${c.direction.toUpperCase()}`, 10, 18)
    }
    raf = requestAnimationFrame(frame)
    return () => { cancelAnimationFrame(raf); window.removeEventListener('keydown', sh); window.removeEventListener('keyup', sh) }
  }, [pid, cid, byName, cells]) // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <div className={cn(stack('sm'), 'min-h-0 min-w-0 flex-1')}>
      <div className="relative min-h-72 flex-1 overflow-hidden rounded-lg bg-muted/30">
        <canvas ref={canvas} className="pixel absolute inset-0 size-full" data-testid="playtest-stage" />
      </div>
      <div className={cn(row('md', { align: 'center', wrap: true }), 'text-sm')}>
        <span className={row('xs', { align: 'center' })}>握法
          {grips.map((g, i) => <Button key={g} size="sm" variant={i === gripIx ? 'default' : 'outline'} onClick={() => setGripIx(i)}>{GRIP_LABEL[g] ?? g}</Button>)}
        </span>
        <Button size="sm" variant={battle ? 'default' : 'outline'} onClick={() => setBattle(b => !b)}>战斗姿态</Button>
        <span className={row('xs', { align: 'center' })}>画面 {zoom}×
          <Button size="icon-sm" variant="outline" aria-label="缩小画面" onClick={() => setZoom(z => Math.max(1, z - 1))}><MinusIcon /></Button>
          <Button size="icon-sm" variant="outline" aria-label="放大画面" onClick={() => setZoom(z => Math.min(6, z + 1))}><PlusIcon /></Button>
        </span>
      </div>
      <div className={cn(row('md', { wrap: true }), 'text-xs text-muted-foreground')}>
        {KEYMAP.map(k => (
          <span key={k.does} className={row('xs', { align: 'center' })}>
            {k.keys.map(x => <Kbd key={x}>{x}</Kbd>)}{k.also && <>/ <Kbd>{k.also}</Kbd></>} {k.does}
          </span>
        ))}
      </div>
    </div>
  )
}
