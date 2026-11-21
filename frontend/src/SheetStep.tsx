// Design sheets stay on one canvas: a gallery, the focused sheet, and the family it belongs to.
import { ArrowUpLeftIcon, CheckIcon, GitCompareIcon, PlusIcon, XIcon } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useIsMutating } from '@tanstack/react-query'
import { DrawControls, useDrawCount } from '@/components/draw-controls'
import { DrawProgress } from '@/components/draw-progress'
import { ImageZoom, type Zoom } from '@/components/image-zoom'
import { Muted, row, stack } from '@/components/layout'
import { useFlip } from '@/components/flip'
import { Links } from '@/components/links'
import { OriginButton } from '@/components/origin-button'
import { Press } from '@/components/press'
import { CHIP, Pop, Ring } from '@/components/tile'
import { Workspace } from '@/components/workspace'
import { ScrollHint } from '@/components/scroll-hint'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { Slider } from '@/components/ui/slider'
import { BranchPanel, EditField } from '@/components/edit-change'
import { cn } from '@/lib/utils'
import { api, type CharacterDetail, type SheetRow } from './api'
import { PurgeRejected } from '@/components/delete-rejected'
import { qk, useCharacterMutations, useDeleteRejected, useSheetPrompt } from './queries'
import { SheetPrompts, SheetReferencePicker } from './SheetPrompts'

/** A tile is a fixed 3:2 box but the drawn sheets are 1.46-1.56:1, so `object-contain` leaves bars above and below. A finished sheet's
 *  tile is the chroma key colour itself, so the bars read as part of the picture; a sheet still drawing keeps the neutral stage. */
const TILE_BG = (s: SheetRow) => (s.status === 'done' ? 'bg-sheet-key' : 'bg-stage')
const tileBackground = (s: SheetRow) => ({ backgroundColor: s.status === 'done' ? s.chroma_key : undefined })

const parentOf = (s: SheetRow) => s.origin?.edit_of ?? s.origin?.variant_of ?? null
const isPending = (s: SheetRow) => s.status === 'queued' || s.status === 'running'
type SheetUi = {
  compare?: boolean; position?: number; draft?: string; referencesOpen?: boolean; referenceIndices?: number[]
}

