// The text that decides a design-sheet draw. The look studio fills the page; under its figure (left column) sit the prompt that
// will be sent (open by default, copyable) and the hand-typed positive / negative prompt (closed unless filled). The column never
// scrolls as a whole: an open fold takes the height left over and scrolls inside (§157).
import { ChevronRightIcon, CopyIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { cn } from '@/lib/utils'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { LookStudio, type Look } from '@/components/look-studio'
import { Muted, row, stack } from '@/components/layout'
import type { CharacterDetail } from './api'
import { copyText } from '@/lib/copy'
import { useCharacterMutations, useSheetPrompt } from './queries'

export function SheetPrompts({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  // the custom prompt opens on its own when it is filled; the two share the column's height when both are open
  const [preview, setPreview] = useState(true)
  const [custom, setCustom] = useState(!!(ch.bible.sheet_prompt || ch.bible.sheet_negative))
  return (
    <LookStudio look={ch.bible.look ?? {}} onChange={(look: Look) => m.updateBible.mutate({ fields: { look }, confirm: false })}
      below={<>
        <PromptPreview pid={pid} ch={ch} open={preview} onOpenChange={setPreview} />
        <CustomPrompt ch={ch} pid={pid} open={custom} onOpenChange={setCustom} />
      </>} />
  )
}

/** One fold of the left column (§157): its header is a full-width row; open, it takes the height left over and its body scrolls inside. */
function Fold({ title, note, action, open, onOpenChange, grow, children }: {
  title: string; note?: ReactNode; action?: ReactNode; open: boolean; onOpenChange: (o: boolean) => void; grow?: boolean; children: ReactNode
}) {
  return (
    <Collapsible open={open} onOpenChange={onOpenChange} className={cn(stack('xs'), 'min-h-0 shrink-0', open && grow && 'flex-1')}>
      <div className={cn(row('xs', { align: 'center' }), 'shrink-0 rounded-md bg-muted/40')}>
        <CollapsibleTrigger render={<Button size="sm" variant="ghost" className="group min-w-0 flex-1 justify-start" />}>
          <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]:rotate-90" />{title}{note}
        </CollapsibleTrigger>
        {action}
      </div>
      <CollapsibleContent className={cn(stack('xs'), 'min-h-0', grow && 'flex-1')}>{children}</CollapsibleContent>
    </Collapsible>
  )
}

/** Everything that will be sent as the prompt, as it reads now. */
function PromptPreview({ pid, ch, open, onOpenChange }: { pid: string; ch: CharacterDetail; open: boolean; onOpenChange: (o: boolean) => void }) {
  const { data } = useSheetPrompt(pid, ch)
  return (
    <Fold title="将发送的提示词" open={open} onOpenChange={onOpenChange} grow
      action={<Button size="icon-sm" variant="ghost" aria-label="复制提示词" title="复制提示词" disabled={!data} onClick={() => data && copyText(data.prompt, '提示词')}><CopyIcon /></Button>}>
      <pre className="min-h-24 flex-1 overflow-y-auto whitespace-pre-wrap rounded-md bg-muted p-2.5 text-xs" data-testid="sheet-prompt-preview">{data?.prompt ?? '…'}</pre>
      {!!data?.random && <Muted className="shrink-0">另有 {data.random} 项外观没锁定，每次抽卡随机，这里看不到。</Muted>}
    </Fold>
  )
}

function CustomPrompt({ pid, ch, open, onOpenChange }: { pid: string; ch: CharacterDetail; open: boolean; onOpenChange: (o: boolean) => void }) {
  const m = useCharacterMutations(pid, ch.id)
  const [pos, setPos] = useState(ch.bible.sheet_prompt ?? '')
  const [neg, setNeg] = useState(ch.bible.sheet_negative ?? '')
  const save = () => {
    if (pos.trim() !== (ch.bible.sheet_prompt ?? '') || neg.trim() !== (ch.bible.sheet_negative ?? ''))
      m.updateBible.mutate({ fields: { sheet_prompt: pos.trim(), sheet_negative: neg.trim() }, confirm: false })
  }
  const custom = !!(pos || neg)
  return (
    <Fold title="自定义提示词" note={custom && <span className="text-xs text-muted-foreground">· 已填写</span>} open={open} onOpenChange={onOpenChange} grow>
      <Muted>留空就用资产原文加外观；填了就替换这两者。</Muted>
      {/* the positive prompt is the part that grows; the negative one stays one line */}
      <Textarea aria-label="正向提示词" placeholder="正向" className="min-h-16 flex-1 resize-none text-xs" value={pos} onChange={e => setPos(e.target.value)} onBlur={save} />
      <Input aria-label="负向提示词" placeholder="负向（可留空）" className="shrink-0 text-xs" value={neg} onChange={e => setNeg(e.target.value)} onBlur={save} />
    </Fold>
  )
}
