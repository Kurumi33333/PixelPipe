import { CheckIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { type Candidate, type Verdict } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { PixelPlayer, frameBust, useFrames } from './pixel'
import { row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

/** Selected candidates of one cell side by side; they start together so the loops stay in step. */
export function CompareDialog({ pid, cands, ms, open, onOpenChange, onApprove }: {
  pid: string; cands: Candidate[]; ms: number; open: boolean; onOpenChange: (o: boolean) => void; onApprove: (cid: number) => void
}) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-w-[min(96vw,1200px)] sm:max-w-[min(96vw,1200px)]">
        <DialogHeader>
          <DialogTitle>并排对比（{cands.length} 张）</DialogTitle>
          <DialogDescription>同一个动作循环播放，挑最稳、最像的一张采用。</DialogDescription>
        </DialogHeader>
        <div className={cn(row('lg'), 'overflow-x-auto pb-1')}>
          {cands.map(c => <CompareCell key={c.id} pid={pid} cand={c} ms={ms} onApprove={() => { onApprove(c.id); onOpenChange(false) }} />)}
        </div>
      </DialogContent>
    </Dialog>
  )
}

function CompareCell({ pid, cand, ms, onApprove }: { pid: string; cand: Candidate; ms: number; onApprove: () => void }) {
  const frames = useFrames(pid, cand, frameBust(cand))
  const r = cand.report
  return (
    <div className={cn(stack('sm'), 'w-[260px] shrink-0')} data-testid="compare-cell">
      <div className="flex items-center justify-between text-sm">
        <span className="font-medium">#{cand.id}</span>
        {r?.overall && <VerdictBadge v={r.overall as Verdict}>{VERDICT_TEXT[r.overall]}</VerdictBadge>}
      </div>
      <div className="grid min-h-[260px] place-items-center rounded-md bg-stage">
        {cand.play_order && <PixelPlayer frames={frames} order={cand.play_order} ms={ms} durations={cand.play_ms} zoom={3} />}
      </div>
      <GateIssues report={r} />
      <Button size="sm" disabled={cand.status === 'approved' || cand.status === 'error'} onClick={onApprove}>
        <CheckIcon data-icon="inline-start" />采用这张
      </Button>
    </div>
  )
}
