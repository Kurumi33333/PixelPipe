// Permanent deletion of what was rejected (handbook §65), the one control of the whole workbench: the design sheets, the four views, the
// game-camera views and the motions all use these two, so a change here shows up in every step. It cannot be undone, so each asks first.
import { Trash2Icon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { row } from '@/components/layout'

function Confirm({ open, onOpenChange, title, description, onConfirm }: {
  open: boolean; onOpenChange: (open: boolean) => void; title: string; description: string; onConfirm: () => void
}) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-sm">
        <DialogHeader>
          <DialogTitle>{title}</DialogTitle>
          <DialogDescription>{description}</DialogDescription>
        </DialogHeader>
        <DialogFooter className={row('xs', { align: 'center' })}>
          <Button variant="ghost" onClick={() => onOpenChange(false)}>取消</Button>
          <Button variant="destructive" autoFocus onClick={() => { onOpenChange(false); onConfirm() }}><Trash2Icon data-icon="inline-start" />彻底删除</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** The trash button of one rejected picture (sits inside one of the tile's corner chips). */
export function DeleteOne({ label, busy, onConfirm }: { label: string; busy?: boolean; onConfirm: () => void }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <Button size="icon-sm" variant="ghost" className="text-fail" aria-label={`彻底删除${label}`} title="彻底删除这张（已淘汰的）" disabled={busy} onClick={() => setOpen(true)}><Trash2Icon /></Button>
      <Confirm open={open} onOpenChange={setOpen} title={`彻底删除${label}？`} onConfirm={onConfirm}
        description="这张图和它的转换结果会从磁盘上删掉，不能恢复。从它改出来的图不受影响。" />
    </>
  )
}

/** "Clear what was rejected" for one step; shown only when there is something to clear. */
export function PurgeRejected({ count, step, busy, onConfirm }: { count: number; step: string; busy?: boolean; onConfirm: () => void }) {
  const [open, setOpen] = useState(false)
  if (!count) return null
  return (
    <>
      <Button size="icon-sm" variant="ghost" className="text-fail" aria-label={`清空${step}已淘汰的 ${count} 张`} title={`清空${step}已淘汰的 ${count} 张`} disabled={busy} onClick={() => setOpen(true)}><Trash2Icon /></Button>
      <Confirm open={open} onOpenChange={setOpen} title={`清空${step}已淘汰的 ${count} 张？`} onConfirm={onConfirm}
        description="这些图和它们的转换结果会从磁盘上删掉，不能恢复。已采用和待审核的不会动。" />
    </>
  )
}
