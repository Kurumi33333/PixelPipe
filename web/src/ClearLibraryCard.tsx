import { Trash2Icon } from 'lucide-react'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { api } from './api'
import { useProjectMutations } from './queries'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

/** Danger zone of the overview: delete all characters, drawings and approved assets (zipped first), optionally the roster too. */
export function ClearLibraryCard({ pid }: { pid: string }) {
  const { clearLibrary } = useProjectMutations(pid)
  const [open, setOpen] = useState(false)
  const [roster, setRoster] = useState(false)
  const { data: n } = useQuery({ queryKey: ['project', pid, 'library'], queryFn: () => api.libraryCounts(pid), enabled: open })
  const busy = (n?.busy ?? 0) > 0
  return (
    <Card className="max-w-3xl border-destructive/40">
      <CardHeader>
        <CardTitle>清空资产库</CardTitle>
        <CardDescription>删除所有角色、生成记录和已采用的资产，重新开始。世界观文档、项目配置、概念图和已导出到 Unity 的文件不受影响。删除前会先整体备份成 zip。</CardDescription>
      </CardHeader>
      <CardContent>
        <Button variant="destructive" onClick={() => { setRoster(false); setOpen(true) }}>
          <Trash2Icon data-icon="inline-start" />清空资产库…
        </Button>
      </CardContent>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>确认清空资产库？</DialogTitle>
            <DialogDescription>
              {n ? `将删除 ${n.characters} 个角色、${n.specs} 个格子、${n.candidates} 个候选、${n.assets} 个已采用资产、${n.sheets} 张设定图。` : '正在统计…'}
              设定集条目会保留，回到「未制作」。
            </DialogDescription>
          </DialogHeader>
          <label className={cn(row('sm', { align: 'start' }), 'text-sm')}>
            <Checkbox checked={roster} onCheckedChange={v => setRoster(v === true)} className="mt-0.5" />
            <span>同时清空资产设定集{n ? `（${n.roster} 条）和 ${n.roster_proposals} 个提案` : ''}<br />
              <span className="text-xs text-muted-foreground">设定集由世界观文档生成；清空后可让 Agent 重新分析。</span></span>
          </label>
          {busy && <p className="text-sm text-warn">还有生成任务在进行中，等它们结束再清空。</p>}
          <DialogFooter>
            <Button variant="outline" onClick={() => setOpen(false)}>取消</Button>
            <Button variant="destructive" disabled={!n || busy || clearLibrary.isPending}
              onClick={() => clearLibrary.mutate(roster, { onSuccess: () => setOpen(false) })}>
              {clearLibrary.isPending ? '备份并清空中…' : '备份并清空'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Card>
  )
}
