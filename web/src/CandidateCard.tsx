import { AnchorIcon, CheckIcon, ListOrderedIcon, RotateCwIcon, XIcon } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useState } from 'react'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardFooter, CardHeader, CardTitle, CardAction } from '@/components/ui/card'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { GATE_LABEL, type Candidate, type Verdict } from './api'
import { Checkbox } from '@/components/ui/checkbox'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { PixelPlayer, frameBust, useFrames } from './pixel'
import type { useSpecMutations } from './queries'
import { row, stack } from '@/components/layout'
import { OriginButton } from '@/components/origin-button'

/** One gacha candidate: looping preview, gates, approve / order / reject / reprocess. */
export function CandidateCard({ pid, cand, ms, tags, mutations: m, onEdit, selected, onSelect, onAnchor }: {
  pid: string
  cand: Candidate
  ms: number
  tags: string[]
  mutations: ReturnType<typeof useSpecMutations>
  onEdit: () => void
  selected?: boolean
  onSelect?: (v: boolean) => void
  /** identity-anchor cell with no anchor yet: approving this one makes it the anchor */
  onAnchor?: () => void
}) {
  // Bust the image cache when the candidate is re-converted (its report changes).
  const frames = useFrames(pid, cand, frameBust(cand))
  const [rejecting, setRejecting] = useState(false)
  const [reasons, setReasons] = useState<string[]>([])
  const r = cand.report
  const processing = !r
  const failed = cand.status === 'error'
  const height = r?.conversion ? median(r.conversion.native_sizes.map(s => s[1])) : null

  return (
    <Card size="sm" className={cn('w-[260px] transition-opacity', cand.status === 'approved' && 'ring-2 ring-pass', cand.status === 'rejected' && 'opacity-50', selected && 'ring-2 ring-primary')}>
      <CardHeader>
        <CardTitle className={row('sm', { align: 'center' })}>
          {onSelect && <Checkbox checked={selected} onCheckedChange={v => onSelect(v === true)} aria-label={`选择 #${cand.id}`} />}
          #{cand.id}
          <OriginButton origin={cand.origin} title={`候选 #${cand.id}`} />
          {cand.engine === 'nanobanana' && <Badge variant="outline" className="text-[10px] font-normal" data-testid="engine-badge">Nano Banana</Badge>}
        </CardTitle>
        <CardAction className={row('xs')}>
          {r?.overall && <VerdictBadge v={r.overall}>{VERDICT_TEXT[r.overall]}</VerdictBadge>}
          {cand.status === 'approved' && <Badge variant="secondary" className="bg-pass/20 text-pass">已采用</Badge>}
          {cand.status === 'rejected' && <Badge variant="secondary" className="bg-fail/20 text-fail">已淘汰</Badge>}
        </CardAction>
      </CardHeader>

      <CardContent className={stack('sm')}>
        <div className="grid min-h-[240px] place-items-center rounded-md bg-background">
          {processing && <span className="text-muted-foreground">转换中…</span>}
          {failed && <Alert variant="destructive" className="m-2"><AlertDescription>{r?.error}</AlertDescription></Alert>}
          {!processing && !failed && cand.play_order && <PixelPlayer frames={frames} order={cand.play_order} ms={ms} durations={cand.play_ms} zoom={3} />}
        </div>

        {r?.gates && (
          <div className={row('xs', { wrap: true })}>
            {Object.entries(r.gates).map(([k, g]) => (
              <VerdictBadge key={k} v={g.verdict as Verdict} detail={JSON.stringify(g, null, 1)}>{GATE_LABEL[k] ?? k}</VerdictBadge>
            ))}
          </div>
        )}
        <GateIssues report={r} />
        {r?.order && (
          <p className="text-[11px] text-muted-foreground">
            步长 均 {r.order.mean_step} / 最大 {r.order.max_step} · 左右平衡 {r.order.cycle.amp_balance}
            {r.conversion && <> · 帧格 {r.conversion.cell.join('×')} · 身高 {height}</>}
          </p>
        )}
        {cand.reject_reasons?.length ? <p className="text-[11px] text-fail">淘汰原因：{cand.reject_reasons.join('、')}</p> : null}

        <AnimatePresence initial={false}>
          {rejecting && (
            <motion.div initial={{ height: 0, opacity: 0 }} animate={{ height: 'auto', opacity: 1 }} exit={{ height: 0, opacity: 0 }}
              className={cn(stack('sm'), 'overflow-hidden')}>
              <ToggleGroup multiple variant="outline" size="sm" spacing={1} value={reasons} onValueChange={v => setReasons(v as string[])}
                className="flex-wrap" aria-label="淘汰原因">
                {tags.map(t => <ToggleGroupItem key={t} value={t}>{t}</ToggleGroupItem>)}
              </ToggleGroup>
              <div className={row('xs')}>
                <Button size="sm" variant="destructive"
                  onClick={() => m.reject.mutate({ cid: cand.id, reasons }, { onSuccess: () => setRejecting(false) })}>确认淘汰</Button>
                <Button size="sm" variant="ghost" onClick={() => setRejecting(false)}>取消</Button>
              </div>
            </motion.div>
          )}
        </AnimatePresence>
      </CardContent>

      {!processing && !rejecting && (
        <CardFooter className={row('xs')}>
          {failed ? (
            <Button size="sm" variant="secondary" onClick={() => m.reprocess.mutate(cand.id)}><RotateCwIcon data-icon="inline-start" />重新转换</Button>
          ) : (
            <>
              {onAnchor ? (
                <Button size="sm" title="采用这张，并把它作为这个角色的身份锚" onClick={onAnchor}>
                  <AnchorIcon data-icon="inline-start" />设为身份锚
                </Button>
              ) : (
                <Button size="sm" disabled={cand.status === 'approved' || m.approve.isPending} onClick={() => m.approve.mutate(cand.id)}>
                  <CheckIcon data-icon="inline-start" />采用
                </Button>
              )}
              <Button size="sm" variant="secondary" onClick={onEdit}><ListOrderedIcon data-icon="inline-start" />帧序</Button>
              <Button size="sm" variant="ghost" className="text-fail" disabled={cand.status === 'rejected'} onClick={() => setRejecting(true)}>
                <XIcon data-icon="inline-start" />淘汰
              </Button>
              <Button size="icon-sm" variant="ghost" title="用当前算法从原图重新转换" aria-label="重新转换" onClick={() => m.reprocess.mutate(cand.id)}>
                <RotateCwIcon />
              </Button>
            </>
          )}
        </CardFooter>
      )}
    </Card>
  )
}

function median(xs: number[]) {
  const s = [...xs].sort((a, b) => a - b)
  return s.length ? s[Math.floor(s.length / 2)] : 0
}
