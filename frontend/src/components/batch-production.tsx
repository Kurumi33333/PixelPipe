import { Link } from '@tanstack/react-router'
import { ListChecksIcon } from 'lucide-react'
import { useState } from 'react'
import type { useBatchProduction } from '@/queries'
import { InlineState } from '@/components/states'
import { row, stack } from '@/components/layout'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'

export function BatchProduction({ pid, batch }: { pid: string; batch: ReturnType<typeof useBatchProduction> }) {
  const [open, setOpen] = useState(false)
  const data = batch.status.data
  const waiting = data?.review.length ?? 0
  const errors = data?.errors.length ?? 0
  return (
    <div className={row('sm', { align: 'center', wrap: true })}>
      <Button size="sm" onClick={() => batch.start.mutate()} disabled={batch.start.isPending || !!data?.working}
        title="生成缺少的设计稿。定稿后自动补齐未采用的四面图和动作">
        {batch.start.isPending ? <Spinner data-icon="inline-start" /> : <ListChecksIcon data-icon="inline-start" />}
        批量补全
      </Button>
      {!!data?.total && <>
        <InlineState>制作中 {data.working} · 待定稿 {waiting} · 已完成 {data.done}/{data.total} · 异常 {errors}</InlineState>
        {(waiting > 0 || errors > 0) && <Button size="sm" variant="ghost" onClick={() => setOpen(true)}>查看详情</Button>}
      </>}
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className={cn(stack('md'), 'max-h-[75vh] overflow-auto')}>
          <DialogHeader>
            <DialogTitle>批量补全详情</DialogTitle>
            <DialogDescription>采用设计稿后，该角色会自动继续制作。</DialogDescription>
          </DialogHeader>
          {!!waiting && <section aria-label="待定稿" className={stack('xs')}>
            <h3 className="text-sm font-medium">待定稿 {waiting}</h3>
            {data?.review.map(item => item.character_id && (
              <Link key={item.id} to="/p/$pid/c/$cid" params={{ pid, cid: item.character_id }} className="text-sm underline-offset-4 hover:underline">
                {item.name}
              </Link>
            ))}
          </section>}
          {!!errors && <section aria-label="异常" className={stack('xs')}>
            <h3 className="text-sm font-medium">异常 {errors}</h3>
            {data?.errors.map(item => <div key={item.id} className={stack('xs')}>
              {item.character_id
                ? <Link to="/p/$pid/c/$cid" params={{ pid, cid: item.character_id }} className="text-sm underline-offset-4 hover:underline">{item.name}</Link>
                : <span className="text-sm">{item.name}</span>}
              <InlineState>{item.error}</InlineState>
            </div>)}
          </section>}
        </DialogContent>
      </Dialog>
    </div>
  )
}
