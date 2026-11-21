import { OrderEditor } from '@/OrderEditor'
import { api } from '@/api'
import { useSheetFrames } from '@/pixel'
import { useCandidates, useCharacter, useSpec, useSpecMutations } from '@/queries'

/** The frame-order editor of one motion candidate as a dialog opened where the candidate is (the cell wall, the review inbox). */
export function OrderDialog({ pid, sid, cid, onClose }: { pid: string; sid: number; cid: number; onClose: () => void }) {
  const { data: spec } = useSpec(pid, sid)
  const { data: cands, isFetchedAfterMount } = useCandidates(pid, sid, false, true)
  const { data: ch } = useCharacter(pid, spec?.character_id ?? '')
  const m = useSpecMutations(pid, sid)
  const cand = cands?.find(c => c.id === cid)
  // A Flow candidate keeps the guide it was sent, including after a preset is replaced.
  const flowImage = cand?.engine === 'flow_image'
  const flowGuide = cand?.origin?.inputs?.[0]
  const guideSrc = flowImage ? (flowGuide ? api.inputImage(pid, 'generations', cand.generation_id, flowGuide) : api.poseGuideImage(pid, sid, 'flow_image'))
    : spec?.clip_def?.pose_guide ? `${api.poseGuideImage(pid, sid)}?g=${spec.clip_def.pose_guide}&v=${spec.pose_guide_rev ?? 0}` : null
  const guide = useSheetFrames(guideSrc, (flowImage ? cand?.report?.conversion?.native_sizes.length : spec?.clip_def?.frames) ?? 0)
  // the adopted view of the same direction, laid over the frames while retouching
  const viewCell = spec && spec.clip !== 'view' ? ch?.cells.find(c => c.clip === 'view' && c.direction === spec.direction && c.status === 'approved') : undefined
  // The editor seeds its working copy once, from the candidate it is given. The cached list may be older than the server (the playtest step changes
  // a cell's size / move behind its back), so wait for the list read after opening, or a stale copy would be shown and saved back over the newer one.
  if (!cand || !isFetchedAfterMount) return null
  return (
    <OrderEditor pid={pid} cand={cand} viewCid={viewCell?.show_candidate?.id} ms={spec?.clip_def?.ms ?? 120} guide={guide} open onOpenChange={o => !o && onClose()}
      onSave={p => m.setOrder.mutate({ cid, ...p }, { onSuccess: onClose })} saving={m.setOrder.isPending} />
  )
}
