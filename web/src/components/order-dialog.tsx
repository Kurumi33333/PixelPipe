import { OrderEditor } from '@/OrderEditor'
import { api } from '@/api'
import { useSheetFrames } from '@/pixel'
import { useCandidates, useSpec, useSpecMutations } from '@/queries'

/** The frame-order editor of one motion candidate as a dialog opened where the candidate is (the cell wall, the review inbox). */
export function OrderDialog({ pid, sid, cid, onClose }: { pid: string; sid: number; cid: number; onClose: () => void }) {
  const { data: spec } = useSpec(pid, sid)
  const { data: cands } = useCandidates(pid, sid, false)
  const m = useSpecMutations(pid, sid)
  const cand = cands?.find(c => c.id === cid)
  // the pose guide the candidate was drawn from, cut into one cell per frame (same URL as the motion step, so the redrawn guide is seen)
  const guideSrc = spec?.clip_def?.pose_guide ? `${api.poseGuideImage(pid, sid)}?g=${spec.clip_def.pose_guide}&v=${spec.pose_guide_rev ?? 0}` : null
  const guide = useSheetFrames(guideSrc, spec?.clip_def?.frames ?? 0)
  if (!cand) return null
  return (
    <OrderEditor pid={pid} cand={cand} ms={spec?.clip_def?.ms ?? 120} guide={guide} open onOpenChange={o => !o && onClose()}
      onSave={p => m.setOrder.mutate({ cid, ...p }, { onSuccess: onClose })} saving={m.setOrder.isPending} />
  )
}
