// Preview of an uploaded world document: pdf → real pages (pdf.js), html → sandboxed page, md → rendered, txt → paged text.
import { ChevronLeftIcon, ChevronRightIcon } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { api } from './api'

export const docKind = (name: string): 'pdf' | 'html' | 'md' | 'txt' => {
  const ext = name.toLowerCase().split('.').pop() ?? ''
  return ext === 'pdf' ? 'pdf' : ext === 'html' || ext === 'htm' ? 'html' : ext === 'md' || ext === 'markdown' ? 'md' : 'txt'
}

/** Page turner shared by pdf and text: arrows, ← → keys, a page counter, and a slide so a turn is visible. */
function Pager({ page, total, onPage, children }: { page: number; total: number; onPage: (p: number) => void; children: React.ReactNode }) {
  const dir = useRef(1)
  const go = (p: number) => { if (p >= 0 && p < total) { dir.current = p > page ? 1 : -1; onPage(p) } }
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-2 outline-none" tabIndex={0}
      onKeyDown={e => { if (e.key === 'ArrowRight' || e.key === 'PageDown') go(page + 1); if (e.key === 'ArrowLeft' || e.key === 'PageUp') go(page - 1) }}>
      <div className="relative min-h-0 flex-1 overflow-y-auto rounded-lg bg-stage/60 p-3">
        <AnimatePresence mode="wait" initial={false}>
          <motion.div key={page} initial={{ opacity: 0, x: 28 * dir.current }} animate={{ opacity: 1, x: 0 }} exit={{ opacity: 0, x: -28 * dir.current }}
            transition={{ duration: 0.14 }} className="mx-auto w-full max-w-3xl">
            {children}
          </motion.div>
        </AnimatePresence>
      </div>
      <div className="flex items-center justify-center gap-3 text-sm">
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

function PdfPreview({ url }: { url: string }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const doc = useRef<import('pdfjs-dist').PDFDocumentProxy | null>(null)
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(0)
  const [err, setErr] = useState<string | null>(null)

  useEffect(() => {
    let live = true
    let task: import("pdfjs-dist").PDFDocumentLoadingTask | null = null
    setTotal(0); setPage(0); setErr(null)
    ;(async () => {
      const pdfjs = await import('pdfjs-dist')
      pdfjs.GlobalWorkerOptions.workerSrc = (await import('pdfjs-dist/build/pdf.worker.min.mjs?url')).default
      task = pdfjs.getDocument({ url }); const d = await task.promise
      if (!live) return
      doc.current = d
      setTotal(d.numPages)
    })().catch(e => { if (live) setErr(String(e?.message ?? e)) })
    return () => { live = false; void task?.destroy(); doc.current = null }
  }, [url])

  useEffect(() => {
    const d = doc.current
    if (!d || !total || !canvas.current) return
    let task: { cancel: () => void } | null = null
    let live = true
    d.getPage(page + 1).then(p => {
      if (!live || !canvas.current) return
      const scale = Math.min(1.6, 900 / p.getViewport({ scale: 1 }).width) * (window.devicePixelRatio || 1)
      const vp = p.getViewport({ scale })
      const c = canvas.current
      c.width = vp.width; c.height = vp.height
      const t = p.render({ canvasContext: c.getContext('2d')!, viewport: vp, canvas: c })
      task = t
      return t.promise
    }).catch(() => { /* a cancelled render when turning pages quickly */ })
    return () => { live = false; task?.cancel() }
  }, [page, total])

  if (err) return <p className="text-sm text-fail">PDF 预览失败：{err}</p>
  if (!total) return <Skeleton className="h-full w-full" />
  return (
    <Pager page={page} total={total} onPage={setPage}>
      <canvas ref={canvas} className="w-full rounded-md bg-white shadow-lg" data-testid="doc-pdf" />
    </Pager>
  )
}

/** Documents may use localStorage etc., so they run with their own origin: the same server addressed as 127.0.0.1 instead of localhost. */
const isolated = (url: string) => (location.hostname === 'localhost' ? `${location.protocol}//127.0.0.1${location.port ? ':' + location.port : ''}${url}` : url)

export function DocPreview({ pid, name }: { pid: string; name: string }) {
  const url = api.worldDocFile(pid, name)
  const kind = docKind(name)
  return (
    <div className="flex min-h-0 flex-1 flex-col" data-testid="doc-preview" data-kind={kind}>
      {kind === 'html' && <iframe key={url} src={isolated(url)} title={name} sandbox="allow-scripts allow-same-origin" className="min-h-0 flex-1 rounded-lg border bg-white" />}
      {kind === 'pdf' && <PdfPreview key={url} url={url} />}
      {kind === 'md' && <MarkdownPreview key={url} url={url} />}
      {kind === 'txt' && <TextPreview key={url} url={url} />}
    </div>
  )
}
