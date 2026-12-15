import { type MouseEvent, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { ScrollHint } from '@/components/scroll-hint'
import { LEVEL_COLORS, SURFACE_MAP, shadeHex, moveObject, type EditRoom, type GridRoomPlan,
  type LevelBrush, type PaintChannel, type Selection, type ToolMode, type ViewMode } from '@/lib/grid-room'
import { cn } from '@/lib/utils'

function setCharAt(rowStr: string, idx: number, ch: string): string {
  return rowStr.slice(0, idx) + ch + rowStr.slice(idx + 1)
}

export function GridRoomCanvas({ draft, tool, channel, brushSize, levelBrush, brushSurface, viewMode, showOverlay,
  selection, select, sample, edit }: {
  draft: GridRoomPlan
  tool: ToolMode
  channel: PaintChannel
  brushSize: number
  levelBrush: LevelBrush
  brushSurface: string
  viewMode: ViewMode
  showOverlay: boolean
  selection: Selection
  select: (selection: Selection) => void
  sample: (surface: string, level: number) => void
  edit: EditRoom
}) {
  const gesture = useRef(Symbol())
  const [paintingBtn, setPaintingBtn] = useState<0 | 2 | null>(null)
  const [rectStart, setRectStart] = useState<{ gx: number; gz: number; btn: 0 | 2 } | null>(null)
  const [hoverCell, setHoverCell] = useState<{ gx: number; gz: number } | null>(null)
  const [dragObj, setDragObj] = useState<{ kind: 'structure' | 'portal' | 'prop'; index: number; offX: number; offZ: number } | null>(null)
  const strokeVisited = useRef<Set<string>>(new Set())

  const canvasWrapRef = useRef<HTMLDivElement>(null)
  const [wrapSize, setWrapSize] = useState<{ w: number; h: number }>({ w: 800, h: 600 })
  useEffect(() => {
    const el = canvasWrapRef.current
    if (!el) return
    const ro = new ResizeObserver(entries => {
      const r = entries[0]?.contentRect
      if (r) setWrapSize({ w: r.width, h: r.height })
    })
    ro.observe(el)
    return () => ro.disconnect()
  }, [])

  const cellStep = useMemo(() => {
    const maxW = Math.floor((wrapSize.w - 20) / draft.width)
    const maxH = Math.floor((wrapSize.h - 20) / draft.depth)
    return Math.max(18, Math.min(48, Math.min(maxW, maxH)))
  }, [draft, wrapSize])

  const applyCells = useCallback((cells: { gx: number; gz: number }[], btn: 0 | 2, continuous = false) => {
    if (!cells.length) return
    edit(prev => {
      const nextLevel = [...prev.levelRows]
      const nextSurf = [...prev.surfaceRows]
      let changed = false

      for (const { gx, gz } of cells) {
        if (gx < 0 || gx >= prev.width || gz < 0 || gz >= prev.depth) continue
        if (channel === 'level') {
          const cur = Number(nextLevel[gz]?.[gx] ?? '0')
          let nextVal = cur
          if (btn === 2) {
            nextVal = Math.max(0, cur - 1)
          } else if (levelBrush.kind === 'fixed') {
            nextVal = levelBrush.value
          } else {
            nextVal = Math.max(0, Math.min(9, cur + levelBrush.delta))
          }
          const ch = String(nextVal)
          if (nextLevel[gz][gx] !== ch) {
            nextLevel[gz] = setCharAt(nextLevel[gz], gx, ch)
            changed = true
          }
        } else {
          const target = btn === 2 ? 'G' : brushSurface
          if (nextSurf[gz][gx] !== target) {
            nextSurf[gz] = setCharAt(nextSurf[gz], gx, target)
            changed = true
          }
        }
      }

      if (!changed) return prev
      return channel === 'level' ? { ...prev, levelRows: nextLevel } : { ...prev, surfaceRows: nextSurf }
    }, continuous ? gesture.current : undefined)
  }, [channel, levelBrush, brushSurface, edit])

  const paintBrushAt = useCallback((cx: number, cz: number, btn: 0 | 2) => {
    const r = (brushSize - 1) / 2
    const cells: { gx: number; gz: number }[] = []
    for (let dz = -r; dz <= r; dz++) {
      for (let dx = -r; dx <= r; dx++) {
        const key = `${cx + dx},${cz + dz}`
        if (!strokeVisited.current.has(key)) {
          strokeVisited.current.add(key)
          cells.push({ gx: cx + dx, gz: cz + dz })
        }
      }
    }
    applyCells(cells, btn, true)
  }, [brushSize, applyCells])

  const floodFillAt = useCallback((sx: number, sz: number, btn: 0 | 2) => {
    const startVal = channel === 'level' ? draft.levelRows[sz]?.[sx] : draft.surfaceRows[sz]?.[sx]
    if (!startVal) return
    const targetVal = channel === 'level'
      ? (btn === 2 ? String(Math.max(0, Number(startVal) - 1)) : levelBrush.kind === 'fixed' ? String(levelBrush.value) : String(Math.max(0, Math.min(9, Number(startVal) + levelBrush.delta))))
      : (btn === 2 ? 'G' : brushSurface)
    if (startVal === targetVal) return

    const q: [number, number][] = [[sx, sz]]
    const seen = new Set<string>([`${sx},${sz}`])
    const cells: { gx: number; gz: number }[] = []
    for (let i = 0; i < q.length; i++) {
      const [x, z] = q[i]
      cells.push({ gx: x, gz: z })
      for (const [nx, nz] of [[x + 1, z], [x - 1, z], [x, z + 1], [x, z - 1]]) {
        if (nx < 0 || nx >= draft.width || nz < 0 || nz >= draft.depth) continue
        const k = `${nx},${nz}`
        if (seen.has(k)) continue
        const v = channel === 'level' ? draft.levelRows[nz]?.[nx] : draft.surfaceRows[nz]?.[nx]
        if (v === startVal) {
          seen.add(k)
          q.push([nx, nz])
        }
      }
    }
    applyCells(cells, btn)
  }, [draft, channel, levelBrush, brushSurface, applyCells])

  useEffect(() => {
    const up = (event: Event) => {
      if (event.type === 'mouseup' && rectStart && hoverCell) {
        const x0 = Math.min(rectStart.gx, hoverCell.gx)
        const x1 = Math.max(rectStart.gx, hoverCell.gx)
        const z0 = Math.min(rectStart.gz, hoverCell.gz)
        const z1 = Math.max(rectStart.gz, hoverCell.gz)
        const cells: { gx: number; gz: number }[] = []
        for (let z = z0; z <= z1; z++) for (let x = x0; x <= x1; x++) cells.push({ gx: x, gz: z })
        applyCells(cells, rectStart.btn)
      }
      setPaintingBtn(null)
      setRectStart(null)
      setDragObj(null)
      strokeVisited.current.clear()
    }
    window.addEventListener('mouseup', up)
    window.addEventListener('blur', up)
    return () => {
      window.removeEventListener('mouseup', up)
      window.removeEventListener('blur', up)
    }
  }, [rectStart, hoverCell, applyCells])

  const rowsNorthToSouth = useMemo(() => {
    const out: number[] = []
    for (let gz = draft.depth - 1; gz >= 0; gz--) out.push(gz)
    return out
  }, [draft])

  const rectPreview = useMemo(() => {
    if (!rectStart || !hoverCell) return null
    return {
      x0: Math.min(rectStart.gx, hoverCell.gx),
      x1: Math.max(rectStart.gx, hoverCell.gx),
      z0: Math.min(rectStart.gz, hoverCell.gz),
      z1: Math.max(rectStart.gz, hoverCell.gz),
    }
  }, [rectStart, hoverCell])

  const cellPx = cellStep - 1
  const gridRef = useRef<HTMLDivElement>(null)
  const beginDrag = (event: MouseEvent, kind: NonNullable<Selection>['kind'], index: number, item: { gx: number; gz: number }) => {
    if (!overlayInteractive || event.button !== 0 || !gridRef.current) return
    event.stopPropagation()
    const box = gridRef.current.getBoundingClientRect()
    const offX = Math.floor((event.clientX - box.left) / cellStep) - item.gx
    const offZ = Math.floor((box.bottom - event.clientY) / cellStep) - item.gz
    gesture.current = Symbol()
    select({ kind, index })
    setDragObj({ kind, index, offX, offZ })
  }
  const overlayInteractive = showOverlay && tool === 'select' && !dragObj

  return <div className="flex min-h-0 min-w-0 flex-1 flex-col">
    <div ref={canvasWrapRef} className="relative min-h-0 min-w-0 flex-1 bg-muted/40" onContextMenu={e => e.preventDefault()}>
      <ScrollHint axis="both" className="h-full" innerClassName="grid overflow-auto p-2">
        <div className="relative m-auto w-max select-none border border-border bg-black/60" style={{ padding: 2 }}>
          <div
            ref={gridRef} className="grid gap-[1px]"
            style={{ gridTemplateColumns: `repeat(${draft.width}, ${cellPx}px)` }}
          >
            {rowsNorthToSouth.map(gz =>
              Array.from({ length: draft.width }, (_, gx) => {
                const lvl = Number(draft.levelRows[gz]?.[gx] ?? '0')
                const surf = draft.surfaceRows[gz]?.[gx] ?? 'G'
                const surfHex = SURFACE_MAP[surf]?.color ?? '#3f6a34'
                const bg = viewMode === 'level'
                  ? LEVEL_COLORS[Math.min(9, Math.max(0, lvl))]
                  : viewMode === 'combo'
                    ? shadeHex(surfHex, lvl)
                    : surfHex
                const darkText = viewMode === 'level' && lvl >= 6

                const nLvl = gz + 1 < draft.depth ? Number(draft.levelRows[gz + 1]?.[gx] ?? lvl) : lvl
                const sLvl = gz - 1 >= 0 ? Number(draft.levelRows[gz - 1]?.[gx] ?? lvl) : lvl
                const wLvl = gx - 1 >= 0 ? Number(draft.levelRows[gz]?.[gx - 1] ?? lvl) : lvl
                const eLvl = gx + 1 < draft.width ? Number(draft.levelRows[gz]?.[gx + 1] ?? lvl) : lvl
                const shadows: string[] = []
                if (nLvl > lvl) shadows.push('inset 0 2px 0 rgba(0,0,0,0.65)')
                else if (nLvl < lvl) shadows.push('inset 0 1.5px 0 rgba(255,255,255,0.35)')
                if (sLvl < lvl) shadows.push('inset 0 -2px 0 rgba(0,0,0,0.65)')
                if (wLvl > lvl) shadows.push('inset 2px 0 0 rgba(0,0,0,0.5)')
                if (eLvl > lvl) shadows.push('inset -2px 0 0 rgba(0,0,0,0.5)')

                const inRect = rectPreview && gx >= rectPreview.x0 && gx <= rectPreview.x1 && gz >= rectPreview.z0 && gz <= rectPreview.z1

                return (
                  <div
                    key={`${gx}-${gz}`}
                    onMouseDown={e => {
                      e.preventDefault()
                      const btn: 0 | 2 = e.button === 2 ? 2 : 0
                      if (e.altKey || tool === 'pick') {
                        sample(surf, lvl)
                        return
                      }
                      if (tool === 'select') { select(null); return }
                      if (tool === 'rect') {
                        setRectStart({ gx, gz, btn })
                        return
                      }
                      if (tool === 'fill') {
                        floodFillAt(gx, gz, btn)
                        return
                      }
                      strokeVisited.current.clear()
                      gesture.current = Symbol()
                      setPaintingBtn(btn)
                      paintBrushAt(gx, gz, btn)
                    }}
                    onMouseEnter={() => {
                      setHoverCell({ gx, gz })
                      if (dragObj) {
                        edit(moveObject(draft, dragObj, gx - dragObj.offX, gz - dragObj.offZ), gesture.current)
                        return
                      }
                      if (paintingBtn !== null && tool === 'brush') {
                        paintBrushAt(gx, gz, paintingBtn)
                      }
                    }}
                    style={{
                      backgroundColor: bg,
                      width: cellPx,
                      height: cellPx,
                      boxShadow: shadows.length > 0 ? shadows.join(', ') : undefined,
                    }}
                    className={cn(
                      'flex items-center justify-center font-mono text-[11px] font-medium hover:ring-1 hover:ring-white',
                      tool === 'pick' ? 'cursor-copy' : tool === 'select' ? 'cursor-default' : 'cursor-crosshair',
                      darkText ? 'text-black/80' : 'text-white/75',
                      inRect && 'ring-2 ring-inset ring-yellow-300',
                    )}
                  >
                    {viewMode !== 'surface' ? lvl : surf}
                  </div>
                )
              }),
            )}
          </div>

          {showOverlay && draft.structures.map((s, idx) => {
            const topRow = draft.depth - (s.gz + s.gridD)
            const isSel = selection?.kind === 'structure' && selection.index === idx
            return (
              <div
                key={`${s.id}-${idx}`}
                onMouseDown={e => beginDrag(e, 'structure', idx, s)}
                title={`${s.id} (${s.prefabKeyword})`}
                style={{
                  left: 2 + s.gx * cellStep,
                  top: 2 + topRow * cellStep,
                  width: s.gridW * cellStep - 1,
                  height: s.gridD * cellStep - 1,
                }}
                className={cn(
                  'absolute flex items-center justify-center rounded-[2px] border-2 px-1 text-center text-[10px] font-semibold text-white drop-shadow',
                  overlayInteractive ? 'cursor-grab bg-fuchsia-500/30 active:cursor-grabbing' : 'pointer-events-none bg-fuchsia-500/15 opacity-75',
                  isSel ? 'border-yellow-300 ring-2 ring-yellow-300/60' : 'border-fuchsia-400/80',
                )}
              >
                <span className="truncate">{s.id}</span>
              </div>
            )
          })}

          {showOverlay && draft.portals.map((pt, idx) => {
            const topRow = draft.depth - 1 - pt.gz
            const isSel = selection?.kind === 'portal' && selection.index === idx
            return (
              <div
                key={`${pt.id}-${idx}`}
                onMouseDown={e => beginDrag(e, 'portal', idx, pt)}
                title={`传送门: ${pt.id} -> ${pt.targetRoom}`}
                style={{
                  left: 2 + pt.gx * cellStep,
                  top: 2 + topRow * cellStep,
                  width: Math.max(1, pt.widthCells) * cellStep - 1,
                  height: cellPx,
                }}
                className={cn(
                  'absolute flex items-center justify-center rounded-[2px] border-2 text-[10px] font-bold text-cyan-100',
                  overlayInteractive ? 'cursor-grab bg-cyan-500/40' : 'pointer-events-none bg-cyan-500/20 opacity-75',
                  isSel ? 'border-yellow-300' : 'border-cyan-300',
                )}
              >
                {pt.direction}
              </div>
            )
          })}

          {showOverlay && draft.props.map((pr, idx) => {
            const isSel = selection?.kind === 'prop' && selection.index === idx
            return (
              <div
                key={`${pr.id}-${idx}`}
                onMouseDown={e => beginDrag(e, 'prop', idx, pr)}
                title={`${pr.id} (${pr.prefabKeyword})`}
                style={{
                  left: 2 + pr.gx * cellStep + cellPx * 0.5 - 5,
                  top: 2 + (draft.depth - 1 - pr.gz) * cellStep + cellPx * 0.5 - 5,
                }}
                className={cn(
                  'absolute h-2.5 w-2.5 rounded-full border border-black/80',
                  overlayInteractive ? 'cursor-grab' : 'pointer-events-none opacity-75',
                  isSel ? 'bg-yellow-300 ring-2 ring-yellow-300' : 'bg-amber-400',
                )}
              />
            )
          })}
        </div>
      </ScrollHint>
    </div>
    <div className="px-2 py-1 text-xs tabular-nums text-muted-foreground">
      {hoverCell ? `(${hoverCell.gx}, ${hoverCell.gz}) · L${draft.levelRows[hoverCell.gz]?.[hoverCell.gx]} · ${SURFACE_MAP[draft.surfaceRows[hoverCell.gz]?.[hoverCell.gx]]?.label ?? ''}` : '北 ↑ · 右键擦除或降层'}
    </div>
  </div>
}
