// The design-sheet step (handbook §59.40-§59.43): a family tree around one focused sheet. When the focus has variants they are the
// centre of the page: the focus shrinks to a small reference pinned top-left, its variants are big on the right and joined to it by
// curves, and the whole page scrolls. A focus with nothing made from it is shown big, with the sheets it descends from small on its
// left and a dashed "make something from this" slot on its right. Sheets drawn from scratch sit in a rail on the left, each counting its
// variants. Drawing new sheets is the "+" above the rail: a dialog with the look, the prompts and the count (inline while there are no sheets yet).
import { motion } from 'motion/react'
import { CheckIcon, GitBranchIcon, GitCompareIcon, PlusIcon, XIcon } from 'lucide-react'
import { useState } from 'react'
import { DrawControls, useDrawCount } from '@/components/draw-controls'
import { DrawProgress } from '@/components/draw-progress'
import { EdgeBlur } from '@/components/edge-blur'
import { ImageZoom, type Zoom } from '@/components/image-zoom'
import { Muted, row, stack } from '@/components/layout'
import { Links } from '@/components/links'
import { OriginButton } from '@/components/origin-button'
import { CHIP, Pop, Ring } from '@/components/tile'
import { Workspace } from '@/components/workspace'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { cn } from '@/lib/utils'
import { api, type CharacterDetail, type SheetRow } from './api'
import { useCharacterMutations } from './queries'
import { SheetPrompts } from './SheetPrompts'

// cards that change place glide there: `layout="position"` animates the move only (never the size, so nothing stretches), and the
// tween has no overshoot, so nothing bounces
const GLIDE = { type: 'tween', duration: 0.22, ease: [0.22, 1, 0.36, 1] } as const

/** A tile is a fixed 3:2 box but the drawn sheets are 1.46-1.56:1, so `object-contain` leaves bars above and below. A finished sheet's
 *  tile is the chroma key colour itself, so the bars read as part of the picture; a sheet still drawing keeps the neutral stage. */
const TILE_BG = (s: SheetRow) => (s.status === 'done' ? 'bg-sheet-key' : 'bg-stage')

const parentOf =(s: SheetRow) => s.origin?.edit_of ?? s.origin?.variant_of ?? null

