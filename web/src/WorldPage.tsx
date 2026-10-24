import { useEffect, useRef, useState } from 'react'
import { FileCodeIcon, FileLockIcon, FileTextIcon, Trash2Icon, UploadIcon } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { toast } from '@/components/ui/toast'
import { cn } from '@/lib/utils'
import { DocPreview, docKind, EDITABLE } from './DocPreview'
import { useWorld, useWorldMutations } from './queries'
import { Muted, row, stack } from '@/components/layout'

const ACCEPT = EDITABLE.map(e => '.' + e).join(',')

function toBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const r = new FileReader()
    r.onload = () => resolve(String(r.result).split(',')[1] ?? '')
    r.onerror = () => reject(r.error)
    r.readAsDataURL(file)
  })
}

const kb = (n: number) => (n >= 1048576 ? `${(n / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`)
const KIND_ICON = { html: FileCodeIcon, md: FileTextIcon, txt: FileTextIcon, other: FileLockIcon }
const KIND_LABEL = { html: 'HTML', md: 'Markdown', txt: '文本', other: '只读' }

/** Design level 2 (handbook §25): the world-building material. Only uploaded documents in editable formats (md / txt / html:
 *  roster changes are written back into them, §43; originals kept in the project, text extracted for the Agent) — each one
 *  previewed as itself: html as a page, md rendered, txt paged. */
export function WorldPage({ pid }: { pid: string }) {
  const { data } = useWorld(pid)
  const { addDoc, removeDoc } = useWorldMutations(pid)
  const input = useRef<HTMLInputElement>(null)
  const [active, setActive] = useState<string | null>(null)
  const [drag, setDrag] = useState(false)
  const docs = data?.docs ?? []
  useEffect(() => { if (data && !docs.some(d => d.name === active)) setActive(docs[0]?.name ?? null) }, [data]) // eslint-disable-line react-hooks/exhaustive-deps
  if (!data) return <Skeleton className="h-96 w-full" />

  async function upload(files: FileList | File[] | null) {
    let last: string | null = null
    for (const f of Array.from(files ?? [])) {
      if (docKind(f.name) === 'other') {
        toast.add({ title: `没有上传 ${f.name}`, description: '只接受可编辑的文档（Markdown、TXT、HTML）：资产设定集的改动会写回文档里。PDF、Word 请先转换。', type: 'error' })
        continue
      }
      try { await addDoc.mutateAsync({ name: f.name, data: await toBase64(f) }); last = f.name } catch { /* toast shown by the mutation */ }
    }
    if (last) setActive(last)
    if (input.current) input.current.value = ''
  }

  return (
    <div className={cn(stack('md'), 'min-h-0 flex-1')} onDragOver={e => { e.preventDefault(); setDrag(true) }} onDragLeave={() => setDrag(false)}
      onDrop={e => { e.preventDefault(); setDrag(false); void upload(e.dataTransfer.files) }}>
      <div className={row('md', { align: 'center' })}>
        <div className="flex-1">
          <h1 className="text-lg font-semibold">世界观文档</h1>
          <Muted>上传已有的世界观资料（Markdown、TXT、HTML，可拖进来）。原文件存在项目的 world/ 目录，提取出的文字交给 Agent；在资产设定集里追加或删除资产时，Agent 会改写这些文档，审核差异后才写入，可以回滚。</Muted>
        </div>
        <Button onClick={() => input.current?.click()} disabled={addDoc.isPending}>
          {addDoc.isPending ? <Spinner data-icon="inline-start" /> : <UploadIcon data-icon="inline-start" />}上传文档
        </Button>
        <input ref={input} type="file" multiple accept={ACCEPT} className="hidden" aria-label="上传世界观文档" onChange={e => { void upload(e.target.files) }} />
      </div>

      {docs.length === 0
        ? (
          <button type="button" onClick={() => input.current?.click()}
            className={cn('grid min-h-60 flex-1 place-items-center rounded-xl border-2 border-dashed text-sm text-muted-foreground hover:bg-accent/40', drag && 'border-primary bg-accent/40')}>
            <span className={stack('sm', 'center')}><UploadIcon className="size-6" />还没有文档，点这里或把文件拖进来</span>
          </button>
        )
        : (
          <div className={cn(row('md'), 'h-[calc(100svh-10rem)] min-h-[480px] rounded-xl', drag && 'ring-2 ring-primary')}>
            <ul className={cn(stack('xs'), 'w-64 shrink-0 overflow-y-auto')} data-testid="world-docs">
              {docs.map(d => {
                const k = docKind(d.name)
                const Icon = KIND_ICON[k]
                return (
                  <li key={d.name} data-testid="world-doc" data-active={d.name === active}
                    className={cn(row('sm', { align: 'center' }), 'group rounded-lg border p-2 text-sm', d.name === active ? 'border-primary bg-accent' : 'hover:bg-accent/50')}>
                    <button type="button" className={cn(row('sm', { align: 'center' }), 'min-w-0 flex-1 text-left')} onClick={() => setActive(d.name)}>
                      <Icon className="size-4 shrink-0 text-muted-foreground" />
                      <span className="flex min-w-0 flex-col">
                        <span className="truncate font-medium" title={d.name}>{d.name}</span>
                        <span className={cn(row('xs'), 'text-[11px] text-muted-foreground')}><Badge variant="outline">{KIND_LABEL[k]}</Badge>{kb(d.size)} · {d.chars} 字</span>
                      </span>
                    </button>
                    <Button size="icon" variant="ghost" aria-label={`删除 ${d.name}`} className="opacity-0 group-hover:opacity-100 focus-visible:opacity-100"
                      onClick={() => { if (window.confirm(`删除 ${d.name}？原文件会一起删除。`)) removeDoc.mutate(d.name, { onSuccess: () => toast.add({ title: '已删除', type: 'success' }) }) }}>
                      <Trash2Icon />
                    </Button>
                  </li>
                )
              })}
            </ul>
            {active && <DocPreview pid={pid} name={active} version={docs.find(d => d.name === active)?.mtime} />}
          </div>
        )}
    </div>
  )
}
