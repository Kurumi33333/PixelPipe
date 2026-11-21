// "加个角色": a name and a few words; the agent polishes it into a full entry and writes it back into the world documents.
// The result opens as a change proposal to adopt or skip (handbook §345).
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { Spinner } from '@/components/ui/spinner'
import { stack } from '@/components/layout'

export function AddCharacterDialog({ open, busy, onClose, onSubmit }: {
  open: boolean; busy: boolean; onClose: () => void; onSubmit: (request: string) => Promise<unknown>
}) {
  const [name, setName] = useState('')
  const [brief, setBrief] = useState('')
  const ready = name.trim() && brief.trim()
  const submit = async () => {
    const request = ['只新增一个人物资产，类别固定为 character，角色名称必须保留。请润色设定并写回世界观文档。', `角色名称：${name.trim()}`, `简要设定：${brief.trim()}`].join('\n')
    await onSubmit(request)
    setName(''); setBrief('')
  }
  return (
    <Dialog open={open} onOpenChange={o => { if (!o && !busy) onClose() }}>
      <DialogContent className="max-w-md sm:max-w-md">
        <DialogHeader>
          <DialogTitle>加个角色</DialogTitle>
          <DialogDescription>写名字和几句设定，Codex 会润色成完整条目并写进世界观文档，随后给你一份方案，采用后才生效。</DialogDescription>
        </DialogHeader>
        <div className={stack('sm')}>
          <Input autoFocus value={name} onChange={e => setName(e.target.value)} placeholder="角色名称" aria-label="角色名称" />
          <Textarea value={brief} onChange={e => setBrief(e.target.value)} rows={4} placeholder="简要设定，如：守护边境的年轻骑士，沉默寡言" aria-label="简要设定" />
        </div>
        <DialogFooter>
          <Button variant="outline" disabled={busy} onClick={onClose}>取消</Button>
          <Button disabled={!ready || busy} onClick={submit}>{busy && <Spinner data-icon="inline-start" />}交给 Codex 润色</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
