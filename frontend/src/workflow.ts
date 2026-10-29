// Pipeline overview data: GET /api/projects/{pid}/workflow, one node per production step.
import { useQuery } from '@tanstack/react-query'

import type { Workflow } from './api'

export type { Workflow }
export type WorkflowNode = Workflow['nodes'][number]
export type WorkflowState = WorkflowNode['state']

async function fetchWorkflow(pid: string): Promise<Workflow> {
  const r = await fetch(`/api/projects/${encodeURIComponent(pid)}/workflow`)
  if (!r.ok) throw new Error(`${r.status} ${r.statusText}`)
  return r.json() as Promise<Workflow>
}

export const useWorkflow = (pid: string) =>
  useQuery({ queryKey: ['project', pid, 'workflow'], queryFn: () => fetchWorkflow(pid), refetchInterval: 5000 })

export const NODE_W = 220
export const NODE_H = 112
export const GAP_X = 56
const GAP_Y = 24
const ROW_GAP = 56

export type Side = 'l' | 'r' | 't' | 'b'
export type Placement = { x: number; y: number; row: number }

/** How many stage columns fit side by side in a canvas this wide (at least one: a phone gets a vertical chain). */
export const columnsFor = (width: number) => Math.max(1, Math.floor((width - 32 + GAP_X) / (NODE_W + GAP_X)))

/**
 * Stages are ranked left to right (a node sits one column right of its deepest predecessor) and the ranks are wrapped
 * into rows of `cols`, snaking: odd rows run right to left, so every edge stays short and the graph fits without zooming out.
 */
export function layout(wf: Workflow, cols: number): Record<string, Placement> {
  const ids = new Set(wf.nodes.map(n => n.id))
  const edges = wf.edges.filter(([a, b]) => ids.has(a) && ids.has(b) && a !== b)
  const rank: Record<string, number> = Object.fromEntries(wf.nodes.map(n => [n.id, 0]))
  for (let pass = 0; pass < wf.nodes.length; pass++) {
    let changed = false
    for (const [a, b] of edges) if (rank[b] < rank[a] + 1) { rank[b] = rank[a] + 1; changed = true }
    if (!changed) break // (a cycle would never settle: the pass cap stops it)
  }
  const ranks: string[][] = []
  for (const n of wf.nodes) (ranks[rank[n.id]] ??= []).push(n.id)
  const tallest = Math.max(...ranks.map(c => c?.length ?? 0), 1)
  const rowH = tallest * (NODE_H + GAP_Y) - GAP_Y + ROW_GAP
  const pos: Record<string, Placement> = {}
  ranks.forEach((col, r) => {
    const row = Math.floor(r / cols)
    const c = row % 2 ? cols - 1 - (r % cols) : r % cols
    const off = ((tallest - (col?.length ?? 0)) * (NODE_H + GAP_Y)) / 2
    col?.forEach((id, y) => { pos[id] = { x: c * (NODE_W + GAP_X), y: row * rowH + off + y * (NODE_H + GAP_Y), row } })
  })
  return pos
}

/** Which sides an edge leaves and enters by: sideways within a row, downwards from one row to the next. */
export function sides(a: Placement, b: Placement): [Side, Side] {
  if (a.row !== b.row) return ['b', 't']
  return b.x >= a.x ? ['r', 'l'] : ['l', 'r']
}
