// The text that decides a design-sheet draw: the asset's own words, the look parameters, a hand-typed positive / negative prompt.
import { ChevronRightIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { cn } from '@/lib/utils'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { LookStudio, type Look } from '@/components/look-studio'
import { Muted, stack } from '@/components/layout'
import type { CharacterDetail } from './api'
import { useCharacterMutations, useSheetPrompt } from './queries'

export function SheetPrompts({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const m = useCharacterMutations(pid, ch.id)
  const [pos, setPos] = useState(ch.bible.sheet_prompt ?? '')
  const [neg, setNeg] = useState(ch.bible.sheet_negative ?? '')
  const save = () => {
    if (pos.trim() !== (ch.bible.sheet_prompt ?? '') || neg.trim() !== (ch.bible.sheet_negative ?? ''))
      m.updateBible.mutate({ fields: { sheet_prompt: pos.trim(), sheet_negative: neg.trim() }, confirm: false })
  }
  const origin = ch.roster_source?.source || ch.bible.idea
  const custom = !!(pos || neg)
  return (
    <div className={stack('md')}>
      <LookStudio look={ch.bible.look ?? {}} onChange={(look: Look) => m.updateBible.mutate({ fields: { look }, confirm: false })} />
      <Collapsible defaultOpen={custom}>
        <CollapsibleTrigger render={<Button size="sm" variant="ghost" className="group" />}>
          <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]:rotate-90" />自定义提示词（可选）{custom && <span className="text-xs text-muted-foreground">· 已填写</span>}
        </CollapsibleTrigger>
        <CollapsibleContent>
          <div className={cn(stack('sm'), 'pt-2')}>
            <Muted size="sm">留空就用资产原文加外观；填了就替换这两者。</Muted>
            {origin && <p className="max-h-20 overflow-y-auto whitespace-pre-wrap border-l-2 border-foreground/20 pl-3 text-xs text-muted-foreground">{origin}</p>}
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
      <PromptPreview pid={pid} ch={ch} />
    </div>
  )
}

/** Everything that will be sent as the prompt, as it reads now. */
function PromptPreview({ pid, ch }: { pid: string; ch: CharacterDetail }) {
  const { data } = useSheetPrompt(pid, ch)
  return (
    <Collapsible>
      <CollapsibleTrigger render={<Button size="sm" variant="ghost" className="group" />}>
        <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]:rotate-90" />发送预览
      </CollapsibleTrigger>
      <CollapsibleContent>
        <div className={cn(stack('xs'), 'pt-2')}>
          <pre className="max-h-72 overflow-y-auto whitespace-pre-wrap rounded-md bg-muted p-3 text-xs" data-testid="sheet-prompt-preview">{data?.prompt ?? '…'}</pre>
          {!!data?.random && <Muted size="sm">另有 {data.random} 项外观没锁定，每次抽卡随机决定，所以这里看不到。</Muted>}
        </div>
      </CollapsibleContent>
    </Collapsible>
  )
}
