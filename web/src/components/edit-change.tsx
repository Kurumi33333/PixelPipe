// "Change one thing" (handbook §59.62), the one edit control of the whole workbench: the design sheet's branch, a view's tile and a
// motion candidate's tile all use these, so a change here shows up everywhere. The picture is the only reference; the sentence is the change.
import { PencilIcon, XIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** The input and its "改 ×2" button; the sentence is cleared once sent. */
export function EditField({ placeholder, busy, onSubmit, autoFocus }: { placeholder: string; busy?: boolean; onSubmit: (change: string) => void; autoFocus?: boolean }) {
  const [change, setChange] = useState('')
  const go = () => { if (change.trim()) { onSubmit(change.trim()); setChange('') } }
  return (
    <div className={row('xs')}>
      <Input value={change} autoFocus={autoFocus} onChange={e => setChange(e.target.value)} placeholder={placeholder} aria-label="修改内容"
        onKeyDown={e => { if (e.key === 'Enter') go() }} />
      <Button size="sm" disabled={!change.trim() || busy} onClick={go}>改 ×2</Button>
    </div>
  )
}

/** The pencil that opens a tile's edit overlay (sits inside one of the tile's corner chips). */
export function EditToggle({ onClick, title = '只改一处，重画这张' }: { onClick: () => void; title?: string }) {
  return <Button size="icon-sm" variant="ghost" aria-label="修改这张" title={title} onClick={onClick}><PencilIcon /></Button>
}

/** Covers a tile (which must be `relative`) with the edit field. */
export function EditOverlay({ label, placeholder, busy, onSubmit, onClose, className }: {
  label: string; placeholder: string; busy?: boolean; onSubmit: (change: string) => void; onClose: () => void; className?: string
}) {
  return (
    <div className={cn(stack('sm'), 'absolute inset-0 z-30 animate-in justify-center bg-black/85 p-3 text-white duration-150 fade-in', className)} data-testid="edit-overlay">
      <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
        <span className="text-xs">{label}</span>
        <Button size="icon-sm" variant="ghost" aria-label="取消" onClick={onClose}><XIcon /></Button>
      </div>
      <EditField autoFocus placeholder={placeholder} busy={busy} onSubmit={c => { onSubmit(c); onClose() }} />
    </div>
  )
}
