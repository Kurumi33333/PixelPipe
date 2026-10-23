import { useEffect, useState } from 'react'
import { SaveIcon } from 'lucide-react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { useWorld, useWorldMutations } from './queries'

/** Design level 2 (handbook §25): the world-building document. Saved as the project's WORLD.md and given to the
 *  Agent whenever it splits the roster or drafts a character design, so every asset fits the same world. */
export function WorldPage({ pid }: { pid: string }) {
  const { data } = useWorld(pid)
  const save = useWorldMutations(pid)
  const [text, setText] = useState('')
  const saved = data?.text ?? ''
  useEffect(() => { if (data) setText(data.text) }, [data])
  if (!data) return <Skeleton className="h-96 w-full" />
  const dirty = text !== saved
  return (
    <Card className="min-h-0 flex-1">
      <CardHeader>
        <CardTitle>世界观</CardTitle>
        <CardDescription>世界背景、地区、种族、色彩方向、禁忌。Agent 拆设定集、补全角色设计时都会读它（只取前 6000 字）。</CardDescription>
        <CardAction className="flex items-center gap-2">
          {dirty && <Badge variant="outline" className="text-warn">未保存</Badge>}
          <Button onClick={() => save.mutate(text)} disabled={!dirty || save.isPending}>
            {save.isPending ? <Spinner data-icon="inline-start" /> : <SaveIcon data-icon="inline-start" />}保存
          </Button>
        </CardAction>
      </CardHeader>
      <CardContent className="flex min-h-0 flex-1 flex-col gap-2">
        <Textarea aria-label="世界观" value={text} onChange={e => setText(e.target.value)} className="min-h-80 flex-1 font-mono text-sm"
          placeholder={'# 世界名\n\n背景：……\n地区：……\n色彩方向：……\n禁忌：……'} />
        <p className="text-xs text-muted-foreground">{text.length} 字 · 保存到项目目录的 WORLD.md，可以随项目一起进版本管理。</p>
      </CardContent>
    </Card>
  )
}
