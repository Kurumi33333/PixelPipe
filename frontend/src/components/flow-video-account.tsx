import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Muted, stack } from '@/components/layout'
import { api, type FlowVideoAccount } from '@/api'
import { qk } from '@/queries'

export function FlowVideoAccountDialog({ settings, onClose }: { settings: FlowVideoAccount; onClose: () => void }) {
  const qc = useQueryClient()
  const [restorePrimary, setRestorePrimary] = useState(false)
  const save = useMutation({
    mutationFn: api.saveFlowVideoAccount,
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: qk.status })
      onClose()
    },
  })
  const login = useMutation({
    mutationFn: api.openFlowVideoLogin,
    onMutate: () => save.reset(),
    onSuccess: () => setRestorePrimary(false),
  })
  return (
    <Dialog open disablePointerDismissal onOpenChange={(open, details) => { if (!open) details.cancel() }}>
      <DialogContent showCloseButton={false} className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>Flow 视频账号</DialogTitle>
          <DialogDescription>在 Flow 的头像菜单登录或切换 Google 账号。打开要用于生成的项目，然后关闭切换账号标签页。</DialogDescription>
        </DialogHeader>
        <div className={stack('sm')}>
          <Muted>{settings.active === 'browser' ? '新视频使用上次在 Flow 里选中的账号和项目。' : '新视频使用原账号。'}</Muted>
          <Button variant="outline" className="self-start" disabled={login.isPending || save.isPending} onClick={() => login.mutate()}>打开 Flow 切换账号</Button>
          {settings.active === 'browser' && (
            <Button variant={restorePrimary ? 'secondary' : 'ghost'} className="self-start" aria-pressed={restorePrimary}
              disabled={login.isPending || save.isPending} onClick={() => { save.reset(); setRestorePrimary(current => !current) }}>恢复原账号</Button>
          )}
          {restorePrimary && <Muted role="status">保存后，新视频会恢复使用原账号。</Muted>}
          {!restorePrimary && login.isSuccess && <Muted role="status">选好项目并关闭标签页后，点「保存」。</Muted>}
          {(save.error || login.error) && <p role="alert" className="text-sm text-destructive">{(save.error ?? login.error)?.message}</p>}
        </div>
        <DialogFooter>
          <Button variant="outline" disabled={save.isPending} onClick={onClose}>放弃</Button>
          <Button disabled={(!restorePrimary && !login.isSuccess) || login.isPending || save.isPending}
            onClick={() => save.mutate(restorePrimary ? 'primary' : 'browser')}>保存</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