export function SheetStep({ pid, ch, onApproved }: { pid: string; ch: CharacterDetail; onApproved: () => void }) {
  // rejected draws are gone from the roster card too (wb_roster.py); showing them here made the asset look drawn when it is not
  const sheets = ch.sheets.filter(s => s.pick !== 'rejected')
  const byId = new Map(sheets.map(s => [s.id, s]))
  const [focusId, setFocusId] = useState<number | null>(null)
  const done = sheets.filter(s => s.status === 'done')
  const focus = byId.get(focusId ?? -1) ?? byId.get(ch.sheet_id ?? -1) ?? done[done.length - 1] ?? null
  const [zoom, setZoom] = useState<Zoom | null>(null)
  const open = (s: SheetRow) => setZoom({ src: api.sheetImage(pid, s.id), title: `${ch.name} · 设计稿 #${s.id}` })

  const chain: SheetRow[] = []   // the sheets the focus descends from, oldest first
  for (let p = focus && byId.get(parentOf(focus) ?? -1); p && chain.length < 6; p = byId.get(parentOf(p) ?? -1)) chain.unshift(p)
  const kidsOf = (id: number) => sheets.filter(s => parentOf(s) === id)
  const children = focus ? kidsOf(focus.id) : []
  // the strip lists only the sheets drawn from scratch; what was made from them hangs off the tree, counted on the badge
  const roots = sheets.filter(s => !byId.has(parentOf(s) ?? -1))
  const descendants = (id: number): number => kidsOf(id).reduce((n, c) => n + 1 + descendants(c.id), 0)
  const rootOfFocus = focus ? (chain[0] ?? focus).id : null

  // a variant that has variants of its own opens as the new focus; one without opens its branch panel right beside it
  const [branchId, setBranchId] = useState<number | null>(null)
  const card = (s: SheetRow, parent?: SheetRow) => {
    const n = kidsOf(s.id).length
    return (
      <SheetCard pid={pid} ch={ch} s={s} parent={parent} approved={s.id === ch.sheet_id} onZoom={() => open(s)} onApproved={onApproved}
        onFocus={s.id === focus?.id ? undefined : n > 0 ? () => setFocusId(s.id) : () => setBranchId(branchId === s.id ? null : s.id)}
        variants={n} branching={branchId === s.id} />
    )
  }

  const [drawOpen, setDrawOpen] = useState(false)
  const rail = sheets.length > 0 && (
    <div className={cn(stack('xs'), 'min-h-0 w-36 shrink-0 border-r pr-3')} data-testid="sheet-strip-rail">
      <div className={row('xs', { align: 'center' })}>
        <Muted size="sm" className="flex-1" title="点一张设为焦点，它的变体会在右边展开">从零抽的稿</Muted>
        <Button size="icon-sm" variant="ghost" aria-label="抽新设计稿" title="抽新设计稿" onClick={() => setDrawOpen(true)}><PlusIcon /></Button>
      </div>
      {/* the rail runs to the window's bottom edge; the padding keeps the last tile clear of it */}
      <div className={cn(stack('sm'), 'min-h-0 flex-1 overflow-y-auto pb-8 pt-1')} data-testid="sheet-strip">
        {[...roots].reverse().map(s => {
          const n = descendants(s.id)
          return (
            <button key={s.id} type="button" onClick={() => setFocusId(s.id)} aria-pressed={s.id === rootOfFocus} aria-label={`设计稿 #${s.id}${n ? `，${n} 个变体` : ''}`}
              className={cn('group relative aspect-[3/2] w-full shrink-0 overflow-hidden rounded-md', TILE_BG(s))}>
              {s.status === 'done' ? <img src={api.sheetImage(pid, s.id)} alt="" loading="lazy" className="pixel size-full object-contain" />
                : <span className="grid size-full place-items-center text-[10px] text-white/60">{s.status === 'failed' ? '失败' : '生成中'}</span>}
              {s.id === ch.sheet_id && <span className="absolute right-0.5 top-0.5 rounded bg-pass p-0.5 text-background"><CheckIcon className="size-3" /></span>}
              {n > 0 && <span className="absolute bottom-0.5 right-0.5 rounded bg-black/70 px-1.5 text-[11px] text-white">{n} 个变体</span>}
              {/* an inset ring is painted under the picture, so the border is its own layer on top */}
              <Ring className={s.id === rootOfFocus ? 'ring-white' : 'ring-transparent group-hover:ring-foreground/50'} />
            </button>
          )
        })}
      </div>
    </div>
  )

  return (
    <>
    <Workspace rail={rail} data-testid="sheet-step">
      {!sheets.length && <DrawPanel pid={pid} ch={ch} />}
      {!focus
        ? <Muted size="sm">{sheets.length ? '设计稿正在生成……' : '还没有设计稿：在上面设好外观，点「抽设计稿」。'}</Muted>
        : children.length > 0
          ? (
            // the variants are the point: the focus is only the reference, small and pinned to the top-left
            <Links className="grid grid-cols-[14rem_minmax(0,1fr)] items-start gap-x-16" data-testid="sheet-family">
              <div className={cn(stack('sm'), 'sticky top-0')}>
                {chain.map(a => <SmallTile key={a.id} pid={pid} s={a} onClick={() => setFocusId(a.id)} />)}
                <div data-from="down" className={cn('relative aspect-[3/2] overflow-hidden rounded-md', TILE_BG(focus))} data-testid="sheet-focus" data-sheet={focus.id}>
                  <Picture pid={pid} s={focus} onClick={() => open(focus)} />
                  <Ring className="ring-foreground" />
                  <div className={cn(CHIP, 'left-1.5 top-1.5')}><span className="px-1.5 text-xs">#{focus.id}</span><OriginButton origin={focus.origin} title={`设计稿 #${focus.id}`} /></div>
                  {focus.id === ch.sheet_id && <span className={cn(CHIP, 'bottom-1.5 right-1.5 px-2 text-xs text-pass')}>已定稿</span>}
                </div>
                {/* the reference's own branch panel sits right under it (not in the grid of its variants, where it read as the last variant's) */}
                {focus.status === 'done' && !children.some(c => c.id === branchId) && <Pop key="focus-branch"><Branch pid={pid} ch={ch} from={focus} attached /></Pop>}
                <Muted>{chain.length ? '上面是它的来源，' : ''}这张是参考，右边是出自它的稿。</Muted>
              </div>
              <div className="grid min-w-0 flex-1 grid-cols-[repeat(auto-fill,minmax(min(100%,16rem),1fr))] gap-6" aria-label="出自它的">
                <>
                  {children.map(c => (
                    // a variant's own branch panel opens right under it, in the same cell, so the two read as one thing
                    <motion.div key={c.id} layout="position" transition={GLIDE} className={cn(stack('sm'), 'min-w-0')}>
                      {card(c, focus)}
                      {branchId === c.id && c.status === 'done' && <Pop key={`b${c.id}`}><Branch pid={pid} ch={ch} from={c} attached /></Pop>}
                    </motion.div>
                  ))}
                </>
              </div>
            </Links>
          )
          : (
            <Links className="flex flex-wrap items-start gap-x-20 gap-y-4" data-testid="sheet-family">
              {chain.length > 0 && (
                <div className={cn(stack('sm'), 'w-40 shrink-0')} aria-label="来源">
                  {chain.map((a, i) => <SmallTile key={a.id} pid={pid} s={a} link={i === chain.length - 1 ? 'up' : undefined} onClick={() => setFocusId(a.id)} />)}
                </div>
              )}
              <div className="min-w-[16rem] max-w-xl flex-1 basis-80" data-testid="sheet-focus" data-sheet={focus.id}>{card(focus, chain[chain.length - 1])}</div>
              {focus.status === 'done' && <div className="w-60 shrink-0"><Branch pid={pid} ch={ch} from={focus} /></div>}
            </Links>
          )}
    </Workspace>
      <Dialog open={drawOpen} onOpenChange={setDrawOpen}>
        <DialogContent className="flex max-h-[88vh] flex-col overflow-hidden border ring-0 [clip-path:inset(0_round_14px)] sm:max-w-4xl">
          <DialogHeader><DialogTitle>抽新设计稿</DialogTitle></DialogHeader>
          <DrawPanel pid={pid} ch={ch} onDrawn={() => setDrawOpen(false)} />
        </DialogContent>
      </Dialog>
      <ImageZoom zoom={zoom} onClose={() => setZoom(null)} />
    </>
  )
}