export function SheetStep({ pid, ch, onApproved }: { pid: string; ch: CharacterDetail; onApproved: () => void }) {
  // rejected draws are gone from the roster card too (wb_roster.py); showing them here made the asset look drawn when it is not
  const sheets = ch.sheets.filter(s => s.pick !== 'rejected')
  const rejectedCount = ch.sheets.length - sheets.length
  const del = useDeleteRejected(pid, ch.id)
  const byId = new Map(sheets.map(s => [s.id, s]))
  const parentFor = (sheet: SheetRow) => byId.get(parentOf(sheet) ?? -1)
  const roots = sheets.filter(s => !parentFor(s))
  const [focusId, setFocusId] = useState<number | null>(null)
  const [sheetUi, setSheetUi] = useState<Record<number, SheetUi>>({})
  const updateSheet = (id: number, patch: SheetUi) => setSheetUi(state => ({ ...state, [id]: { ...state[id], ...patch } }))
  const done = sheets.filter(s => s.status === 'done')
  // opening the page: the adopted sheet, else the first sheet of the newest line of work (its root), so the whole family shows at once
  const rootOf = (sheet: SheetRow | undefined) => {
    while (sheet) {
      const parent = parentFor(sheet)
      if (!parent || parent.id >= sheet.id) break
      sheet = parent
    }
    return sheet
  }
  const focus = byId.get(focusId ?? -1) ?? byId.get(ch.sheet_id ?? -1) ?? rootOf(done.at(-1)) ?? sheets.at(-1) ?? null
  const canvas = useRef<HTMLDivElement>(null)
  const scroll = useRef<HTMLDivElement>(null)
  const capture = useFlip(focus?.id ?? null, canvas)
  const focusOn = (id: number, origin?: HTMLElement) => {
    if (id === focus?.id) return
    capture(id, origin)
    if (scroll.current) scroll.current.scrollTop = 0
    setFocusId(id)
  }
  const [zoom, setZoom] = useState<Zoom | null>(null)
  const [referenceSelections, setReferenceSelections] = useState<Record<string, number[]>>({})
  const selectedReferences = referenceSelections[ch.id] ?? []
  const { data: referencePreview } = useSheetPrompt(pid, ch, selectedReferences, selectedReferences.length > 0)
  const referenceIndices = referencePreview
    ? selectedReferences.filter(index => referencePreview.references.some(ref => ref.index === index))
    : selectedReferences
  const setReferenceIndices = (indices: number[]) => setReferenceSelections(current => ({ ...current, [ch.id]: indices }))
  const open = (s: SheetRow) => setZoom({ src: api.sheetImage(pid, s.id), title: `${ch.name} · 设计稿 #${s.id}` })

  const parent = focus ? parentFor(focus) : undefined
  const activeRoot = rootOf(focus ?? undefined)
  const children = focus ? sheets.filter(s => parentOf(s) === focus.id).reverse() : []

  const [drawOpen, setDrawOpen] = useState(false)
  const toolbar = (sheets.length > 0 || rejectedCount > 0) && (
    <div className={cn(row('xs', { align: 'center' }), 'shrink-0')} data-testid="sheet-toolbar">
      <Muted size="sm" className="flex-1">设计稿 · {sheets.length} 张</Muted>
      <PurgeRejected count={rejectedCount} step="设计稿" busy={del.purge.isPending} onConfirm={() => del.purge.mutate('sheets')} />
      <Button size="icon-sm" variant="ghost" aria-label="抽新设计稿" title="抽新设计稿" onClick={() => setDrawOpen(true)}><PlusIcon /></Button>
    </div>
  )

  return (
    <>
    <Workspace data-testid="sheet-step" contentClassName={focus ? 'overflow-hidden pb-0 [scrollbar-gutter:auto]' : undefined}
      floating={!sheets.length && <SheetDrawControls pid={pid} ch={ch} referenceIndices={referenceIndices} />}>
      {!sheets.length && <div className="-mb-20 min-h-0 flex-1" data-testid="sheet-drawbar"><SheetPrompts pid={pid} ch={ch} referenceIndices={referenceIndices} onReferenceIndicesChange={setReferenceIndices} /></div>}
      {toolbar}
      {focus && (
        <div ref={canvas} className="@container/sheets relative min-h-0 min-w-0 flex-1">
          <div className="grid h-full min-h-0 min-w-0 grid-rows-[auto_minmax(0,1fr)] gap-4 @min-[60rem]/sheets:grid-cols-[7rem_minmax(0,1fr)] @min-[60rem]/sheets:grid-rows-1"
            data-testid="sheet-family">
            <ScrollHint axis="both" role="navigation" aria-label="切换设计稿" data-testid="sheet-all"
              innerClassName={cn(row('sm'), 'overflow-x-auto overflow-y-hidden px-1 pt-1 @min-[60rem]/sheets:flex-col @min-[60rem]/sheets:overflow-x-hidden @min-[60rem]/sheets:overflow-y-auto')}>
              {[...roots].reverse().map(s => (
                <SmallTile key={s.id} pid={pid} s={s} selected={s.id === activeRoot?.id} approved={s.id === ch.sheet_id}
                  focused={s.id === focus.id} onClick={origin => focusOn(s.id, origin)} />
              ))}
            </ScrollHint>
            <div ref={scroll} className="@container/sheet-canvas min-h-0 min-w-0 overflow-y-auto">
              <Links key={focus.id} className={cn('grid min-w-0 items-start gap-6 pb-2',
                children.length > 0 && '@min-[42rem]/sheet-canvas:grid-cols-[18rem_minmax(0,36rem)]')}>
                <div className={cn('min-w-0', children.length > 0 && 'sticky top-0 z-10 bg-background')}>
                  <div className={cn(stack('sm'), 'min-w-0',
                    children.length > 0 ? 'max-w-[min(75%,18rem)] @min-[42rem]/sheet-canvas:max-w-none' : 'max-w-xl')}
                    data-testid="sheet-focus" data-sheet={focus.id}>
                    {parent && <Button className="self-start" size="sm" variant="ghost" onClick={() => focusOn(parent.id)}>
                      <ArrowUpLeftIcon data-icon="inline-start" />原稿 #{parent.id}
                    </Button>}
                    <SheetCard pid={pid} ch={ch} s={focus} parent={parent} approved={focus.id === ch.sheet_id}
                      onOpen={() => open(focus)} onApproved={onApproved} linkFrom={children.length ? `sheet-${focus.id}` : undefined}
                      ui={sheetUi[focus.id]} onUiChange={patch => updateSheet(focus.id, patch)} />
                    {focus.status === 'done' && (
                      <Pop>
                        <Branch pid={pid} ch={ch} from={focus} ui={sheetUi[focus.id]} onUiChange={patch => updateSheet(focus.id, patch)}
                          referenceIndices={sheetUi[focus.id]?.referenceIndices ?? referenceIndices} />
                      </Pop>
                    )}
                  </div>
                </div>
                {children.length > 0 && (
                  <SheetChildren sheets={children}>
                    {children.map(s => (
                      <SheetCard key={s.id} pid={pid} ch={ch} s={s} parent={focus} approved={s.id === ch.sheet_id}
                        onOpen={() => focusOn(s.id)} openLabel={`查看衍生稿 #${s.id}`} onApproved={onApproved} linkTo={`sheet-${focus.id}`}
                        ui={sheetUi[s.id]} onUiChange={patch => updateSheet(s.id, patch)} />
                    ))}
                  </SheetChildren>
                )}
              </Links>
            </div>
          </div>
        </div>
      )}
    </Workspace>
      <Dialog open={drawOpen} onOpenChange={setDrawOpen}>
        <DialogContent className="flex h-[min(90vh,56rem)] flex-col overflow-hidden border ring-0 [clip-path:inset(0_round_14px)] sm:max-w-5xl">
          <DialogHeader><DialogTitle>抽新设计稿</DialogTitle></DialogHeader>
        <DrawPanel pid={pid} ch={ch} referenceIndices={referenceIndices} onReferenceIndicesChange={setReferenceIndices}
          onDrawn={id => { setDrawOpen(false); if (id != null) focusOn(id) }} />
        </DialogContent>
      </Dialog>
      <ImageZoom zoom={zoom} onClose={() => setZoom(null)} />
    </>
  )
}

