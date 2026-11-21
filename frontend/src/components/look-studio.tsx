// The look of a design-sheet draw, played rather than filled in. Every parameter is picked by looking at it, but only where a picture
// says more than a word: build and proportions are a lineup of small figures (a height chart), colours are swatches, and everything
// else is an emoji chip (a wall of near-identical figures was too dense to read). Dragging across a chart or a chip row scrubs through it, hovering an option lets the stage figure try it on, and every pick
// ticks and squashes the figure (and beeps if sound is on). A parameter left unset is "random": the stage figure keeps trying its
// options on it, which is exactly what the draw will do. The table of parameters comes from the backend.
import { useQuery } from '@tanstack/react-query'
import { motion, useAnimationControls } from 'motion/react'
import { DicesIcon, Volume2Icon, VolumeXIcon, XIcon } from 'lucide-react'
import { memo, useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Muted, row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { ScrollHint } from '@/components/scroll-hint'
import { FULL_BOX, LookFigure } from '@/components/look-figure'
import { HAIR, SKIN, TONE, type Look } from '@/components/look-palette'
import { setSound, soundOn, lock, rattle, tick, unlock } from '@/lib/blip'
import { cn } from '@/lib/utils'
import { api, type SheetPromptPreview } from '@/api'

export type { Look }

type Param = { key: string; label: string; options: string[] }
type CreatureLook = NonNullable<SheetPromptPreview['creature_look']>
type Preview = { key: string; value: string } | null

// how each parameter is drawn: a figure per option (the lineups), a colour swatch, or an emoji chip
const KIND: Record<string, 'full' | 'chip' | 'swatch'> = {
  ratio: 'full', build: 'full', hair_color: 'swatch', skin: 'swatch', tone: 'swatch',
  sex: 'chip', age: 'chip', hair_style: 'chip', face: 'chip', outfit: 'chip', carry: 'chip',
}
const EMOJI: Record<string, Record<string, string>> = {
  sex: { 男: '♂️', 女: '♀️' },
  age: { 少年: '🧒', 青年: '🧑', 中年: '🧔', 老年: '👴' },
  hair_style: { 短发: '✂️', 长发: '💇', 马尾: '🎀', 辫子: '🪢', 卷发: '🌀', 光头: '🥚' },
  face: { 胡子: '🧔', 疤痕: '🩹', 眼镜: '👓', 无特别: '🙂' },
  outfit: { 轻甲: '🛡️', 布袍: '👘', 旅行斗篷: '🧥', 工匠围裙: '🔧', 猎人皮甲: '🦌' },
  carry: { 背包: '🎒', 长剑: '⚔️', 弓: '🏹', 法杖: '🪄', 提灯: '🏮', 书: '📖', 锤: '🔨', 匕首: '🗡️', 空手: '✋' },
}
const SCRUB = new Set(['age', 'ratio', 'build'])        // ordered: one drag sweeps across them
// each group is two columns, filled in pairs (the order below); a long chip row takes the whole width
const GROUPS = [
  { title: '身形', keys: ['sex', 'age', 'ratio', 'build'] },
  { title: '头部', keys: ['hair_style', 'face', 'hair_color', 'skin'] },
  { title: '穿着与随身', keys: ['outfit', 'tone', 'carry'] },
]
const WIDE = new Set(['carry'])
const SWATCHES: Record<string, Record<string, string>> = { hair_color: HAIR, tone: TONE, skin: SKIN, creature_tone: TONE }
const reduced = () => typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
const short = (o: string) => o.replace(' 头身', '')

const SAVE_AFTER_MS = 400   // a burst of changes is saved once, this long after the last one (a drag ending saves at once)

/** `below` goes under the figure in the left column (the prompt that will be sent, the custom prompt). */
export function LookStudio({ look: saved, onChange, below, creature, name }: {
  look: Look; onChange: (next: Look) => void; below?: ReactNode; creature?: CreatureLook | null; name?: string
}) {
  const human = creature === undefined
  const { data: humanParams = [] } = useQuery({ queryKey: ['look-params'], queryFn: api.lookParams, staleTime: Infinity, enabled: human })
  // What is on screen is a local draft, so dragging is instant and never waits for the server; saving is separate and debounced.
  const [draft, setDraft] = useState<Look | null>(null)
  const look = draft ?? saved
  const unsaved = useRef<Look | null>(null)
  const saveTimer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const onChangeRef = useRef(onChange)
  useEffect(() => { onChangeRef.current = onChange })
  const flush = useCallback(() => {
    clearTimeout(saveTimer.current)
    if (unsaved.current) { const next = unsaved.current; unsaved.current = null; onChangeRef.current(next) }
  }, [])
  const change = useCallback((next: Look, now = false) => {
    setDraft(next)
    unsaved.current = next
    clearTimeout(saveTimer.current)
    if (now) flush(); else saveTimer.current = setTimeout(flush, SAVE_AFTER_MS)
  }, [flush])
  useEffect(() => flush, [flush])   // closing the dialog saves whatever is still pending

  const [preview, setPreview] = useState<Preview>(null)
  const [fast, setFast] = useState(false)
  const controls = useAnimationControls()
  const fastTimer = useRef<ReturnType<typeof setTimeout>>(undefined)
  useEffect(() => () => clearTimeout(fastTimer.current), [])
  const squash = useCallback(() => void controls.start({ scaleY: [1, 0.94, 1.03, 1], scaleX: [1, 1.04, 0.98, 1], transition: { duration: 0.32 } }), [controls])

  // the latest look, for the stable callbacks the memoised tiles hold
  const lookRef = useRef(look)
  useEffect(() => { lookRef.current = look })
  const pick = useCallback((key: string, value: string | null, i = 0, n = 1) => {
    const cur = lookRef.current
    const next = { ...cur }
    if (value == null) { delete next[key]; unlock() }
    else if (cur[key] === value) return
    else { if (!cur[key]) lock(); else tick(i, n); next[key] = value }
    lookRef.current = next
    change(next, !human)
    if (human) squash()
  }, [change, human, squash])
  const toggle = useCallback((key: string, value: string, i: number, n: number) => pick(key, lookRef.current[key] === value ? null : value, i, n), [pick])
  const rerollGroup = (keys: string[]) => {
    const next = { ...look }
    keys.forEach(k => delete next[k])
    unlock()
    change(next, true)
    if (human) squash()
  }
  const rollAll = () => {
    change({}, true)
    rattle()
    setFast(true)
    clearTimeout(fastTimer.current)
    fastTimer.current = setTimeout(() => setFast(false), 700)
    squash()
  }

  const form = look.creature_form ?? creature?.default_form ?? ''
  const params = human ? humanParams : creature ? [...creature.common, ...(creature.by_form[form] ?? [])] : []
  const byKey = new Map(params.map(p => [p.key, p]))
  const known = new Set(GROUPS.flatMap(g => g.keys))
  const groups = (human ? [
    ...GROUPS.map(g => ({ title: g.title, items: g.keys.map(k => byKey.get(k)).filter((p): p is Param => !!p) })),
    { title: '其他', items: params.filter(p => !known.has(p.key)) },
  ] : [{ title: '生物外观', items: params }]).filter(g => g.items.length)

  // Fills its parent's height (§157): the figure and the prompts on the left, the pickers on the right. Only the prompt text and, when
  // the window is short, the picker column scroll; the picker column keeps room at the bottom for the floating draw controls.
  return (
    <div className="grid min-h-0 gap-6 max-sm:overflow-y-auto sm:h-full sm:grid-cols-[14rem_minmax(0,1fr)]" data-testid="look-params">
      {human
        ? <Stage look={look} preview={preview} params={params} fast={fast} controls={controls} onRoll={rollAll}>{below}</Stage>
        : <div className={cn(stack('sm'), 'min-h-0')}>
            <div className={cn(stack('xs'), 'shrink-0 rounded-md bg-muted/40 p-3')}>
              <span className="text-sm font-medium">{name}</span>
              <Muted size="sm">{form || '形态按设定'}{form && !look.creature_form ? ' · 按设定' : ''}</Muted>
            </div>
            <div className={cn(stack('xs'), 'min-h-0 flex-1')}>{below}</div>
          </div>}
      <ScrollHint bottomInset={44} innerClassName={cn(stack('lg'), 'pb-24 pr-2')}>
        {groups.map(g => {
          const locked = g.items.filter(p => look[p.key]).length
          return (
            <section key={g.title} className={stack('xs')}>
              <div className={cn(row('xs', { align: 'center' }), 'h-6 border-b border-foreground/10')}>
                <h3 className="flex-1 text-xs font-semibold tracking-wide">{g.title}</h3>
                {locked > 0 && <Button size="xs" variant="ghost"
                  onClick={() => rerollGroup((creature ? [...creature.common, ...Object.values(creature.by_form).flat()] : g.items).map(p => p.key))}>
                  {human ? <><DicesIcon data-icon="inline-start" />本组随机</> : '恢复按设定'}
                </Button>}
              </div>
              <div className="grid grid-cols-2 gap-x-6 gap-y-2">
                {g.items.map(p => (
                  <div key={p.key} className={cn('min-w-0', WIDE.has(p.key) && 'col-span-2')}>
                    <Picker param={p} look={look} onPick={pick} onToggle={toggle} onPreview={setPreview} onCommit={flush}
                      fallback={human ? undefined : p.key === 'creature_form' && creature?.default_form ? creature.default_form : '按设定'} />
                  </div>
                ))}
              </div>
            </section>
          )
        })}
      </ScrollHint>
    </div>
  )
}

/** The paper-doll and what goes with it. It owns the fast beat, so the pickers beside it do not re-render on every tick. */
function Stage({ look, preview, params, fast, controls, onRoll, children }: { look: Look; preview: Preview; params: Param[]; fast: boolean; controls: ReturnType<typeof useAnimationControls>; onRoll: () => void; children?: ReactNode }) {
  const [beat, setBeat] = useState(0)      // advances on a timer; undecided parameters show option (beat + their own offset)
  const [sound, setSoundState] = useState(soundOn)
  useEffect(() => {
    if (reduced()) return
    const id = setInterval(() => setBeat(b => b + 1), fast ? 110 : 1100)
    return () => clearInterval(id)
  }, [fast])
  const lockedCount = params.filter(p => look[p.key]).length
  // what the figure wears: the hovered option, else the locked value, else a rotating one for a parameter still on random
  const shown: Look = {}
  params.forEach((p, i) => { shown[p.key] = preview?.key === p.key ? preview.value : look[p.key] ?? p.options[(beat + i * 3) % p.options.length] })
  return (
    <div className={cn(stack('sm'), 'min-h-0')}>
      <div className="relative aspect-square shrink-0 overflow-hidden rounded-xl bg-[radial-gradient(ellipse_at_50%_85%,var(--color-muted),transparent_70%)] bg-muted/40">
        <motion.div animate={controls} className="absolute inset-0" style={{ transformOrigin: '50% 92%' }}><LookFigure look={shown} /></motion.div>
        <span className="absolute left-2 top-2 text-xs text-muted-foreground">{preview ? '试穿中' : lockedCount ? `已锁定 ${lockedCount} 项` : '全部随机中'}</span>
        <Button size="icon-xs" variant="ghost" className="absolute right-1.5 top-1.5" aria-pressed={sound} aria-label={sound ? '关闭音效' : '打开音效'} title={sound ? '关闭音效' : '打开音效'}
          onClick={() => { setSound(!sound); setSoundState(!sound) }}>
          {sound ? <Volume2Icon /> : <VolumeXIcon />}
        </Button>
      </div>
      <Button size="sm" variant="outline" className="shrink-0" onClick={onRoll} disabled={!lockedCount && !fast}><DicesIcon data-icon="inline-start" />全部随机</Button>
      {children && <div className={cn(stack('xs'), 'min-h-0 flex-1')}>{children}</div>}
    </div>
  )
}

type PickerProps = {
  param: Param
  fallback?: string
  look: Look
  onPick: (key: string, value: string | null, i?: number, n?: number) => void
  onToggle: (key: string, value: string, i: number, n: number) => void
  onPreview: (p: Preview) => void
  onCommit: () => void
}

function Picker({ param: p, look, onPick, onToggle, onPreview, onCommit, fallback }: PickerProps) {
  const on = look[p.key]
  const kind = SWATCHES[p.key] ? 'swatch' : fallback === undefined ? KIND[p.key] ?? 'full' : 'chip'
  const n = p.options.length
  const scrub = SCRUB.has(p.key)
  const dragging = useRef(false)
  // a drag across an ordered chart picks whichever tile is under the pointer; it saves when the pointer lifts
  const sweep = (e: React.PointerEvent) => {
    if (!dragging.current) return
    const el = document.elementFromPoint(e.clientX, e.clientY)?.closest<HTMLElement>(`[data-opt][data-param="${p.key}"]`)
    if (el) onPick(p.key, p.options[Number(el.dataset.opt)], Number(el.dataset.opt), n)
  }
  const end = () => { if (dragging.current) { dragging.current = false; onCommit() } }
  const tiles = (
    kind === 'swatch'
      ? (
        <div className={row('sm', { wrap: true })}>
          {p.options.map((o, k) => (
            <Press key={o} title={o} aria-label={o} aria-pressed={on === o} data-param={p.key} data-opt={k} onClick={() => onToggle(p.key, o, k, n)}
              onPointerEnter={e => e.pointerType === 'mouse' && onPreview({ key: p.key, value: o })} onPointerLeave={() => onPreview(null)}
              className={cn('size-7 rounded-full ring-offset-2 ring-offset-background transition-transform hover:scale-110', on === o && 'ring-2 ring-foreground')}
              style={{ background: SWATCHES[p.key]?.[o] ?? '#888' }} />
          ))}
        </div>
      )
      : (
        <div className={cn(kind === 'full' ? 'relative rounded-xl bg-muted/30 px-1.5 pt-3' : row('xs', { wrap: true }), kind === 'full' && 'grid')} data-testid={`look-${p.key}`}
          style={kind === 'full' ? { gridTemplateColumns: `repeat(${n}, minmax(0, 1fr))` } : undefined}
          onPointerMove={scrub ? sweep : undefined} onPointerUp={scrub ? end : undefined} onPointerCancel={scrub ? end : undefined}>
          {kind === 'full' && <span aria-hidden className="pointer-events-none absolute inset-x-3 bottom-7 h-px bg-foreground/15" />}
          {p.options.map((o, k) => (
            <Tile key={o} pkey={p.key} option={o} index={k} count={n} kind={kind} look={look} active={on === o} anyActive={!!on} scrub={scrub}
              onToggle={onToggle} onPreview={onPreview} onDown={scrub ? () => { dragging.current = true } : undefined} />
          ))}
        </div>
      )
  )
  return (
    <div className={stack('xs')} data-param={p.key}>
      <div className={cn(row('xs', { align: 'center' }), 'h-6')}>
        <span className={cn('flex-1 text-xs', on ? 'font-medium' : 'text-muted-foreground')}>{p.label}</span>
        {on
          ? <Button size="xs" variant="ghost" aria-label={`${p.label}改回${fallback === undefined ? '随机' : '按设定'}`} onClick={() => onPick(p.key, null)}>{short(on)}<XIcon data-icon="inline-end" /></Button>
          : <span className={cn(row('xs', { align: 'center' }), 'text-xs text-muted-foreground')}>
              {fallback === undefined ? <><DicesIcon className="size-3" />随机</> : fallback}
            </span>}
      </div>
      {tiles}
    </div>
  )
}

/** One option: a small figure wearing it (the lineups) or an emoji chip. Memoised: the whole panel re-renders on every pick. */
const Tile = memo(function Tile({ pkey, option, index, count, kind, look, active, anyActive, scrub, onToggle, onPreview, onDown }: {
  pkey: string; option: string; index: number; count: number; kind: 'full' | 'chip' | 'swatch'; look: Look; active: boolean; anyActive: boolean; scrub: boolean
  onToggle: PickerProps['onToggle']; onPreview: PickerProps['onPreview']; onDown?: () => void
}) {
  const handlers = {
    'aria-pressed': active, 'aria-label': option, title: option, 'data-opt': index, 'data-param': pkey,
    onClick: (e: React.MouseEvent) => { if (!scrub || e.detail === 0) onToggle(pkey, option, index, count) },
    onPointerDown: (e: React.PointerEvent) => { if (scrub && e.button === 0) { onDown?.(); onToggle(pkey, option, index, count); (e.target as Element).releasePointerCapture?.(e.pointerId) } },
    onPointerEnter: (e: React.PointerEvent) => { if (e.pointerType === 'mouse') onPreview({ key: pkey, value: option }) },
    onPointerLeave: () => onPreview(null),
  }
  if (kind === 'chip') {
    return (
      <Press {...handlers}
        className={cn(row('xs', { align: 'center' }), 'h-7 rounded-full button-surface bg-muted/40 px-3 text-center text-xs text-muted-foreground transition-colors hover:bg-muted/70',
          active && 'bg-muted font-medium text-foreground ring-2 ring-inset ring-foreground')}>
        {EMOJI[pkey]?.[option] && <span className="text-base leading-none">{EMOJI[pkey][option]}</span>}{short(option)}
      </Press>
    )
  }
  // a lineup: figures stand on one floor line; the picked one is lit and named in a pill, the rest dim until hovered. Unpicked parameters
  // wear a default outfit with colour, so build and proportions read instead of a pale robe hiding them.
  const worn: Look = { tone: '蓝', outfit: '猎人皮甲', ...look, [pkey]: option }
  return (
    <Press {...handlers} className={cn(stack('xs', 'center'), 'group relative rounded-lg text-center text-[11px] text-muted-foreground outline-none')}>
      <span aria-hidden className={cn('pointer-events-none absolute inset-x-0 bottom-7 top-0 rounded-lg opacity-0 transition-opacity',
        'bg-[radial-gradient(ellipse_at_50%_100%,color-mix(in_oklab,var(--color-foreground)_16%,transparent),transparent_72%)]', active && 'opacity-100')} />
      <span className={cn('relative block h-24 w-full text-foreground transition duration-150 group-hover:-translate-y-0.5 group-hover:opacity-100 group-focus-visible:opacity-100',
        anyActive && !active && 'opacity-55', active && '-translate-y-0.5')}>
        <LookFigure look={worn} still viewBox={FULL_BOX} ruler={pkey === 'ratio'} />
      </span>
      <span className={cn('relative mb-1 h-5 rounded-full px-2 leading-5 transition-colors', active ? 'bg-foreground font-medium text-background' : 'group-hover:text-foreground')}>{short(option)}</span>
    </Press>
  )
})
