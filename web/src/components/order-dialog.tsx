import { OrderEditor } from '@/OrderEditor'
import { useCandidates, useSpec, useSpecMutations } from '@/queries'

/** The frame-order editor of one motion candidate as a dialog opened where the candidate is (the cell wall, the review inbox). */
export function OrderDialog({ pid, sid, cid, onClose }: { pid: string; sid: number; cid: number; onClose: () => void }) {
  const { data: spec } = useSpec(pid, sid)
  const { data: cands } = useCandidates(pid, sid, false)
  const m = useSpecMutations(pid, sid)
  const cand = cands?.find(c => c.id === cid)
  if (!cand) return null
  return (
    <OrderEditor pid={pid} cand={cand} ms={spec?.clip_def?.ms ?? 120} open onOpenChange={o => !o && onClose()}
      onSave={p => m.setOrder.mutate({ cid, ...p }, { onSuccess: onClose })} saving={m.setOrder.isPending} />
  )
}