function SheetChildren({ sheets, children }: { sheets: SheetRow[]; children: ReactNode }) {
  const group = useRef<HTMLElement>(null)
  const pendingId = sheets.find(isPending)?.id
  useEffect(() => {
    if (pendingId == null) return
    group.current?.querySelector(`[data-sheet="${pendingId}"]`)?.scrollIntoView({ block: 'nearest', inline: 'nearest' })
  }, [pendingId])
  return (
    <section ref={group} aria-label="衍生设计稿" data-testid="sheet-children"
      className={cn(stack('md'), 'min-w-0 max-w-xl')}>
      {children}
    </section>
  )
}

/** The picture of a sheet in a tile: the image, or the failure, or the progress of a draw in flight. */
function Picture({ pid, s, onClick, label }: { pid: string; s: SheetRow; onClick: () => void; label?: string }) {
  if (s.status === 'done') {
    return (
      <Press className="absolute inset-0 cursor-pointer" aria-label={label ?? `设计稿 #${s.id}`} onClick={onClick}>
        <img src={api.sheetImage(pid, s.id)} alt={`设计稿 #${s.id}`} loading="lazy" className="pixel size-full object-contain" />
      </Press>
    )
  }
  return (
    <span className="absolute inset-0 grid place-items-center text-white/70">
      {isPending(s) ? <DrawProgress status={s.status} progress={s.progress} /> : <span className="px-2 text-center text-xs">{s.error || '生成失败'}</span>}
    </span>
  )
}

