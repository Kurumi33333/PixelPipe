// The last undoable review action, so toasts and the U key share one stack-of-one.
let last: (() => void) | null = null
export const setUndo = (fn: (() => void) | null) => { last = fn }
export const runUndo = () => { const fn = last; last = null; fn?.(); return !!fn }
