// The text that decides a design-sheet draw. The look studio fills the page; under its figure (left column) sit the prompt that
// will be sent (open by default, copyable) and the hand-typed positive / negative prompt (closed unless filled).
import { ChevronRightIcon, CopyIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { cn } from '@/lib/utils'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { toast } from '@/components/ui/toast'
import { LookStudio, type Look } from '@/components/look-studio'
import { Muted, row, stack } from '@/components/layout'
import type { CharacterDetail } from './api'
import { useCharacterMutations, useSheetPrompt } from './queries'

const copy = (text: string, what: string) => {
  navigator.clipboard.writeText(text).then(
    () => toast.add({ title: `已复制${what}`, type: 'success' }),
    () => toast.add({ title: '复制失败', description: '浏览器拒绝了剪贴板', type: 'error' }))
}

export function SheetPrompts({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  return (
    <LookStudio look={ch.bible.look ?? {}} onChange={(look: Look) => m.updateBible.mutate({ fields: { look }, confirm: false })}
      below={<><PromptPreview pid={pid} ch={ch} /><CustomPrompt ch={ch} pid={pid} /></>} />
  )
}

/** Everything that will be sent as the prompt, as it reads now. */
function PromptPreview({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const { data } = useSheetPrompt(pid, ch)
  return (
    <Collapsible defaultOpen>
      <div className={row('xs', { align: 'center' })}>
        <CollapsibleTrigger render={<Button size="sm" variant="ghost" className="group flex-1 justify-start" />}>
          <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]:rotate-90" />将发送的提示词
        </CollapsibleTrigger>
        <Button size="icon-sm" variant="ghost" aria-label="复制提示词" title="复制提示词" disabled={!data} onClick={() => data && copy(data.prompt, '提示词')}><CopyIcon /></Button>
      </div>
      <CollapsibleContent>
        <div className={stack('xs')}>
          <pre className="max-h-64 overflow-y-auto whitespace-pre-wrap rounded-md bg-muted p-2.5 text-xs" data-testid="sheet-prompt-preview">{data?.prompt ?? '…'}</pre>
          {!!data?.random && <Muted size="sm">另有 {data.random} 项外观没锁定，每次抽卡随机，这里看不到。</Muted>}
        </div>
      </CollapsibleContent>
    </Collapsible>
  )
}

function CustomPrompt({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [pos, setPos] = useState(ch.bible.sheet_prompt ?? '')
  const [neg, setNeg] = useState(ch.bible.sheet_negative ?? '')
  const save = () => {
    if (pos.trim() !== (ch.bible.sheet_prompt ?? '') || neg.trim() !== (ch.bible.sheet_negative ?? ''))
      m.updateBible.mutate({ fields: { sheet_prompt: pos.trim(), sheet_negative: neg.trim() }, confirm: false })
  }
  const custom = !!(pos || neg)
  return (
    <Collapsible defaultOpen={custom}>
      <CollapsibleTrigger render={<Button size="sm" variant="ghost" className="group w-full justify-start" />}>
        <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]:rotate-90" />自定义提示词{custom && <span className="text-xs text-muted-foreground">· 已填写</span>}
      </CollapsibleTrigger>
      <CollapsibleContent>
        <div className={cn(stack('sm'), 'pt-1')}>
          <Muted size="sm">留空就用资产原文加外观；填了就替换这两者。</Muted>
          <Field>
            <FieldLabel htmlFor="sheet-pos">正向</FieldLabel>
            <Textarea id="sheet-pos" rows={3} value={pos} onChange={e => setPos(e.target.value)} onBlur={save} />
          </Field>
          <Field>
            <FieldLabel htmlFor="sheet-neg">负向</FieldLabel>
            <Input id="sheet-neg" value={neg} onChange={e => setNeg(e.target.value)} onBlur={save} placeholder="可留空" />
          </Field>
        </div>
      </CollapsibleContent>
    </Collapsible>
  )
}
