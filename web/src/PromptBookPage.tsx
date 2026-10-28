// The prompt book (handbook §136): every prompt a character's draws send, in one place, read in Chinese. Left: the prompts this
// character has, grouped by step. Right: the pictures attached in the order they are sent (each with what it is for), then the
// prompt taken apart, Chinese reading first and the English that is really sent on demand.
import { CopyIcon, ImageOffIcon } from 'lucide-react'
import { useState } from 'react'
import { Choice } from './common'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { toast } from '@/components/ui/toast'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { api, type PromptBookEntry } from './api'
import { useCharacters, usePromptBook, usePromptPreview } from './queries'

const GROUPS = ['设计稿', '四面', '动作', '视频', '单张', '改一处']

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
  return (
    <Page width="wide" gap="lg">
      <div className={row('md', { align: 'center', wrap: true })}>
        <PageTitle>提示词手册</PageTitle>
        <Choice className="w-56" ariaLabel="角色" value={cid || undefined} onChange={setCid}
          items={chars.map(c => ({ value: c.id, label: c.name }))} />
      </div>
      <Muted size="sm">这个角色每一次抽卡发出去的提示词和参考图，都在这里。长相只来自参考图；提示词只管任务、版式、朝向、镜头、动作和底色——设计稿是唯一描述长相的那一条。</Muted>
      <div className="grid items-start gap-4 lg:grid-cols-[15rem_minmax(0,1fr)]">
        <EntryList book={book} active={key} onPick={k => setPicks(p => ({ ...p, [cid]: k }))} />
        {key ? <Entry pid={pid} cid={cid} entryKey={key} /> : <Muted size="sm">这个角色还没有提示词。</Muted>}
      </div>
    </Page>
  )
}

function EntryList({ book, active, onPick }: { book: PromptBookEntry[]; active: string; onPick: (key: string) => void }) {
  return (
    <nav className={cn(stack('md'), 'lg:sticky lg:top-0')} aria-label="提示词列表">
      {GROUPS.filter(g => book.some(e => e.group === g)).map(g => (
        <div key={g} className={stack('xs')}>
          <div className="px-2 text-xs font-medium text-muted-foreground">{g}</div>
          {book.filter(e => e.group === g).map(e => (
            <Button key={e.key} size="sm" variant={e.key === active ? 'secondary' : 'ghost'} className="justify-start truncate"
              onClick={() => onPick(e.key)}>{e.label}</Button>
          ))}
        </div>
      ))}
    </nav>
  )
}

function Entry({ pid, cid, entryKey }: { pid: string; cid: string; entryKey: string }) {
  const [noGuide, setNoGuide] = useState(false)
  const [english, setEnglish] = useState(false)
  const { data, isError, error } = usePromptPreview(pid, cid, entryKey, noGuide)
  if (isError) return <Muted size="sm" className="text-fail">{String(error)}</Muted>
  if (!data) return <Muted size="sm">…</Muted>
  const motion = entryKey.startsWith('spec:')
  return (
    <div className={cn(stack('lg'), 'min-w-0')}>
      <Card>
        <CardHeader>
          <CardTitle>参考图（按发送顺序）</CardTitle>
          <CardDescription>{data.refs.length ? '模型照这些图画；谁管长相、谁只管姿势，看每张下面的说明。' : '这一条不带参考图。'}</CardDescription>
          {motion && (
            <CardAction>
              <label className={cn(row('sm', { align: 'center' }), 'cursor-pointer text-xs')} title="看不用姿势引导图时，参考图和提示词会变成什么样">
                <Checkbox checked={noGuide} onCheckedChange={v => setNoGuide(v === true)} />不用引导图
              </label>
            </CardAction>
          )}
        </CardHeader>
        {!!data.refs.length && (
          <CardContent className={row('md', { wrap: true, align: 'start' })}>
            {data.refs.map((r, i) => (
              <figure key={i} className={cn(stack('xs'), 'w-44')}>
                <div className="grid aspect-square place-items-center overflow-hidden rounded-md bg-muted">
                  {r.path
                    ? <img src={api.promptBookFile(pid, r.path)} alt={r.role} className="size-full object-contain [image-rendering:pixelated]" />
                    : <ImageOffIcon className="size-6 text-muted-foreground" />}
                </div>
                <figcaption className="text-xs"><span className="font-medium">第 {i + 1} 张</span>　{r.role}</figcaption>
                {r.missing && <Muted className="text-warn">{r.missing}</Muted>}
              </figure>
            ))}
          </CardContent>
        )}
      </Card>
      <Card>
        <CardHeader>
          <CardTitle>提示词</CardTitle>
          {data.note && <CardDescription>{data.note}</CardDescription>}
          <CardAction className={row('xs', { align: 'center' })}>
            <label className={cn(row('sm', { align: 'center' }), 'cursor-pointer text-xs')}>
              <Checkbox checked={english} onCheckedChange={v => setEnglish(v === true)} />显示英文原文
            </label>
            <Button size="sm" variant="ghost" onClick={() => copy(data.prompt)}><CopyIcon data-icon="inline-start" />复制</Button>
          </CardAction>
        </CardHeader>
        <CardContent className={stack('md')}>
          {data.segments.map(s => (
            <section key={s.key} className={cn(stack('xs'), 'border-l-2 pl-3')}>
              <div className={row('sm', { align: 'baseline', wrap: true })}>
                <span className="text-sm font-medium">{s.title}</span>
                <Badge variant="outline" className="font-normal text-muted-foreground">{s.source}</Badge>
              </div>
              <p className="whitespace-pre-wrap text-sm">{s.zh}</p>
              {english && <pre className="whitespace-pre-wrap rounded-md bg-muted p-2 font-mono text-xs text-muted-foreground">{s.en}</pre>}
            </section>
          ))}
        </CardContent>
      </Card>
    </div>
  )
}