/** The picture of a sheet in a tile: the image, or the failure, or the progress of a draw in flight. */
function Picture({ pid, s, onClick }: { pid: string; s: SheetRow; onClick?: () => void }) {
  if (s.status === 'done') {
    return (
      <button type="button" className="absolute inset-0 cursor-pointer" aria-label={`设计稿 #${s.id}`} onClick={onClick}>
        <img src={api.sheetImage(pid, s.id)} alt={`设计稿 #${s.id}`} loading="lazy" className="pixel size-full object-contain" />
      </button>
    )
  }
  return (
    <span className="absolute inset-0 grid place-items-center text-white/70">
      {s.status === 'failed' ? <span className="px-2 text-center text-xs">失败：{s.error}</span> : <DrawProgress status={s.status} progress={s.progress} />}
    </span>
  )
}

function SmallTile({ pid, s, link, onClick }: { pid: string; s: SheetRow; link?: string; onClick: () => void }) {
  return (
    <button type="button" onClick={onClick} aria-label={`来源：设计稿 #${s.id}`} title={`#${s.id}，点一下设为焦点`} data-from={link}
      className={cn('group relative block aspect-[3/2] w-full overflow-hidden rounded-md opacity-80 hover:opacity-100', TILE_BG(s))}>
      <img src={api.sheetImage(pid, s.id)} alt="" loading="lazy" className="pixel size-full object-contain" />
      <Ring className="ring-transparent group-hover:ring-foreground/50" />
      <span className="absolute left-1 top-1 rounded bg-black/60 px-1 text-[10px] text-white">#{s.id}</span>
    </button>
  )
}

