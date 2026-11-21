// "Change one thing" (handbook §59.62), the one edit control of the whole workbench: the design sheet's branch, a view's tile and a
// motion candidate's tile all use these, so a change here shows up everywhere. The picture is the only reference; the sentence is the change.
import { WandSparklesIcon, XIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Tip } from '@/components/tip'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** The input and its "改 ×2" button; the sentence is cleared once sent. */
export function EditField({ placeholder, busy, onSubmit, autoFocus, label = '改 ×2', value, onValueChange }: {
  placeholder: string; busy?: boolean; onSubmit: (change: string) => void; autoFocus?: boolean; label?: string
  value?: string; onValueChange?: (value: string) => void
}) {
  const [localValue, setLocalValue] = useState('')
  const change = value ?? localValue
  const setChange = onValueChange ?? setLocalValue
  const go = () => { if (!busy && change.trim()) { onSubmit(change.trim()); setChange('') } }
  return (
    <div className={row('xs')}>
      <Input value={change} autoFocus={autoFocus} onChange={e => setChange(e.target.value)} placeholder={placeholder} aria-label="修改内容"
        onKeyDown={e => { if (e.key === 'Enter') go() }} />
      <Button size="sm" disabled={!change.trim() || busy} onClick={go}>{label}</Button>
    </div>
  )
}

/** The wand (AI redraw of one change; the pencil is the hand pixel retouch) that opens a picture's branch panel (sits inside one of the tile's corner chips); lit while the panel is open. */
export function EditToggle({ active, onClick, title = '改一处重抽（AI，花次数）' }: { active?: boolean; onClick: () => void; title?: string }) {
  return <Tip label={title} side="right"><Button size="icon-sm" variant="ghost" aria-pressed={active} aria-label="修改这张" onClick={onClick}><WandSparklesIcon /></Button></Tip>
}

/** The dashed "make something from this" panel (§59.41): opens right under the picture it is about, so the two read as one thing, and
 *  the pictures around it glide out of the way. `attached` ties it to the picture above with a short stroke. */
export function BranchPanel({ title, attached, onClose, children, className, ...rest }: {
  title: string; attached?: boolean; onClose?: () => void; children: ReactNode; className?: string; 'data-testid'?: string; 'data-to'?: string
}) {
  return (
    <div className={cn(stack('xs'), 'relative rounded-md border-2 border-dashed bg-background p-3', attached ? 'self-stretch border-white/60' : 'self-start border-foreground/30', className)} data-testid="branch-panel" {...rest}>
      {attached && <span aria-hidden className="absolute -top-2 left-1/2 h-2 w-0.5 bg-white/60" />}
      <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
        <span className="text-xs font-medium">{title}</span>
        {onClose && <Button size="icon-sm" variant="ghost" aria-label="收起" onClick={onClose}><XIcon /></Button>}
      </div>
      {children}
    </div>
  )
}

/** The branch panel every picture opens: the one-change field and what the new session will be given. */
export function EditPanel({ title, placeholder, hint, busy, onSubmit, onClose, label }: {
  label?: string; title: string; placeholder: string; hint: string; busy?: boolean; onSubmit: (change: string) => void; onClose: () => void
}) {
  return (
    <BranchPanel title={title} attached onClose={onClose}>
      <EditField autoFocus placeholder={placeholder} busy={busy} label={label} onSubmit={change => { onSubmit(change); onClose() }} />
      <Muted>{hint}</Muted>
    </BranchPanel>
  )
}