function SmallTile({ pid, s, selected, focused, approved, onClick }: {
  pid: string; s: SheetRow; selected: boolean; focused: boolean; approved: boolean; onClick: (origin: HTMLElement) => void
}) {
  return (
    <Press onClick={e => onClick(e.currentTarget)} aria-label={`切换至设计稿 #${s.id}${approved ? '，已采用' : ''}`}
      aria-current={selected ? 'true' : undefined} title={`设计稿 #${s.id}`}
      data-flip={focused ? undefined : s.id} data-flip-clip={focused ? undefined : ''}
      style={tileBackground(s)}
      className={cn('group relative block aspect-[3/2] w-24 shrink-0 overflow-hidden rounded-md hover:opacity-100 focus-visible:ring-inset @min-[60rem]/sheets:w-full',
        selected ? 'opacity-100' : 'opacity-70', TILE_BG(s))}>
      {s.status === 'done'
        ? <img src={api.sheetImage(pid, s.id)} alt="" loading="lazy" className="pixel size-full object-contain" />
        : <span className="absolute inset-0 grid place-items-center px-1 text-center text-xs text-white/70">
            {isPending(s) ? (s.status === 'queued' ? '排队中' : '生成中') : '生成失败'}
          </span>}
      <Ring className={selected ? 'ring-foreground/70' : 'ring-transparent group-hover:ring-foreground/50'} />
      <span className="absolute left-1 top-1 rounded bg-black/60 px-1 text-[10px] text-white">#{s.id}</span>
      {approved && <span className="absolute bottom-1 right-1 rounded bg-black/60 p-0.5 text-pass"><CheckIcon className="size-3.5" /></span>}
    </Press>
  )
}

