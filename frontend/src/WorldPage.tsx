import { FileTextIcon, UploadIcon } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { cn } from '@/lib/utils'
import { DocPreview, docKind } from './DocPreview'
import { useWorld } from './queries'
import { useWorldUpload, WORLD_ACCEPT } from './worldUpload'
import { Muted, row, stack } from '@/components/layout'
import { FilePicker } from '@/components/press'
import { useState } from 'react'

const kb = (n: number) => (n >= 1048576 ? `${(n / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`)
const KIND_LABEL = { html: 'HTML', md: 'Markdown', txt: '文本', other: '只读' }

/** Design level 2 (handbook §25, §346): the world-building material. The document list lives in the sidebar's file tree; this page
 *  is just the picked document, full size — html as a page, md rendered, txt paged. Roster changes are written back into the
 *  uploaded md / txt / html files (§43). */
export function WorldPage({ pid, doc }: { pid: string; doc?: string }) {
  const { data, isError, error, refetch, isFetching } = useWorld(pid)
  const { upload, pending } = useWorldUpload(pid)
  const [drag, setDrag] = useState(false)
  if (!data && isError) return <ErrorState className="h-full" error={error} onRetry={() => refetch()} retrying={isFetching} />
  if (!data) return <LoadingState className="h-full" label="正在读取世界设定…" />
  const docs = data.docs
  const shown = docs.find(d => d.name === doc) ?? docs[0]
  const uploadControl = (
    <FilePicker accept={WORLD_ACCEPT} multiple onFiles={files => { void upload(files) }}>
      {open => (
        <Button size={shown ? 'sm' : 'default'} variant={shown ? 'outline' : 'default'} onClick={open} disabled={pending}>
          {pending ? <Spinner data-icon="inline-start" /> : <UploadIcon data-icon="inline-start" />}上传文档
        </Button>
      )}
    </FilePicker>
  )

  return (
    <div className={cn(stack('sm'), 'h-full min-h-0')} onDragOver={e => { e.preventDefault(); setDrag(true) }} onDragLeave={() => setDrag(false)}
      onDrop={e => { e.preventDefault(); setDrag(false); void upload(e.dataTransfer.files) }}>
      {!shown
        ? <EmptyState title={drag ? '松开以上传文档' : '暂无世界观文档'} hint="支持拖入 Markdown、TXT 或 HTML。"
            icon={<FileTextIcon className="size-8 text-muted-foreground" />} action={uploadControl}
            className={cn(drag && 'rounded-xl bg-accent/40 ring-2 ring-primary ring-inset')} />
        : (
          <>
            <div className={row('md', { align: 'center' })}>
              <div className={cn(row('sm', { align: 'center' }), 'min-w-0 flex-1')}>
                <h1 className="truncate text-base font-semibold" title={shown.name}>{shown.name}</h1>
                <Badge variant="outline">{KIND_LABEL[docKind(shown.name)]}</Badge>
                <Muted size="sm">{kb(shown.size)} · {shown.chars} 字</Muted>
              </div>
              {uploadControl}
            </div>
            <div className={cn(row('md'), 'min-h-0 flex-1 rounded-xl', drag && 'ring-2 ring-primary')}>
              <DocPreview pid={pid} name={shown.name} version={shown.mtime} />
            </div>
          </>
        )}
    </div>
  )
}
