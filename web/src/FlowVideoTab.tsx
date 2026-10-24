import { CheckIcon, ClipboardCopyIcon, DownloadIcon, FilmIcon, ImageIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Field, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { toast } from '@/components/ui/toast'
import { useFlow, useSpecMutations } from './queries'
import { Muted, Page, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** Copy text to the clipboard; falls back to a hidden textarea when the async API is unavailable (plain http, old browsers). */
async function copyText(text: string) {
  try {
    await navigator.clipboard.writeText(text)
    return
  } catch { /* fall through */ }
  const t = document.createElement('textarea')
  t.value = text
  t.style.position = 'fixed'
  t.style.opacity = '0'
  document.body.appendChild(t)
  t.select()
  const ok = document.execCommand('copy')
  t.remove()
  if (!ok) throw new Error('剪贴板不可用')
}

/** Copy a PNG to the clipboard so it can be pasted straight into Flow. */
async function copyImage(url: string) {
  const blob = await (await fetch(url)).blob()
  if (!navigator.clipboard || typeof ClipboardItem === 'undefined') throw new Error('浏览器不支持复制图片')
  await navigator.clipboard.write([new ClipboardItem({ 'image/png': blob.type === 'image/png' ? blob : new Blob([blob], { type: 'image/png' }) })])
}

function useFlash() {
  const [on, setOn] = useState(false)
  return [on, () => { setOn(true); setTimeout(() => setOn(false), 1500) }] as const
}

/** Flow route (§35): paste the prompt and first-frame image into Google Flow, download the video, import it here as the motion reference. */
export function FlowVideoTab({ pid, sid }: { pid: string; sid: number }) {
  const { data: flow, error } = useFlow(pid, sid)
  const m = useSpecMutations(pid, sid)
  const [path, setPath] = useState('')
  const [bust, setBust] = useState(() => String(Date.now()))
  const [promptCopied, flashPrompt] = useFlash()
  const [imageCopied, flashImage] = useFlash()
  const [imageFailed, setImageFailed] = useState(false)

  const fail = (e: unknown) => toast.add({ title: '复制失败', description: e instanceof Error ? e.message : String(e), type: 'error' })
  const doCopyPrompt = () => flow && copyText(flow.prompt).then(flashPrompt, fail)
  const doCopyImage = () => flow && copyImage(flow.ref_image).then(() => { setImageFailed(false); flashImage() }, e => { setImageFailed(true); fail(e) })
  const [sheetCopied, flashSheet] = useFlash()
  const doCopySheet = () => flow && copyImage(flow.sheet_image).then(flashSheet, fail)

  const doImport = (direct: boolean) => {
    const submitted = path
    m.importVideo.mutate({ path: submitted, direct }, {
      onSuccess: () => { setBust(String(Date.now())); setPath(p => (p === submitted ? '' : p)) },
    })
  }
  const busy = m.importVideo.isPending
  const bustUrl = (u: string) => `${u}${u.includes('?') ? '&' : '?'}v=${bust}`

  if (error) return <p className="text-sm text-fail">读取 Flow 提示词失败：{error instanceof Error ? error.message : String(error)}</p>
  if (!flow) return <Skeleton className="h-48 w-full max-w-3xl" />

  return (
    <Page width="medium" gap="lg" data-testid="flow-tab">
      <ol className="list-decimal pl-5 text-xs text-muted-foreground">
        <li>复制参考图和提示词，粘贴到 Google Flow（首帧用这张图）。</li>
        <li>生成后下载视频。</li>
        <li>把视频的本机路径粘到下面，点「导入视频」。</li>
        <li>回到「抽卡」，之后每次抽卡都会用这段视频的 8 帧当动作参考。</li>
      </ol>

      <div className={row('lg', { align: 'start', wrap: true })}>
        <div className={cn(stack('sm'), 'w-56')}>
          <img src={flow.ref_image} alt="Flow 首帧参考图" data-testid="flow-ref-image"
            className="w-full rounded-md border bg-card object-contain [image-rendering:pixelated]" />
          <div className={row('sm', { wrap: true })}>
            <Button size="sm" variant="secondary" onClick={doCopyImage} data-testid="flow-copy-image">
              {imageCopied ? <CheckIcon data-icon="inline-start" /> : <ImageIcon data-icon="inline-start" />}{imageCopied ? '已复制' : '复制参考图'}
            </Button>
            <Button size="sm" variant={imageFailed ? 'default' : 'ghost'} nativeButton={false} render={<a href={flow.ref_image} download={`flow_ref_spec${sid}.png`} />}>
              <DownloadIcon data-icon="inline-start" />下载
            </Button>
            <Button size="sm" variant="ghost" onClick={doCopySheet} data-testid="flow-copy-sheet" title="首帧裁得不对时，复制整张设定图">
              {sheetCopied ? <CheckIcon data-icon="inline-start" /> : <ImageIcon data-icon="inline-start" />}{sheetCopied ? '已复制' : '复制整张设定图'}
            </Button>
          </div>
        </div>

        <div className={cn(stack('sm'), 'min-w-[320px] flex-1')}>
          <Field>
            <FieldLabel htmlFor="flow-prompt">Flow 提示词</FieldLabel>
            <Textarea id="flow-prompt" readOnly value={flow.prompt} rows={10} className="font-mono text-xs"
              onFocus={e => e.currentTarget.select()} data-testid="flow-prompt" />
          </Field>
          <div>
            <Button size="sm" variant="secondary" onClick={doCopyPrompt} data-testid="flow-copy-prompt">
              {promptCopied ? <CheckIcon data-icon="inline-start" /> : <ClipboardCopyIcon data-icon="inline-start" />}{promptCopied ? '已复制' : '复制提示词'}
            </Button>
          </div>
        </div>
      </div>

      <div className={stack('sm')}>
        <div className={row('sm', { align: 'end', wrap: true })}>
          <Field className="w-[480px]">
            <FieldLabel htmlFor="video-path">本机视频路径</FieldLabel>
            <Input id="video-path" placeholder="D:\下载\xxx.mp4" value={path} onChange={e => setPath(e.target.value)}
              onKeyDown={e => { if (e.key === 'Enter' && path && !busy) doImport(false) }} />
          </Field>
          <Button variant="secondary" disabled={!path || busy} onClick={() => doImport(false)} data-testid="video-import">
            {busy ? <Spinner data-icon="inline-start" /> : <FilmIcon data-icon="inline-start" />}导入视频（用于抽卡参考）
          </Button>
          <Button variant="ghost" disabled={!path || busy} onClick={() => doImport(true)} data-testid="video-import-direct">
            导入并直接出候选
          </Button>
        </div>
        <Muted>不消耗额度。「直接出候选」把视频帧原样转成候选，不经过 Codex 重绘；效果取决于视频里的角色像不像设计稿。</Muted>
      </div>

      {(flow.video_ref || m.importVideo.data) && (
        <div className={stack('xs')} data-testid="video-ref">
          <span className="text-xs text-muted-foreground">
            已导入视频参考{m.importVideo.data ? `（周期 ${m.importVideo.data.period} 帧）` : ''}：抽卡现在会用这 8 帧当动作参考
          </span>
          <img src={bustUrl(m.importVideo.data?.video_ref ?? flow.video_ref!)} alt="视频 8 帧参考图"
            className="max-h-64 w-fit rounded-md border bg-card object-contain" />
        </div>
      )}
    </Page>
  )
}