/** One sheet with its actions on the four corners: id / origin, discard, branch from it, adopt; compare against what it came from. */
function SheetCard({ pid, ch, s, parent, approved, onOpen, openLabel, onApproved, linkFrom, linkTo, ui, onUiChange }: {
  pid: string; ch: CharacterDetail; s: SheetRow; parent?: SheetRow; approved: boolean; linkFrom?: string; linkTo?: string
  ui?: SheetUi; onUiChange: (patch: SheetUi) => void
  onOpen: () => void; openLabel?: string; onApproved: () => void
}) {
  const m = useCharacterMutations(pid, ch.id)
  const compare = !!ui?.compare
  const pos = ui?.position ?? 50
  const [replaceOpen, setReplaceOpen] = useState(false)
  const [rejectOpen, setRejectOpen] = useState(false)
  const canCompare = s.status === 'done' && parent?.status === 'done' && s.origin?.edit_of != null
  const comparing = compare && canCompare
  const note = s.origin?.edit_of != null ? `改自 #${s.origin.edit_of}：${s.origin.edit_change}` : s.origin?.variant_of != null ? `按 #${s.origin.variant_of} 的参数重抽` : ''
  const pending = isPending(s)
  const hasDownstream = ch.cells.some(c => c.candidates > 0)
  const replacing = !approved && s.id !== ch.sheet_id && hasDownstream
  const approve = () => m.approveSheet.mutate(s.id, { onSuccess: () => { setReplaceOpen(false); onApproved() } })
  const reject = () => m.rejectSheet.mutate(s.id, { onSuccess: () => setRejectOpen(false) })
  return (
    <div className={stack('xs')} data-testid="sheet-card" data-sheet={s.id} data-status={s.status}>
      <div data-flip={s.id} data-from={linkFrom} data-from-edge={linkFrom ? 'auto' : undefined} data-to={linkTo} style={tileBackground(s)}
        className={cn('relative aspect-[3/2] overflow-hidden rounded-lg', TILE_BG(s), pending && 'border-2 border-dashed border-foreground/40')}>
        <Picture pid={pid} s={s} onClick={onOpen} label={openLabel} />
        {approved && <Ring className="ring-pass" />}
        {comparing && parent && (
          <>
            <img src={api.sheetImage(pid, parent.id)} alt={`原图 #${parent.id}`} className="pixel pointer-events-none absolute inset-0 size-full object-contain"
              style={{ clipPath: `inset(0 ${100 - pos}% 0 0)` }} />
            <div className="pointer-events-none absolute inset-y-0 w-0.5 bg-white" style={{ left: `${pos}%` }} />
            <span className="pointer-events-none absolute bottom-10 left-2 rounded bg-black/60 px-1.5 text-[11px] text-white">原图 #{parent.id}</span>
            <span className="pointer-events-none absolute bottom-10 right-2 rounded bg-black/60 px-1.5 text-[11px] text-white">新图 #{s.id}</span>
            <Slider min={0} max={100} value={pos} onValueChange={v => onUiChange({ position: Array.isArray(v) ? v[0] : v })} aria-label="对比位置" className="absolute inset-x-3 bottom-2 z-10 cursor-ew-resize" />
          </>
        )}
        <div className={cn(CHIP, 'left-2 top-2')}>
          <span className="px-1.5 text-xs">#{s.id}</span>
          <OriginButton origin={s.origin} title={`设计稿 #${s.id}`} />
        </div>
        {canCompare && (
          <div className={cn(CHIP, 'left-1/2 top-2 -translate-x-1/2')}>
            <Button size="icon-sm" variant="ghost" aria-pressed={compare} onClick={() => onUiChange({ compare: !compare })}
              aria-label={compare ? '退出对比' : '和原图对比'} title={compare ? '退出对比' : '和原图对比'}><GitCompareIcon /></Button>
          </div>
        )}
        <div className={cn(CHIP, 'right-2 top-2')}>
          <Button size="icon-sm" variant="ghost" onClick={() => approved ? setRejectOpen(true) : reject()} aria-label={`淘汰设计稿 #${s.id}`} title="淘汰这张"><XIcon /></Button>
        </div>
        {s.status === 'done' && !comparing && (
          <div className={cn(CHIP, 'bottom-2 right-2')}>
            {approved
              ? <span className={cn(row('xs', { align: 'center' }), 'px-2 text-xs text-pass')}><CheckIcon className="size-3.5" />已采用</span>
              : <Button size="sm" variant="ghost" onClick={() => replacing ? setReplaceOpen(true) : approve()} disabled={m.approveSheet.isPending}>
                <CheckIcon data-icon="inline-start" />定稿
              </Button>}
          </div>
        )}
      </div>
      {note && <Muted size="sm" className="truncate" title={note}>{note}</Muted>}
      <Dialog open={replaceOpen} onOpenChange={setReplaceOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>换用这张设计稿？</DialogTitle>
            <DialogDescription>
              会清掉当前变体的四面、动作、采用资源和试玩调整，然后按这张设计稿重新做。所有设计稿都会保留，其他变体不受影响；清掉的后续内容不能恢复。
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => setReplaceOpen(false)}>取消</Button>
            <Button variant="destructive" disabled={m.approveSheet.isPending} onClick={approve}>换稿并清掉后续</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
      <Dialog open={rejectOpen} onOpenChange={setRejectOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>淘汰当前设计稿？</DialogTitle>
            <DialogDescription>
              会清掉这个变体已做的四面、动作、已采用资源和试玩调整。其他设计稿和其他变体都会保留；清掉的后续内容不能恢复。
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => setRejectOpen(false)}>取消</Button>
            <Button variant="destructive" disabled={m.rejectSheet.isPending} onClick={reject}>淘汰并清掉后续</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  )
}

