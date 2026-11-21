// The last undoable review action, so toasts and the U key share one stack-of-one.
import { notify } from '@/lib/notify'

let last: (() => void) | null = null
export const setUndo = (fn: (() => void) | null) => { last = fn }
export const runUndo = () => { const fn = last; last = null; fn?.(); return !!fn }

/** A success toast with an undo button; the same undo runs on the U key. */
export function undoable(title: string, undo: () => void, description?: string) {
  setUndo(undo)
  notify.ok(title, description, { actionProps: { children: '撤销 (U)', onClick: () => { setUndo(null); undo() } } })
}
