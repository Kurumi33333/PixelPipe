// The text that decides a design-sheet draw. The look studio fills the page; under its figure (left column) sit the prompt that
// will be sent (open by default, copyable) and the hand-typed positive / negative prompt (closed unless filled). The column never
// scrolls as a whole: an open fold takes the height left over and scrolls inside (§157).
import { CheckIcon, ChevronRightIcon, CopyIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { cn } from '@/lib/utils'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { LookStudio, type Look } from '@/components/look-studio'
import { Muted, row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { InlineState } from '@/components/states'
import { api, type CharacterDetail, type SheetPromptPreview } from './api'
import { Choice } from './common'
import { copyText } from '@/lib/copy'
import { useCharacterMutations, useSheetPrompt } from './queries'

const isCreature = (ch: CharacterDetail) => ch.asset_class.startsWith('creature_') || ch.asset_class === 'flying'
const CHROMA_LABEL: Record<string, string> = { magenta: '洋红', green: '绿幕', blue: '蓝幕' }

export function SheetPrompts({ pid, ch, referenceIndices, onReferenceIndicesChange }: {
  pid: string; ch: CharacterDetail; referenceIndices: number[]; onReferenceIndicesChange: (indices: number[]) => void
}) {
  const m = useCharacterMutations(pid, ch.id)
  const { data, isError, isPlaceholderData } = useSheetPrompt(pid, ch, referenceIndices)
  // the custom prompt opens on its own when it is filled; the two share the column's height when both are open
  const [preview, setPreview] = useState(false)
  const [custom, setCustom] = useState(!!(ch.bible.sheet_prompt || ch.bible.sheet_negative))
  const previous = ch.life_stage?.previous
  return (
    <LookStudio key={ch.id} look={ch.bible.look ?? {}} name={ch.name}
      creature={isCreature(ch) ? data?.creature_look ?? null : undefined}
      onChange={(look: Look) => m.updateBible.mutate({ fields: { look }, confirm: false })}
      below={<>
        {data?.chroma_options && <div className={cn(row('sm', { align: 'center' }), 'justify-between')}>
          <span className="text-sm">抠图背景</span>
          <Choice value={data.chroma_key} ariaLabel="抠图背景" className="w-24"
            items={Object.entries(data.chroma_options).map(([value, name]) => ({ value, label: CHROMA_LABEL[name] ?? name }))}
            onChange={chroma_key => m.updateBible.mutate({ fields: { chroma_key }, confirm: false })} />
        </div>}
        {previous && !previous.sheet_id && <InlineState>先采用{previous.variant_name}的设计稿。</InlineState>}
        {(!data || data.references.length > 0) &&
          <SheetReferencePicker pid={pid} ch={ch} references={data?.references ?? []} loading={!data && !isError} error={isError}
            title={previous ? '上一阶段参考图' : undefined}
            referenceIndices={referenceIndices} onReferenceIndicesChange={onReferenceIndicesChange} />}
        <PromptPreview pid={pid} ch={ch} data={isPlaceholderData ? undefined : data} referenceIndices={referenceIndices} open={preview} onOpenChange={setPreview} />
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
export function selectedSheetReferences(references: SheetPromptPreview['references'], indices: number[]) {
  return new Set(references.filter(ref => ref.required || indices.includes(ref.index)).map(ref => ref.index))
}

export function SheetReferencePicker({ pid, ch, references, loading, error, referenceIndices, onReferenceIndicesChange,
  defaultOpen = true, open: controlledOpen, onOpenChange, title = '参考已有设计稿（可选）' }: {
  pid: string; ch: CharacterDetail; references: SheetPromptPreview['references']; loading?: boolean; error?: boolean; referenceIndices: number[]
  onReferenceIndicesChange: (indices: number[]) => void; defaultOpen?: boolean; open?: boolean; onOpenChange?: (open: boolean) => void; title?: string
}) {
  const [open, setOpen] = useState(defaultOpen)
  const required = references.filter(ref => ref.required)
  const optional = references.filter(ref => !ref.required)
  const selected = selectedSheetReferences(references, referenceIndices)
  const update = (index: number, checked: boolean) => onReferenceIndicesChange(
    checked ? [...new Set([...referenceIndices, index])].sort((a, b) => a - b) : referenceIndices.filter(i => i !== index),
  )
  return (
    <Fold title={title} note={<span className="text-xs text-muted-foreground">· 已选 {selected.size}/{references.length}</span>}
      open={controlledOpen ?? open} onOpenChange={onOpenChange ?? setOpen}>
      {references.length ? <>
        <div className={cn(row('xs', { align: 'center' }), 'justify-between')}>
          <Muted size="sm">{required.length ? '上一阶段已采用的设计稿会随生成发送。你也可以勾选其他素材。' : isCreature(ch)
            ? '选中的图片会随提示发送，用于保留生物的结构、纹样和配色。全不选就只按文字设定。'
            : '选中的图片和对应提示会一起发送；全不选就只按文字设定。只学脸、发型、配色和服装特征，身材比例和姿势不会照搬（比例固定三头半）。'}</Muted>
          {optional.length > 0 && <div className={row('xs')}>
            <Button size="xs" variant="ghost" disabled={selected.size === references.length} onClick={() => onReferenceIndicesChange(references.map(ref => ref.index))}>全选</Button>
            <Button size="xs" variant="ghost" disabled={selected.size === required.length} onClick={() => onReferenceIndicesChange([])}>{required.length ? '取消附加' : '全不选'}</Button>
          </div>}
        </div>
        <div className={cn(row('sm'), 'max-w-full overflow-x-auto py-1')} aria-label="可选的角色参考图">
          {references.map(reference => {
            const checked = selected.has(reference.index)
            return (
              <Press key={reference.index} aria-pressed={checked} disabled={reference.required} title={reference.label} onClick={() => update(reference.index, !checked)}
                className={cn('group relative w-20 shrink-0 overflow-hidden rounded-md border p-1 text-left transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
                  reference.required && 'disabled:cursor-default disabled:opacity-100',
                  checked ? 'border-foreground bg-muted' : 'border-border hover:border-foreground/50')}>
                <img src={api.sheetReferenceImage(pid, ch.id, reference.index, ch.life_stage?.previous?.sheet_id)} alt="" loading="lazy"
                  className="pixel h-12 w-full rounded-sm bg-muted object-contain" />
                <span className="block truncate pt-1 text-[10px] text-muted-foreground">{reference.label}</span>
                {checked && <CheckIcon aria-hidden className="absolute right-1.5 top-1.5 size-4 rounded-full bg-background p-0.5 text-foreground" />}
              </Press>
            )
          })}
        </div>
      </> : <Muted size="sm">{loading ? '正在读取可用参考图…' : error ? '参考图读取失败，请刷新页面后重试。' : '当前角色没有可用的相关设计稿或已采用素材。'}</Muted>}
    </Fold>
  )
}

function PromptPreview({ pid, ch, data, referenceIndices, open, onOpenChange }: {
  pid: string; ch: CharacterDetail; data?: SheetPromptPreview; referenceIndices: number[]; open: boolean; onOpenChange: (o: boolean) => void
}) {
  const selected = selectedSheetReferences(data?.references ?? [], referenceIndices)
  const references = data?.references.filter(reference => selected.has(reference.index)) ?? []
  return (
    <Fold title="将发送的提示词" open={open} onOpenChange={onOpenChange} grow
      action={<Button size="icon-sm" variant="ghost" aria-label="复制提示词" title="复制提示词" disabled={!data} onClick={() => data && copyText(data.prompt, '提示词')}><CopyIcon /></Button>}>
      {references.length ? <div className={cn(row('sm'), 'max-w-full overflow-x-auto py-1')} aria-label="本次附带的角色参考图">
        {references.map(reference => (
          <figure key={reference.index} className="w-16 shrink-0">
            <img src={api.sheetReferenceImage(pid, ch.id, reference.index, ch.life_stage?.previous?.sheet_id)} alt={reference.label} title={reference.label}
              className="pixel h-12 w-16 rounded border bg-muted object-contain" />
            <figcaption className="truncate text-[10px] text-muted-foreground" title={reference.label}>{reference.label}</figcaption>
          </figure>
        ))}
      </div> : <Muted size="sm">本次不附带角色参考图。</Muted>}
      <Muted size="sm" className="shrink-0">{isCreature(ch)
        ? '目标质量图用于对齐像素工艺和明暗。生物的结构和比例以自己的设定为准。'
        : '另外每次都会固定附带一张「目标质量图」（排在所有图片最后）：只用来对齐像素工艺和上色，不会照搬里面的角色。'}</Muted>
      <pre className="min-h-24 flex-1 overflow-y-auto whitespace-pre-wrap rounded-md bg-muted p-2.5 text-xs" data-testid="sheet-prompt-preview">{data?.prompt ?? '…'}</pre>
      {!!data?.random && <Muted className="shrink-0">另有 {data.random} 项外观没锁定，每次抽卡随机，这里看不到。</Muted>}
    </Fold>
  )
}

// Words that pull a figure away from the fixed 3.5-head build (handbook §340); only a hint, the text is still sent as typed.
const PROPORTION_RISK = /高挑|修长|长腿|细长|纤细|苗条|瘦高|高大|写实|真实|高清|细腻|精细|tall|slender|slim|long legs|realistic|photoreal|hi-?res|highly detailed/gi

function CustomPrompt({ pid, ch, open, onOpenChange }: { pid: string; ch: CharacterDetail; open: boolean; onOpenChange: (o: boolean) => void }) {
  const m = useCharacterMutations(pid, ch.id)
  const [pos, setPos] = useState(ch.bible.sheet_prompt ?? '')
  const [neg, setNeg] = useState(ch.bible.sheet_negative ?? '')
  const save = () => {
    if (pos.trim() !== (ch.bible.sheet_prompt ?? '') || neg.trim() !== (ch.bible.sheet_negative ?? ''))
      m.updateBible.mutate({ fields: { sheet_prompt: pos.trim(), sheet_negative: neg.trim() }, confirm: false })
  }
  const risky = isCreature(ch) ? [] : [...new Set(pos.match(PROPORTION_RISK) ?? [])]
  const custom = !!(pos || neg)
  return (
    <Fold title="自定义提示词" note={custom && <span className="text-xs text-muted-foreground">· 已填写</span>} open={open} onOpenChange={onOpenChange} grow>
      <Muted>留空就用资产原文加外观；填了就替换这两者。</Muted>
      {/* the positive prompt is the part that grows; the negative one stays one line */}
      <Textarea aria-label="正向提示词" placeholder="正向" className="min-h-16 flex-1 resize-none text-xs" value={pos} onChange={e => setPos(e.target.value)} onBlur={save} />
      {risky.length > 0 && <Muted size="sm" className="shrink-0 text-amber-600">「{risky.join('、')}」会把比例带歪（变高、变细、腿变长、画面变碎），建议删掉：比例已固定为三头半。</Muted>}
      <Input aria-label="负向提示词" placeholder="负向（可留空）" className="shrink-0 text-xs" value={neg} onChange={e => setNeg(e.target.value)} onBlur={save} />
    </Fold>
  )
}
