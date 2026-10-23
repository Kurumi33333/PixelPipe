import { useEffect, useRef, useState } from 'react'
import { FileTextIcon, SaveIcon, Trash2Icon, UploadIcon } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { toast } from '@/components/ui/toast'
import { useWorld, useWorldMutations } from './queries'

const ACCEPT = '.pdf,.txt,.md,.markdown,.html,.htm'

function toBase64(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const r = new FileReader()
    r.onload = () => resolve(String(r.result).split(',')[1] ?? '')
    r.onerror = () => reject(r.error)
    r.readAsDataURL(file)
  })
}

const kb = (n: number) => (n >= 1048576 ? `${(n / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`)

/** Design level 2 (handbook §25): the world-building material. Written notes (WORLD.md) plus uploaded documents
 *  (pdf / txt / md / html; originals kept in the project, text extracted). All of it is given to the Agent whenever it
 *  splits the roster or drafts a character design, so every asset fits the same world. */
export function WorldPage({ pid }: { pid: string }) {
  const { data } = useWorld(pid)
  const { save, addDoc, removeDoc } = useWorldMutations(pid)
  const [text, setText] = useState('')
  const input = useRef<HTMLInputElement>(null)
  const saved = data?.text ?? ''
  useEffect(() => { if (data) setText(data.text) }, [data?.text]) // eslint-disable-line react-hooks/exhaustive-deps
  if (!data) return <Skeleton className="h-96 w-full" />
  const dirty = text !== saved

  async function upload(files: FileList | null) {
    for (const f of Array.from(files ?? [])) {
      try { await addDoc.mutateAsync({ name: f.name, data: await toBase64(f) }) } catch { /* toast shown by the mutation */ }
    }
    if (input.current) input.current.value = ''
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
      <Card>
        <CardHeader>
          <CardTitle>世界观文档</CardTitle>
          <CardDescription>上传已有的世界观资料，支持 PDF、TXT、Markdown、HTML。原文件保存在项目的 world/ 目录，提取出的文字交给 Agent。</CardDescription>
          <CardAction>
            <Button variant="outline" onClick={() => input.current?.click()} disabled={addDoc.isPending}>
              {addDoc.isPending ? <Spinner data-icon="inline-start" /> : <UploadIcon data-icon="inline-start" />}上传文档
            </Button>
            <input ref={input} type="file" multiple accept={ACCEPT} className="hidden" aria-label="上传世界观文档"
              onChange={e => { void upload(e.target.files) }} />
          </CardAction>
        </CardHeader>
        <CardContent>
          {data.docs.length === 0
            ? <p className="text-sm text-muted-foreground">还没有上传文档。也可以直接在下面写。</p>
            : (
              <ul className="flex flex-col gap-1.5" data-testid="world-docs">
                {data.docs.map(d => (
                  <li key={d.name} className="flex items-center gap-2 rounded-md border px-2.5 py-1.5 text-sm" data-testid="world-doc">
                    <FileTextIcon className="size-4 text-muted-foreground" />
                    <span className="flex-1 truncate" title={d.name}>{d.name}</span>
                    <Badge variant="outline">{kb(d.size)}</Badge>
                    <Badge variant="secondary">{d.chars} 字</Badge>
                    <Button size="icon" variant="ghost" aria-label={`删除 ${d.name}`}
                      onClick={() => { if (window.confirm(`删除 ${d.name}？原文件会一起删除。`)) removeDoc.mutate(d.name, { onSuccess: () => toast.add({ title: '已删除', type: 'success' }) }) }}>
                      <Trash2Icon />
                    </Button>
                  </li>
                ))}
              </ul>
            )}
        </CardContent>
      </Card>

      <Card className="min-h-0 flex-1">
        <CardHeader>
          <CardTitle>世界观笔记</CardTitle>
          <CardDescription>世界背景、地区、种族、色彩方向、禁忌。和上传的文档一起作为上下文（合计取前 12000 字）。</CardDescription>
          <CardAction className="flex items-center gap-2">
            {dirty && <Badge variant="outline" className="text-warn">未保存</Badge>}
            <Button onClick={() => save.mutate(text)} disabled={!dirty || save.isPending}>
              {save.isPending ? <Spinner data-icon="inline-start" /> : <SaveIcon data-icon="inline-start" />}保存
            </Button>
          </CardAction>
        </CardHeader>
        <CardContent className="flex min-h-0 flex-1 flex-col gap-2">
          <Textarea aria-label="世界观" value={text} onChange={e => setText(e.target.value)} className="min-h-60 flex-1 font-mono text-sm"
            placeholder={'# 世界名\n\n背景：……\n地区：……\n色彩方向：……\n禁忌：……'} />
          <p className="text-xs text-muted-foreground">{text.length} 字 · 保存到项目目录的 WORLD.md，可以随项目一起进版本管理。</p>
        </CardContent>
      </Card>
    </div>
  )
}
