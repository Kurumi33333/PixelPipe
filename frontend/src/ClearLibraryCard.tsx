import { Loader2Icon, RotateCwIcon, Trash2Icon } from 'lucide-react'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { api } from './api'
import { errorText, useProjectMutations } from './queries'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

/** The "clear library" action: one button for the page header, with its confirmation dialog. Old backups live in the recycle bin page. */
export function ClearLibraryCard({ pid }: { pid: string }) {
  const { clearLibrary } = useProjectMutations(pid)
  const [open, setOpen] = useState(false)
  const [roster, setRoster] = useState(false)
  const counts = useQuery({ queryKey: ['project', pid, 'library'], queryFn: () => api.libraryCounts(pid), enabled: open })
  const { data: n, isError: countsFailed, refetch } = counts
  const busy = (n?.busy ?? 0) > 0
  const pending = clearLibrary.isPending

  function showClear() {
    clearLibrary.reset()
    setRoster(false)
    setOpen(true)
  }

  function closeDialog(next: boolean) {
    if (!pending) setOpen(next)
  }

  return (
    <>
      <Button size="sm" variant="outline" className="border-destructive/40 text-destructive hover:text-destructive" onClick={showClear}>
        <Trash2Icon data-icon="inline-start" />清空资产库
      </Button>
      <Dialog open={open} onOpenChange={closeDialog}>
        <DialogContent showCloseButton={!pending}>
          <DialogHeader>
            <DialogTitle>备份并清空资产库？</DialogTitle>
            <DialogDescription>会先备份，再清除角色、生成记录和已采用素材。清理失败会自动还原。</DialogDescription>
          </DialogHeader>
          <>
            <p className="text-sm text-muted-foreground">
              世界观正文、项目设置、概念图、指南、Unity 导出文件和角色身高配置会保留。清理成功后可用备份恢复。
            </p>
            <div className="grid gap-3">
              {countsFailed
                ? <div className={cn(row('sm', { align: 'center', wrap: true }), 'text-sm')} role="alert">
                    <span>没能读取资产数量：{errorText(counts.error)}</span>
                    <Button variant="outline" size="xs" disabled={pending} onClick={() => void refetch()}>
                      <RotateCwIcon data-icon="inline-start" />重试
                    </Button>
                  </div>
                : n
                ? <p className="text-sm">将清除 {n.characters} 个角色、{n.specs} 个格子、{n.candidates} 个候选、{n.assets} 个已采用资产和 {n.sheets} 张设定图。{roster ? ` 另清空 ${n.roster} 条设定和 ${n.roster_proposals} 个提案。` : ' 设定集条目保留，回到「未制作」。'}</p>
                : <div className={cn(row('sm', { align: 'center' }), 'text-sm text-muted-foreground')} role="status">
                    <Loader2Icon className="size-4 animate-spin" />正在统计资产数量…
                  </div>}
            </div>
            <label className={cn(row('sm', { align: 'start' }), 'text-sm')}>
              <Checkbox checked={roster} disabled={pending} onCheckedChange={v => setRoster(v === true)} className="mt-0.5" />
              <span>同时清空资产设定集{n ? `（${n.roster} 条）和 ${n.roster_proposals} 个提案` : ''}<br />
                <span className="text-xs text-muted-foreground">文档里的自动生成资产档案会同步清空，其他正文保留。</span></span>
            </label>
            {busy && <p className="text-sm text-warn" role="status">还有生成任务在进行中，等它们结束再清空。</p>}
            {pending && <p className={cn(row('sm', { align: 'center' }), 'text-sm text-muted-foreground')} role="status"><Loader2Icon className="size-4 animate-spin" />正在备份并清理，请勿重复提交。</p>}
            {clearLibrary.isError && <p className="text-sm text-destructive" role="alert">{errorText(clearLibrary.error)}</p>}
          </>
          <DialogFooter>
            <Button variant="outline" disabled={pending} onClick={() => closeDialog(false)}>取消</Button>
            <Button variant="destructive" disabled={!n || countsFailed || busy || pending}
              onClick={() => clearLibrary.mutate(roster, { onSuccess: () => setOpen(false) })}>
              {clearLibrary.isPending ? '备份并清空中…' : '备份并清空'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