/** Where a new sheet is made from the focused one: one change, or the same look drawn again. */
function Branch({ pid, ch, from, referenceIndices, ui, onUiChange }: {
  pid: string; ch: CharacterDetail; from: SheetRow; referenceIndices: number[]
  ui?: SheetUi; onUiChange: (patch: SheetUi) => void
}) {
  const m = useCharacterMutations(pid, ch.id)
  const { data } = useSheetPrompt(pid, ch, referenceIndices)
  const previous = ch.life_stage?.previous
  return (
    <BranchPanel title={`在 #${from.id} 上继续`} data-testid="sheet-branch">
      <EditField placeholder="想改哪一处？如：头发改成棕色" busy={m.drawEdits.isPending}
        value={ui?.draft ?? ''} onValueChange={draft => onUiChange({ draft })}
        onSubmit={change => m.drawEdits.mutate({ sid: from.id, change, n: 2 })} />
      <Button size="sm" variant="outline" disabled={m.drawVariants.isPending || (!!previous && !previous.sheet_id)} title="按这张的同一组参数重新抽 2 张"
        onClick={() => m.drawVariants.mutate({ sid: from.id, n: 2, referenceIndices })}>不改，重抽 ×2</Button>
      {/* only worth showing when the character has pictures to lean on; it applies to the redraw above, not to the edit */}
      {(data?.references.length ?? 0) > 0 && <SheetReferencePicker pid={pid} ch={ch} references={data?.references ?? []} referenceIndices={referenceIndices}
        onReferenceIndicesChange={indices => onUiChange({ referenceIndices: indices })}
        open={!!ui?.referencesOpen} onOpenChange={referencesOpen => onUiChange({ referencesOpen })} title="重抽时加参考图" />}
    </BranchPanel>
  )
}

const DRAW_N_KEY = 'pixelpipe.sheetDrawN'

/** Count and draw controls for new sheets. */
function SheetDrawControls({ pid, ch, referenceIndices, onDrawn, className }: {
  pid: string; ch: CharacterDetail; referenceIndices: number[]; onDrawn?: (id?: number) => void; className?: string
}) {
  const m = useCharacterMutations(pid, ch.id)
  const [n, step] = useDrawCount(DRAW_N_KEY)
  const saving = useIsMutating({ mutationKey: qk.bibleSave(pid, ch.id) }) > 0
  const previous = ch.life_stage?.previous
  return (
    <DrawControls n={n} step={step} unit="张" disabled={!!previous && !previous.sheet_id} busy={m.drawSheets.isPending || saving}
      onDraw={() => m.drawSheets.mutate({ n, referenceIndices }, { onSuccess: result => onDrawn?.(result.sheets.at(-1)) })}
      className={className} />
  )
}

/**
 * Everything that decides a draw of new sheets from scratch, in the dialog: the content scrolls under an edge blur and the count +
 * draw button float over its bottom-right corner. (With no sheets yet the page itself shows the look and floats the controls.)
 */
function DrawPanel({ pid, ch, referenceIndices, onReferenceIndicesChange, onDrawn }: {
  pid: string; ch: CharacterDetail; referenceIndices: number[]; onReferenceIndicesChange: (indices: number[]) => void; onDrawn: (id?: number) => void
}) {
  // the dialog does not scroll as a whole (§157): the look studio fills it and scrolls only the prompt text and the picker column,
  // whose bottom padding and blur sit under the floating controls
  return (
    <div className="relative min-h-0 flex-1" data-testid="sheet-drawbar">
      <SheetPrompts pid={pid} ch={ch} referenceIndices={referenceIndices} onReferenceIndicesChange={onReferenceIndicesChange} />
      <SheetDrawControls pid={pid} ch={ch} referenceIndices={referenceIndices} onDrawn={onDrawn} className="absolute bottom-0 right-0 z-10" />
    </div>
  )
}
