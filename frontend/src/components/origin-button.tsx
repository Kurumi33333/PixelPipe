// The one inspector for a generation (handbook §344): the prompt we compiled, what the image tool really received (the Codex session log),
// every picture it was given (in sending order) and how long it took. Image, video and edit draws all open this same dialog.
import { InfoIcon } from 'lucide-react'
import { useParams } from '@tanstack/react-router'
import { useState } from 'react'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { api, ENGINE_LABEL, type Origin } from '@/api'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

function Inputs({ pid, base, gid, names }: { pid: string; base: 'generations' | 'sheets'; gid: number; names: string[] }) {
  return (
    <div className={stack('xs')}>
      <span className="text-xs font-medium">一起发给模型的图片（按发送顺序，共 {names.length} 张）</span>
      {names.length
        ? <div className={row('sm', { wrap: true })} data-testid="origin-inputs">
            {names.map((n, i) => (
              <figure key={n} className="w-24">
                <img src={api.inputImage(pid, base, gid, n)} alt={`第 ${i + 1} 张`}
                  className="pixel h-24 w-24 rounded border bg-muted object-contain" />
                <figcaption className="truncate text-[10px] text-muted-foreground" title={n}>{i + 1}. {n.replace(/^\d+_/, '')}</figcaption>
              </figure>
            ))}
          </div>
        : <Muted>没有附带图片（只发了文字，或这张图是在记录功能上线前生成的）</Muted>}
    </div>
  )
}

/** A compiled prompt is one bullet per line ("- Label: text"); read it as a label column and a text column, with the agent's opening
 *  instructions (the lines before the first bullet) set apart in small grey. */
function parsePrompt(text: string) {
  const intro: string[] = []
  const items: { label: string; body: string }[] = []
  for (const raw of text.split(/\r?\n/)) {
    const line = raw.trimEnd()
    if (!line.trim()) continue
    if (line.startsWith('- ')) {
      const m = /^- ([^:：]{1,48})[:：]\s*([\s\S]*)$/.exec(line)
      items.push(m ? { label: m[1], body: m[2] } : { label: '', body: line.slice(2) })
    } else if (items.length) items[items.length - 1].body += `\n${line}`
    else intro.push(line)
  }
  return { intro, items }
}

function PromptText({ text }: { text: string }) {
  const { intro, items } = parsePrompt(text)
  // an unstructured text (a video or edit prompt) is shown as it is
  if (!items.length) return <pre className="whitespace-pre-wrap break-words rounded-md bg-muted/50 p-3 text-sm leading-relaxed">{text}</pre>
  return (
    <div className={cn(stack('sm'), 'rounded-md bg-muted/50 p-3')}>
      {intro.length > 0 && <p className="whitespace-pre-wrap text-xs leading-relaxed text-muted-foreground">{intro.join(' ')}</p>}
      <dl className="grid grid-cols-[8rem_1fr] gap-x-4 gap-y-2.5 text-sm leading-relaxed">
        {items.map((it, i) => (
          <div key={i} className="contents">
            <dt className="text-xs font-medium leading-relaxed text-muted-foreground">{it.label}</dt>
            <dd className="whitespace-pre-wrap break-words">{it.body}</dd>
          </div>
        ))}
      </dl>
    </div>
  )
}

const LANG_KEY = 'pixelpipe.originLang'
const readLang = (): 'zh' | 'en' => { try { return localStorage.getItem(LANG_KEY) === 'en' ? 'en' : 'zh' } catch { return 'zh' } }

function Block({ title, text, zh, toggle }: { title: string; text: string | null; zh?: string | null; toggle?: boolean }) {
  const [lang, setLang] = useState<'zh' | 'en'>(readLang)
  const pick = (v: 'zh' | 'en') => { setLang(v); try { localStorage.setItem(LANG_KEY, v) } catch { /* private mode: the choice is just not remembered */ } }
  const showZh = toggle && lang === 'zh' && !!zh
  return (
    <div className={stack('xs')}>
      <div className={row('sm', { align: 'center' })}>
        <span className="text-xs font-medium">{title}</span>
        {toggle && (
          <ToggleGroup variant="outline" size="sm" value={[showZh ? 'zh' : 'en']} onValueChange={v => v[0] && pick(v[0] as 'zh' | 'en')} aria-label="提示词语言" className="ml-auto">
            <ToggleGroupItem value="zh" disabled={!zh} title={zh ? '中文对照（供阅读，发出去的是英文）' : '这张是在中文对照上线前生成的，没有中文版'}>中文</ToggleGroupItem>
            <ToggleGroupItem value="en" title="实际发出的英文原文">English</ToggleGroupItem>
          </ToggleGroup>
        )}
      </div>
      {text
        ? <>
            {showZh && <Muted size="sm">中文对照，仅供阅读；模型收到的是英文原文。</Muted>}
            <PromptText text={showZh ? zh! : text} />
          </>
        : <Muted>没有记录（这张图是在记录功能上线前生成的）</Muted>}
    </div>
  )
}

export function OriginButton({ origin, title }: { origin?: Origin; title: string }) {
  const [open, setOpen] = useState(false)
  const { pid = '' } = useParams({ strict: false }) as { pid?: string }
  if (!origin) return null
  const same = origin.sent_prompt != null && origin.verbatim
  return (
    <>
      <Button size="icon-sm" variant="ghost" aria-label={`来历 ${title}`} title="提示词与输入图片、耗时" onClick={() => setOpen(true)}><InfoIcon /></Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="flex max-h-[90vh] flex-col sm:max-w-3xl">
          <DialogHeader><DialogTitle>{title} · 提示词与输入</DialogTitle></DialogHeader>
          <div className={cn(stack('md'), 'min-h-0 flex-1 overflow-y-auto')} data-testid="origin">
            <div className={row('sm', { align: 'center', wrap: true })}>
              <Badge variant="outline">{origin.engine ? ENGINE_LABEL[origin.engine as keyof typeof ENGINE_LABEL] ?? origin.engine : '未知引擎'}</Badge>
              <Badge variant="outline">耗时 {origin.elapsed_s != null ? `${Math.round(origin.elapsed_s)} 秒` : '未记录'}</Badge>
              {origin.look && Object.entries(origin.look).map(([k, v]) => (
                <Badge key={k} variant={origin.look_locked.includes(k) ? 'secondary' : 'outline'}>{origin.look_locked.includes(k) ? '🔒' : '🎲'} {v}</Badge>
              ))}
              {origin.images > 1 && <Badge variant="outline">这次调用出了 {origin.images} 张</Badge>}
              {origin.sent_prompt != null && (same
                ? <Badge variant="secondary">实收 = 我们发的（原样转交）</Badge>
                : <Badge variant="secondary" className="bg-warn/20 text-warn">实收被 Codex 改写过</Badge>)}
            </div>
            {origin.generation_id != null && <Inputs pid={pid} base={origin.inputs_of ?? 'generations'} gid={origin.generation_id} names={origin.inputs ?? []} />}
            <Block title="我们编的提示词" text={origin.prompt} zh={origin.prompt_zh} toggle />
            {!same && <Block title="生图工具实际收到的" text={origin.sent_prompt} />}
          </div>
        </DialogContent>
      </Dialog>
    </>
  )
}
