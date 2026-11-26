import { OrderEditor } from '@/OrderEditor'
import { useCandidates, useCharacter, useSpec, useSpecMutations } from '@/queries'

/** The frame-order editor of one motion candidate as a dialog opened where the candidate is (the cell wall, the review inbox). */
export function OrderDialog({ pid, sid, cid, onClose }: { pid: string; sid: number; cid: number; onClose: () => void }) {
  const { data: spec } = useSpec(pid, sid)
  const { data: cands, isFetchedAfterMount } = useCandidates(pid, sid, false, true)
  const { data: ch } = useCharacter(pid, spec?.character_id ?? '')
  const m = useSpecMutations(pid, sid)
  const cand = cands?.find(c => c.id === cid)
  // the adopted view of the same direction, laid over the frames while retouching
  const viewCell = spec && spec.clip !== 'view' ? ch?.cells.find(c => c.clip === 'view' && c.direction === spec.direction && c.status === 'approved') : undefined
  // The editor seeds its working copy once, from the candidate it is given. The cached list may be older than the server (the playtest step changes
  // a cell's size / move behind its back), so wait for the list read after opening, or a stale copy would be shown and saved back over the newer one.
  if (!cand || !isFetchedAfterMount) return null
  return (
    <OrderEditor pid={pid} cand={cand} viewCid={viewCell?.show_candidate?.id} ms={spec?.clip_def?.ms ?? 120} open onOpenChange={o => !o && onClose()}
      onSave={p => m.setOrder.mutate({ cid, ...p }, { onSuccess: onClose })} saving={m.setOrder.isPending} />
  )
}