/** One sheet with its actions on the four corners: id / origin, discard, branch from it, adopt; compare against what it came from. */
function SheetCard({ pid, ch, s, parent, approved, variants, branching, onZoom, onApproved, onFocus }: {
  pid: string; ch: CharacterDetail; s: SheetRow; parent?: SheetRow; approved: boolean; variants: number; branching: boolean
  onZoom: () => void; onApproved: () => void; onFocus?: () => void
}) {
  const m = useCharacterMutations(pid, ch.id)
  const [compare, setCompare] = useState(false)
  const [pos, setPos] = useState(50)
  const canCompare = s.status === 'done' && parent?.status === 'done' && s.origin?.edit_of != null
  const comparing = compare && canCompare
  const note = s.origin?.edit_of != null ? `改自 #${s.origin.edit_of}：${s.origin.edit_change}` : s.origin?.variant_of != null ? `#${s.origin.variant_of} 的变体（外观参数沿用）` : ''
  const pending = s.status === 'queued' || s.status === 'running'
  return (
    <div className={stack('xs')} data-testid="sheet-card" data-sheet={s.id} data-status={s.status}>
      <div data-to="down" className={cn('relative aspect-[3/2] overflow-hidden rounded-lg', TILE_BG(s), pending && 'border-2 border-dashed border-foreground/40')}>
        <Picture pid={pid} s={s} onClick={onZoom} />
        {(branching || approved) && <Ring className={branching ? 'ring-white' : 'ring-pass'} />}
        {comparing && parent && (
          <>
            <img src={api.sheetImage(pid, parent.id)} alt={`原图 #${parent.id}`} className="pixel pointer-events-none absolute inset-0 size-full object-contain"
              style={{ clipPath: `inset(0 ${100 - pos}% 0 0)` }} />
            <div className="pointer-events-none absolute inset-y-0 w-0.5 bg-white" style={{ left: `${pos}%` }} />
            <span className="pointer-events-none absolute bottom-10 left-2 rounded bg-black/60 px-1.5 text-[11px] text-white">原图 #{parent.id}</span>
            <span className="pointer-events-none absolute bottom-10 right-2 rounded bg-black/60 px-1.5 text-[11px] text-white">新图 #{s.id}</span>
            <input type="range" min={0} max={100} value={pos} onChange={e => setPos(+e.target.value)} aria-label="对比位置" className="absolute inset-x-3 bottom-2 z-10 cursor-ew-resize" />
          </>
        )}
        <div className={cn(CHIP, 'left-2 top-2')}>
          <span className="px-1.5 text-xs">#{s.id}</span>
          <OriginButton origin={s.origin} title={`设计稿 #${s.id}`} />
        </div>
        {canCompare && (
          <div className={cn(CHIP, 'left-1/2 top-2 -translate-x-1/2')}>
            <Button size="sm" variant="ghost" aria-pressed={compare} onClick={() => setCompare(!compare)}><GitCompareIcon data-icon="inline-start" />{compare ? '退出对比' : '和原图对比'}</Button>
          </div>
        )}
        <div className={cn(CHIP, 'right-2 top-2')}>
          <Button size="icon-sm" variant="ghost" onClick={() => m.rejectSheet.mutate(s.id)} aria-label={`淘汰设计稿 #${s.id}`} title="淘汰这张"><XIcon /></Button>
        </div>
        {s.status === 'done' && !comparing && onFocus && (
          <div className={cn(CHIP, 'bottom-2 left-2', branching && 'bg-white [&_button]:text-black [&_button:hover]:bg-black/10')}>
            <Button size="sm" variant="ghost" aria-pressed={branching} onClick={onFocus} aria-label={`以设计稿 #${s.id} 为基础`}>
              {branching ? <CheckIcon data-icon="inline-start" /> : <GitBranchIcon data-icon="inline-start" />}{variants ? `${variants} 个变体` : branching ? '正在以它为基础' : '以它为基础'}
            </Button>
          </div>
        )}
        {s.status === 'done' && !comparing && (
          <div className={cn(CHIP, 'bottom-2 right-2')}>
            {approved
              ? <span className={cn(row('xs', { align: 'center' }), 'px-2 text-xs text-pass')}><CheckIcon className="size-3.5" />已定稿</span>
              : <Button size="sm" variant="ghost" onClick={() => m.approveSheet.mutate(s.id, { onSuccess: onApproved })} disabled={m.approveSheet.isPending}>
                <CheckIcon data-icon="inline-start" />定稿
              </Button>}
          </div>
        )}
      </div>
      {note && <Muted size="sm" className="truncate" title={note}>{note}</Muted>}
    </div>
  )
}

