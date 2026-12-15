// Toast and keyboard share the last undo. A review shortcut belongs to its own session.
import { notify } from '@/lib/notify'

let last: { undo: () => void; scope?: symbol } | undefined

export function runUndo(scope?: symbol) {
  if (!last || last.scope !== scope) return false
  const action = last
  last = undefined
  action.undo()
  return true
}

export function undoable(title: string, undo: () => void, description?: string, scope?: symbol) {
  let used = false
  const action = { scope, undo: () => {
    if (used) return
    used = true
    undo()
  } }
  last = action
  notify.ok(title, description, { actionProps: { children: '撤销 (U)', onClick: () => {
    if (last === action) last = undefined
    action.undo()
  } } })
}
