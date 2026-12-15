import type { components } from '@/api.gen'

export interface StructureSpec {
  id: string
  prefabKeyword: string
  gx: number
  gz: number
  gridW: number
  gridD: number
  yawDeg: number
  scale: number
  role: string
  addDoorLight?: boolean
}

export interface PropSpec {
  id: string
  prefabKeyword: string
  gx: number
  gz: number
  yawDeg: number
  scale: number
  layer: string
  addWarmLight?: boolean
  addEchoLight?: boolean
}

export interface PortalSpec {
  id: string
  targetRoom: string
  gx: number
  gz: number
  widthCells: number
  direction: string
}

export const lightingPresets = {
  Village: '村庄',
  Forest: '森林',
  Snow: '雪地',
  Cave: '洞穴',
} satisfies Record<components['schemas']['GridRoomPlanPayload']['lightingPreset'], string>

export interface GridRoomPlan {
  roomId: string
  lightingPreset?: keyof typeof lightingPresets
  displayName: string
  width: number
  depth: number
  seed: number
  landscape?: Record<string, unknown>
  levelRows: string[]
  surfaceRows: string[]
  structures: StructureSpec[]
  props: PropSpec[]
  overheadLines: Record<string, unknown>[]
  portals: PortalSpec[]
}

export interface RoomSummary {
  file: string
  roomId: string
  displayName: string
  width: number
  depth: number
}

export const SURFACES: { code: string; label: string; key: string; color: string }[] = [
  { code: 'G', label: '草地', key: 'G', color: '#3f6a34' },
  { code: 'C', label: '石板', key: 'C', color: '#7d7a72' },
  { code: 'D', label: '泥土', key: 'D', color: '#8a6642' },
  { code: 'W', label: '水域', key: 'W', color: '#2b6b8f' },
  { code: 'S', label: '台阶', key: 'S', color: '#b59348' },
  { code: 'B', label: '桥梁', key: 'Q', color: '#9c5a32' },
]

export const SURFACE_MAP = Object.fromEntries(SURFACES.map(s => [s.code, s]))

export const LEVEL_COLORS = [
  '#161b22', '#26313d', '#384859', '#4c6275', '#637d91',
  '#7c98ad', '#97b4c7', '#b3cfe0', '#cfe6f2', '#ebf7ff',
]

export function shadeHex(hex: string, level: number): string {
  const n = parseInt(hex.slice(1), 16)
  const r = (n >> 16) & 255
  const g = (n >> 8) & 255
  const b = n & 255
  const factor = Math.min(1.5, 0.58 + level * 0.18)
  const clamp = (v: number) => Math.max(0, Math.min(255, Math.round(v)))
  if (factor <= 1) {
    return `rgb(${clamp(r * factor)}, ${clamp(g * factor)}, ${clamp(b * factor)})`
  }
  const t = (factor - 1) / 0.5
  return `rgb(${clamp(r + (255 - r) * t * 0.45)}, ${clamp(g + (255 - g) * t * 0.45)}, ${clamp(b + (255 - b) * t * 0.45)})`
}

export type PaintChannel = 'surface' | 'level'
export type ToolMode = 'brush' | 'rect' | 'fill' | 'pick' | 'select'
export type LevelBrush = { kind: 'fixed'; value: number } | { kind: 'delta'; delta: 1 | -1 }
export type ViewMode = 'combo' | 'level' | 'surface'
export type Selection =
  | { kind: 'structure'; index: number }
  | { kind: 'portal'; index: number }
  | { kind: 'prop'; index: number }
  | null

// All edits replace only the changed rows/objects. Shared snapshots stay immutable.
export interface RoomHistory {
  draft: GridRoomPlan | null
  saved: GridRoomPlan | null
  past: GridRoomPlan[]
  future: GridRoomPlan[]
  gesture?: symbol
}

export function startRoom(draft: GridRoomPlan | null): RoomHistory {
  return { draft, saved: draft, past: [], future: [] }
}

type Change = GridRoomPlan | ((prev: GridRoomPlan) => GridRoomPlan)

type Action =
  | { type: 'edit'; plan: Change; gesture?: symbol }
  | { type: 'saved'; plan: GridRoomPlan }
  | { type: 'load'; plan: GridRoomPlan | null }
  | { type: 'undo' | 'redo' }

export function roomHistory(state: RoomHistory, action: Action): RoomHistory {
  if (action.type === 'load') return startRoom(action.plan)
  if (action.type === 'saved') return { ...state, saved: action.plan, gesture: undefined }
  const { past, future, draft } = state
  if (!draft) return state
  if (action.type === 'edit') {
    const next = typeof action.plan === 'function' ? action.plan(draft) : action.plan
    if (next === draft) return state
    const continuing = action.gesture && action.gesture === state.gesture
    return { ...state, draft: next, gesture: action.gesture,
      past: continuing ? past : [...past.slice(-39), draft], future: [] }
  }
  const back = action.type === 'undo'
  const from = back ? past : future
  if (!from.length) return state
  return { ...state, draft: from[from.length - 1], gesture: undefined,
    past: back ? past.slice(0, -1) : [...past, draft],
    future: back ? [...future, draft] : future.slice(0, -1) }
}

export type EditRoom = (plan: Change, gesture?: symbol) => void

export function moveObject(plan: GridRoomPlan, selection: NonNullable<Selection>, x: number, z: number) {
  const field = selection.kind === 'structure' ? 'structures' : selection.kind === 'portal' ? 'portals' : 'props'
  const item = plan[field][selection.index]
  if (!item) return plan
  const width = 'gridW' in item ? item.gridW : 'widthCells' in item ? item.widthCells : 1
  const depth = 'gridD' in item ? item.gridD : 1
  const gx = Math.max(0, Math.min(plan.width - width, x))
  const gz = Math.max(0, Math.min(plan.depth - depth, z))
  if (item.gx === gx && item.gz === gz) return plan
  return { ...plan, [field]: plan[field].map((it, i) => i === selection.index ? { ...it, gx, gz } : it) }
}
