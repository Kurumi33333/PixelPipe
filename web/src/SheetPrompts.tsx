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
import { Muted, row, stack } from '@/components/layout'
import type { CharacterDetail } from './api'
import { useCharacterMutations } from './queries'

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
    <div className={stack('lg')}>
      {origin && (
        <section className={stack('xs')}>
          <SectionTitle>资产原文（预置提示词）</SectionTitle>
          <p className="max-h-20 overflow-y-auto whitespace-pre-wrap border-l-2 border-foreground/20 pl-3 text-xs text-muted-foreground">{origin}</p>
        </section>
      )}
      <section className={stack('sm')}>
        <SectionTitle>外观</SectionTitle>
        <LookStudio look={ch.bible.look ?? {}} onChange={(look: Look) => m.updateBible.mutate({ fields: { look }, confirm: false })} />
      </section>
      <Collapsible defaultOpen={custom}>
        <CollapsibleTrigger render={<Button size="sm" variant="ghost" className="-ml-2.5 group" />}>
          <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]:rotate-90" />自定义提示词（可选）{custom && <span className="text-xs text-muted-foreground">· 已填写</span>}
        </CollapsibleTrigger>
        <CollapsibleContent>
          <div className={cn(stack('sm'), 'pt-2')}>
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
    </div>
  )
}

function SectionTitle({ children, hint }: { children: string; hint?: string }) {
  return (
    <div className={row('sm', { align: 'baseline' })}>
      <span className="text-sm font-medium">{children}</span>
      {hint && <Muted size="sm">{hint}</Muted>}
    </div>
  )
}
