import type { CharacterDetail } from '@/api'

/** A session keeps its original order. Re-fetching can retire items or restore them on undo. */
export function reviewItems(ch: CharacterDetail) {
  const sheets = (ch.review_sheets ?? []).map(id => ({ key: `sheet-${id}`, id, step: 'sheet' as const, cell: null }))
  const candidates = ch.cells.flatMap(cell => (cell.review_ids ?? []).map(id => ({
    key: `candidate-${id}`, id, cell, step: cell.clip === 'view' ? 'views' as const : 'motions' as const,
  })))
  return [...sheets, ...candidates]
}

export type ReviewItem = ReturnType<typeof reviewItems>[number]

export function reviewPosition(order: string[], current: string, live: ReviewItem[]) {
  const byKey = new Map(live.map(item => [item.key, item]))
  const remaining = order.flatMap(key => byKey.get(key) ?? [])
  const start = order.indexOf(current)
  const next = order.slice(Math.max(0, start)).find(key => byKey.has(key))
  const index = Math.max(0, remaining.findIndex(i => i.key === next))
  return { remaining, index, item: remaining[index] }
}
