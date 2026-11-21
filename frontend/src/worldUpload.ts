// Uploading world documents, shared by the sidebar's file tree and the page's drop zone (handbook §346).
import { useNavigate } from '@tanstack/react-router'
import { notify } from '@/lib/notify'
import { docKind, EDITABLE } from './DocPreview'
import { useWorldMutations } from './queries'

export const WORLD_ACCEPT = EDITABLE.map(e => '.' + e).join(',')

function toBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const r = new FileReader()
    r.onload = () => resolve(String(r.result).split(',')[1] ?? '')
    r.onerror = () => reject(r.error)
    r.readAsDataURL(file)
  })
}

export function useWorldUpload(pid: string) {
  const { addDoc } = useWorldMutations(pid)
  const navigate = useNavigate()
  async function upload(files: FileList | File[] | null) {
    let last: string | null = null
    for (const f of Array.from(files ?? [])) {
      if (docKind(f.name) === 'other') {
        notify.fail(`没有上传 ${f.name}`, '只接受可编辑的文档（Markdown、TXT、HTML）：资产设定集的改动会写回文档里。PDF、Word 请先转换。')
        continue
      }
      try { await addDoc.mutateAsync({ name: f.name, data: await toBase64(f) }); last = f.name } catch { /* toast shown by the mutation */ }
    }
    if (last) navigate({ to: '/p/$pid/world', params: { pid }, search: { doc: last } })
  }
  return { upload, pending: addDoc.isPending }
}