/** Where a new sheet is made from the focused one: one change, or the same look drawn again. */
function Branch({ pid, ch, from, attached }: { pid: string; ch: CharacterDetail; from: SheetRow; attached?: boolean }) {
  const m = useCharacterMutations(pid, ch.id)
  const [change, setChange] = useState('')
  const edit = () => { if (change.trim()) m.drawEdits.mutate({ sid: from.id, change: change.trim(), n: 2 }, { onSuccess: () => setChange('') }) }
  return (
    <div className={cn(stack('xs'), 'relative rounded-md border-2 border-dashed bg-background p-3', attached ? 'self-stretch border-white/60' : 'self-start border-foreground/30')} data-testid="sheet-branch" data-to={attached ? undefined : 'down'}>
      {attached && <span aria-hidden className="absolute -top-2 left-1/2 h-2 w-0.5 bg-white/60" />}
      <span className="text-xs font-medium">＋ 以 #{from.id} 为基础</span>
      <div className={row('xs')}>
        <Input value={change} onChange={e => setChange(e.target.value)} placeholder="只改一处，如：头发改成棕色" aria-label="修改内容" onKeyDown={e => { if (e.key === 'Enter') edit() }} />
        <Button size="sm" disabled={!change.trim() || m.drawEdits.isPending} onClick={edit}>改 ×2</Button>
      </div>
      <Button size="sm" variant="outline" disabled={m.drawVariants.isPending} onClick={() => m.drawVariants.mutate({ sid: from.id, n: 2 })}>同参数再抽 ×2（变体）</Button>
      <Muted>全新会话：改动只以这张图为参考；变体只用文字参数。</Muted>
    </div>
  )
}

const DRAW_N_KEY = 'pixelpipe.sheetDrawN'

/**
 * Everything that decides a draw of new sheets from scratch: look, prompts, how many. In the dialog the content scrolls under an
 * edge blur and the count + draw button float over its bottom-right corner; inline (no sheets yet) they simply follow the content.
 */
function DrawPanel({ pid, ch, onDrawn }: { pid: string; ch: CharacterDetail; onDrawn?: () => void }) {
  const m = useCharacterMutations(pid, ch.id)
  const [n, step] = useDrawCount(DRAW_N_KEY)
  const floating = !!onDrawn
  const controls = (
    <DrawControls n={n} step={step} unit="张" busy={m.drawSheets.isPending} onDraw={() => m.drawSheets.mutate(n, { onSuccess: onDrawn })}
      className={floating ? 'absolute bottom-0 right-0 z-10' : undefined} />
  )
  return (
    <div className={cn(stack('md'), floating ? 'relative min-h-0 flex-1' : 'shrink-0')} data-testid="sheet-drawbar">
      {/* in the dialog the scroller runs out to 2px short of the card's edges (scrollbar nearly flush, nothing clipped) and pads itself; the
          blur box has the same extent, so nothing of the content shows outside it; the bottom padding clears the floating controls */}
      <div className={cn(floating ? '-mx-4 -mb-3.5 min-h-0 flex-1 overflow-y-auto px-4 pb-[84px] pt-1' : 'shrink-0')}><SheetPrompts pid={pid} ch={ch} /></div>
      {floating && <EdgeBlur className="-inset-x-4 -bottom-4" height={96} />}
      {controls}
    </div>
  )
}
