// The prompt book (handbook §136, §138): every prompt a character's draws send, read in Chinese. Two columns that fit one screen:
// left, the prompts in collapsible groups (the only part that scrolls; a motion is one line with its four directions); right, the
// chosen prompt drawn straight on the page: the attached pictures in sending order, then the prompt part by part.
import { ChevronRightIcon, CopyIcon, ImageOffIcon } from 'lucide-react'
import { useState } from 'react'
import { Choice } from './common'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { ScrollArea } from '@/components/ui/scroll-area'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { toast } from '@/components/ui/toast'
import { Muted, PageTitle, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { api, type PromptBookEntry } from './api'
import { useCharacters, usePromptBook, usePromptPreview } from './queries'

const GROUPS = ['设计稿', '四面', '动作', '视频', '单张', '改一处']
const BY_CLIP = new Set(['动作', '视频'])   // one line per motion, its directions side by side
const DIR_SHORT: Record<string, string> = { 正面: '正', 背面: '背', 右侧: '右', 左侧: '左' }

const copy = (text: string) => {
  navigator.clipboard.writeText(text).then(
    () => toast.add({ title: '已复制英文原文', type: 'success' }),
    () => toast.add({ title: '复制失败', description: '浏览器拒绝了剪贴板', type: 'error' }))
}

export function PromptBookPage({ pid }: { pid: string }) {
  const { data: chars = [] } = useCharacters(pid)
  const [picked, setCid] = useState<string>()
  const cid = picked ?? chars[0]?.id ?? ''
  const { data: book = [] } = usePromptBook(pid, cid)
  const [picks, setPicks] = useState<Record<string, string>>({})
  const key = picks[cid] ?? book[0]?.key ?? ''
  const entry = book.find(e => e.key === key)
  return (
    <div className="grid h-full min-h-0 grid-rows-[minmax(0,2fr)_minmax(0,3fr)] gap-4 lg:grid-cols-[17rem_minmax(0,1fr)] lg:grid-rows-1 lg:gap-6">
      <aside className={cn(stack('md'), 'min-h-0 lg:border-r lg:pr-4')}>
        <div className={stack('sm')}>
          <PageTitle>提示词手册</PageTitle>
          <Choice ariaLabel="角色" value={cid || undefined} onChange={setCid} items={chars.map(c => ({ value: c.id, label: c.name }))} />
        </div>
        <ScrollArea className="min-h-0 flex-1">
          <EntryList book={book} active={key} onPick={k => setPicks(p => ({ ...p, [cid]: k }))} />
        </ScrollArea>
      </aside>
      {entry ? <Entry key={`${cid}-${key}`} pid={pid} cid={cid} entry={entry} /> : <Muted size="sm">这个角色还没有提示词。</Muted>}
    </div>
  )
}

function EntryList({ book, active, onPick }: { book: PromptBookEntry[]; active: string; onPick: (key: string) => void }) {
  const item = (e: PromptBookEntry, label: string, className?: string) => (
    <button key={e.key} type="button" onClick={() => onPick(e.key)} title={e.label}
      className={cn('truncate rounded-md px-2 py-1 text-left text-sm hover:bg-accent', e.key === active && 'bg-accent font-medium', className)}>{label}</button>
  )
  return (
    <nav className={cn(stack('sm'), 'pb-4')} aria-label="提示词列表">
      {GROUPS.filter(g => book.some(e => e.group === g)).map(g => {
        const entries = book.filter(e => e.group === g)
        const clips = BY_CLIP.has(g) ? [...new Set(entries.map(e => e.label.split(' · ')[0]))] : []
        return (
          <Collapsible key={g} defaultOpen={g !== '视频' || entries.some(e => e.key === active)}>
            <CollapsibleTrigger className={cn(row('xs', { align: 'center' }), 'group w-full px-1 py-1 text-xs font-medium text-muted-foreground hover:text-foreground')}>
              <ChevronRightIcon className="size-3.5 transition-transform group-data-[panel-open]:rotate-90" />{g}
              <span className="ml-auto tabular-nums">{entries.length}</span>
            </CollapsibleTrigger>
            <CollapsibleContent>
              {BY_CLIP.has(g)
                ? <div className="grid grid-cols-[minmax(0,1fr)_repeat(4,1.75rem)] items-center gap-x-0.5 pl-4">
                    {clips.map(c => (
                      <ClipRow key={c} clip={c} entries={entries.filter(e => e.label.split(' · ')[0] === c)} item={item} />
                    ))}
                  </div>
                : <div className={cn(stack('xs'), 'pl-4')}>{entries.map(e => item(e, e.label))}</div>}
            </CollapsibleContent>
          </Collapsible>
        )
      })}
    </nav>
  )
}

function ClipRow({ clip, entries, item }: { clip: string; entries: PromptBookEntry[]; item: (e: PromptBookEntry, label: string, className?: string) => React.ReactNode }) {
  const at = (d: string) => entries.find(e => e.label.split(' · ')[1] === d)
  return (
    <>
      <span className="truncate text-sm">{clip}</span>
      {Object.keys(DIR_SHORT).map(d => {
        const e = at(d)
        return e ? item(e, DIR_SHORT[d], 'px-0 text-center') : <span key={d} />
      })}
    </>
  )
}

function Entry({ pid, cid, entry }: { pid: string; cid: string; entry: PromptBookEntry }) {
  const [noGuide, setNoGuide] = useState(false)
  const [lang, setLang] = useState<'zh' | 'en'>('zh')
  const { data, isError, error } = usePromptPreview(pid, cid, entry.key, noGuide)
  const motion = entry.key.startsWith('spec:')
  return (
    <section className={cn(stack('md'), 'min-h-0 min-w-0')}>
      <header className={row('md', { align: 'center', wrap: true })}>
        <div className={cn(row('sm', { align: 'baseline' }), 'min-w-0')}>
          <h2 className="shrink-0 text-lg font-semibold">{entry.label}</h2>
          <Muted size="sm" className="truncate" title={data?.note || undefined}>{data?.note || '长相只来自参考图；提示词只管任务、版式、朝向、镜头、动作和底色'}</Muted>
        </div>
        <div className={cn(row('md', { align: 'center' }), 'ml-auto')}>
          {motion && (
            <label className={cn(row('sm', { align: 'center' }), 'cursor-pointer text-xs')} title="看不用姿势引导图时，参考图和提示词会变成什么样">
              <Checkbox checked={noGuide} onCheckedChange={v => setNoGuide(v === true)} />不用引导图
            </label>
          )}
          <ToggleGroup variant="outline" size="sm" value={[lang]} onValueChange={v => v[0] && setLang(v[0] as 'zh' | 'en')} aria-label="语言">
            <ToggleGroupItem value="zh">中文</ToggleGroupItem>
            <ToggleGroupItem value="en" title="实际发出去的英文">英文原文</ToggleGroupItem>
          </ToggleGroup>
          <Button size="sm" variant="ghost" disabled={!data} onClick={() => data && copy(data.prompt)}><CopyIcon data-icon="inline-start" />复制</Button>
        </div>
      </header>
      {isError && <Muted size="sm" className="text-fail">{String(error)}</Muted>}
      {data && (
        <div className="grid min-h-0 flex-1 items-start gap-6 md:grid-cols-[8.5rem_minmax(0,1fr)]">
          <div className={stack('md')}>
            <div className="text-xs font-medium text-muted-foreground">参考图 · 按发送顺序</div>
            {!data.refs.length && <Muted>不带参考图</Muted>}
            {data.refs.map((r, i) => (
              <figure key={i} className={stack('xs')}>
                <div className="grid aspect-square place-items-center overflow-hidden rounded-md bg-muted">
                  {r.path
                    ? <img src={api.promptBookFile(pid, r.path)} alt={r.role} className="size-full object-contain [image-rendering:pixelated]" />
                    : <ImageOffIcon className="size-5 text-muted-foreground" />}
                </div>
                <figcaption className="text-xs leading-snug"><span className="font-medium">{i + 1}.</span> {r.role}</figcaption>
                {r.missing && <Muted className="text-warn">{r.missing}</Muted>}
              </figure>
            ))}
            {/* the agent header is the same wrapper on every Codex prompt and never reaches the image model: one line, text on hover */}
            {data.segments.filter(s => s.key === 'header').map(s => (
              <Muted key={s.key} className="cursor-help border-t pt-2 leading-snug" title={`${s.zh}\n\n${s.en}`}>外面还包一层给 Agent 的指令（只画一次、不要重试），不进生图模型</Muted>
            ))}
          </div>
          <dl className="grid min-h-0 grid-cols-[8.5rem_minmax(0,1fr)] content-start gap-x-4 gap-y-1 self-stretch overflow-y-auto">
            {data.segments.filter(s => s.key !== 'header').map(s => (
              <div key={s.key} className="col-span-2 grid grid-cols-subgrid border-b pb-1 last:border-b-0">
                <dt className="min-w-0">
                  <div className="text-sm font-medium">{s.title}</div>
                  <div className={cn(lang === 'zh' ? 'line-clamp-2' : 'line-clamp-1', 'text-[11px] leading-tight text-muted-foreground')} title={s.source}>{s.source}</div>
                </dt>
                <dd className={cn('whitespace-pre-wrap leading-snug', lang === 'zh' ? 'text-sm' : 'text-[11px]')}>{lang === 'zh' ? s.zh : s.en}</dd>
              </div>
            ))}
          </dl>
        </div>
      )}
    </section>
  )
}
