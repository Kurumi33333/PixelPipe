// The one confirmation dialog (UI rules, handbook §343). Anything that deletes, clears or discards asks through `useConfirm()`:
//   const confirm = useConfirm();  if (!(await confirm({ title: '删除 xx？', description: '…', danger: true }))) return
// `window.confirm` is banned by lint.
import { createContext, useCallback, useContext, useRef, useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'

export interface ConfirmOptions { title: string; description?: ReactNode; confirmLabel?: string; cancelLabel?: string; danger?: boolean }
type Ask = (o: ConfirmOptions) => Promise<boolean>

const Ctx = createContext<Ask>(async () => false)
// eslint-disable-next-line react-refresh/only-export-components
export const useConfirm = () => useContext(Ctx)

export function ConfirmProvider({ children }: { children: ReactNode }) {
  const [opts, setOpts] = useState<ConfirmOptions | null>(null)
  const resolve = useRef<(v: boolean) => void>(() => {})
  const ask = useCallback<Ask>(o => new Promise<boolean>(res => { resolve.current = res; setOpts(o) }), [])
  const close = (v: boolean) => { resolve.current(v); setOpts(null) }
  return (
    <Ctx.Provider value={ask}>
      {children}
      <Dialog open={!!opts} onOpenChange={o => { if (!o) close(false) }}>
        <DialogContent showCloseButton={false} className="max-w-sm sm:max-w-sm">
          <DialogHeader>
            <DialogTitle>{opts?.title}</DialogTitle>
            {opts?.description && <DialogDescription>{opts.description}</DialogDescription>}
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => close(false)}>{opts?.cancelLabel ?? '取消'}</Button>
            <Button variant={opts?.danger ? 'destructive' : 'default'} autoFocus onClick={() => close(true)}>{opts?.confirmLabel ?? (opts?.danger ? '删除' : '确定')}</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Ctx.Provider>
  )
}
