// Preview of an uploaded world document: html → sandboxed page, md → rendered, txt → paged text (only editable formats are taken, §43).
import { ChevronLeftIcon, ChevronRightIcon } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { api } from './api'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** The formats a world document may have: roster changes are written back into it, so it must be editable text. */
export const EDITABLE = ['md', 'markdown', 'txt', 'html', 'htm']

/** 'other' is a file kept from before uploads were limited to editable formats (a pdf, say): read-only, not previewed. */
export const docKind = (name: string): 'html' | 'md' | 'txt' | 'other' => {
  const ext = name.toLowerCase().split('.').pop() ?? ''
  return ext === 'html' || ext === 'htm' ? 'html' : ext === 'md' || ext === 'markdown' ? 'md' : ext === 'txt' ? 'txt' : 'other'
}

/** Page turner for text: arrows, ← → keys, a page counter, and a slide so a turn is visible. */
function Pager({ page, total, onPage, children }: { page: number; total: number; onPage: (p: number) => void; children: React.ReactNode }) {
  const dir = useRef(1)
  const go = (p: number) => { if (p >= 0 && p < total) { dir.current = p > page ? 1 : -1; onPage(p) } }
  return (
    <div className={cn(stack('sm'), 'min-h-0 flex-1 outline-none')} tabIndex={0}
      onKeyDown={e => { if (e.key === 'ArrowRight' || e.key === 'PageDown') go(page + 1); if (e.key === 'ArrowLeft' || e.key === 'PageUp') go(page - 1) }}>
      <div className="relative min-h-0 flex-1 overflow-y-auto rounded-lg bg-stage/60 p-3">
        <AnimatePresence mode="wait" initial={false}>
          <motion.div key={page} initial={{ opacity: 0, x: 28 * dir.current }} animate={{ opacity: 1, x: 0 }} exit={{ opacity: 0, x: -28 * dir.current }}
            transition={{ duration: 0.14 }} className="mx-auto w-full max-w-3xl">
            {children}
          </motion.div>
        </AnimatePresence>
      </div>
      <div className={cn(row('md', { align: 'center' }), 'justify-center text-sm')}>
        <Button size="icon" variant="outline" aria-label="上一页" onClick={() => go(page - 1)} disabled={page <= 0}><ChevronLeftIcon /></Button>
        <span className="tabular-nums text-muted-foreground" data-testid="doc-page">第 {page + 1} / {total} 页</span>
        <Button size="icon" variant="outline" aria-label="下一页" onClick={() => go(page + 1)} disabled={page >= total - 1}><ChevronRightIcon /></Button>
      </div>
    </div>
  )
}

function useText(url: string) {
  const [text, setText] = useState<string | null>(null)
  useEffect(() => {
    let live = true
    setText(null)
    fetch(url).then(r => r.text()).then(t => { if (live) setText(t) }, () => { if (live) setText('读取失败') })
    return () => { live = false }
  }, [url])
  return text
}

/** Cut text into pages of about `size` characters, on paragraph (then line) boundaries. */
export function paginate(text: string, size = 1500): string[] {
  const pages: string[] = []
  let cur = ''
  for (const para of text.replace(/\r\n/g, '\n').split(/\n{2,}/)) {
    const chunks = para.length > size ? para.match(new RegExp(`[\\s\\S]{1,${size}}`, 'g')) ?? [para] : [para]
    for (const c of chunks) {
      if (cur && cur.length + c.length > size) { pages.push(cur); cur = '' }
      cur += (cur ? '\n\n' : '') + c
    }
  }
  if (cur.trim()) pages.push(cur)
  return pages.length ? pages : ['（空文档）']
}

function TextPreview({ url }: { url: string }) {
  const text = useText(url)
  const [page, setPage] = useState(0)
  useEffect(() => setPage(0), [url])
  if (text === null) return <Skeleton className="h-full w-full" />
  const pages = paginate(text)
  return (
    <Pager page={Math.min(page, pages.length - 1)} total={pages.length} onPage={setPage}>
      <article className="min-h-[60vh] whitespace-pre-wrap rounded-md bg-card p-8 text-sm leading-7 shadow-lg">{pages[Math.min(page, pages.length - 1)]}</article>
    </Pager>
  )
}

function MarkdownPreview({ url }: { url: string }) {
  const text = useText(url)
  if (text === null) return <Skeleton className="h-full w-full" />
  return (
    <div className="min-h-0 flex-1 overflow-y-auto rounded-lg bg-stage/60 p-3">
      <article className="md-body mx-auto max-w-3xl rounded-md bg-card p-8 shadow-lg" data-testid="doc-md">
        <ReactMarkdown remarkPlugins={[remarkGfm]}>{text}</ReactMarkdown>
      </article>
    </div>
  )
}

/** Documents may use localStorage etc., so they run with their own origin: the same server addressed as 127.0.0.1 instead of localhost. */
export const isolated = (url: string) => (location.hostname === 'localhost' ? `${location.protocol}//127.0.0.1${location.port ? ':' + location.port : ''}${url}` : url)

/** `version` (the file's mtime) is part of the url, so a document rewritten by an approved roster change is fetched again. */
export function DocPreview({ pid, name, version }: { pid: string; name: string; version?: number }) {
  const url = api.worldDocFile(pid, name) + (version ? `?v=${version}` : '')
  const kind = docKind(name)
  return (
    <div className="flex min-h-0 flex-1 flex-col" data-testid="doc-preview" data-kind={kind}>
      {kind === 'html' && <iframe key={url} src={isolated(url)} title={name} sandbox="allow-scripts allow-same-origin" className="min-h-0 flex-1 rounded-lg border bg-white" />}
      {kind === 'other' && (
        <p className="m-auto max-w-sm text-center text-sm text-muted-foreground">这个文件不是可编辑的格式，资产设定集的改动写不回去。请转成 Markdown、TXT 或 HTML 后重新上传，再删掉它。</p>
      )}
      {kind === 'md' && <MarkdownPreview key={url} url={url} />}
      {kind === 'txt' && <TextPreview key={url} url={url} />}
    </div>
  )
}
