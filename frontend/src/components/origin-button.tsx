// "来历": where a picture came from. The prompt we compiled, what the image tool really received (the Codex session log) and how long it took.
import { InfoIcon } from 'lucide-react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { ENGINE_LABEL, type Origin } from '@/api'
import { Muted, row, stack } from '@/components/layout'

function Block({ title, text }: { title: string; text: string | null }) {
  return (
    <div className={stack('xs')}>
      <span className="text-xs font-medium">{title}</span>
      {text
        ? <pre className="max-h-56 overflow-auto whitespace-pre-wrap break-words rounded-md bg-muted/50 p-2 text-xs">{text}</pre>
        : <Muted>没有记录（这张图是在记录功能上线前生成的）</Muted>}
    </div>
  )
}

export function OriginButton({ origin, title }: { origin?: Origin; title: string }) {
  const [open, setOpen] = useState(false)
  if (!origin) return null
  const same = origin.sent_prompt != null && origin.verbatim
  return (
    <>
      <Button size="icon-sm" variant="ghost" aria-label={`来历 ${title}`} title="来历：提示词、耗时" onClick={() => setOpen(true)}><InfoIcon /></Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="max-w-3xl sm:max-w-3xl">
          <DialogHeader><DialogTitle>{title} · 来历</DialogTitle></DialogHeader>
          <div className={stack('md')} data-testid="origin">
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
            <Block title="我们编的提示词" text={origin.prompt} />
            {!same && <Block title="生图工具实际收到的" text={origin.sent_prompt} />}
          </div>
        </DialogContent>
      </Dialog>
    </>
  )
}
