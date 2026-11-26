import { ChevronRightIcon, ImagesIcon } from 'lucide-react'
import { useMemo, useState } from 'react'
import { row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { cn } from '@/lib/utils'
import { api, type Cell, type CharacterDetail } from './api'
import { opaqueBox, PixelPlayer, STAGE_FIGURE, useFramesById, useSheetFrames } from './pixel'
import { useSpec } from './queries'

export function adoptedView(ch: CharacterDetail, cell: Cell) {
  const view = ch.cells.find(c => c.clip === (cell.start ?? 'view') && c.direction === cell.direction)
  return view?.status === 'approved' ? view.show_candidate : null
}

const TILE = 'relative flex h-24 w-28 items-center justify-center overflow-hidden rounded-md bg-stage'
const THUMB = 'relative size-6 shrink-0 overflow-hidden rounded-sm bg-stage'

export function MotionRefs({ pid, cell, directionLabel, reference, guide, onGuide, video, flowImage, videoSheet }: {
  pid: string; cell: Cell; directionLabel: string; reference: ReturnType<typeof adoptedView>
  guide: boolean; onGuide: (on: boolean) => void; video: boolean; flowImage: boolean; videoSheet?: string
}) {
  const { data: spec } = useSpec(pid, cell.spec_id)
  const [expanded, setExpanded] = useState(false)
  const [preview, setPreview] = useState<'view' | 'guide' | null>(null)
  const frames = useFramesById(pid, videoSheet ? null : (reference?.id ?? null), 1, reference?.rev)
  const stage = useMemo(() => ({ ...STAGE_FIGURE, mark: frames[0] ? opaqueBox(frames[0])?.height : undefined }), [frames])
  const sample = flowImage ? cell.flow_image_guide : null
  const count = sample ? sample.layout[0] * sample.layout[1] : spec?.clip_def?.frames ?? 0
  const ms = spec?.clip_def?.ms ?? 120
  const poseGuide = spec?.clip_def?.pose_guide
  const guideSrc = sample ? api.poseGuideImage(pid, cell.spec_id, 'flow_image')
    : !video && poseGuide ? `${api.poseGuideImage(pid, cell.spec_id)}?g=${poseGuide}&v=${spec?.pose_guide_rev ?? 0}` : null
  const guideFrames = useSheetFrames(expanded || preview === 'guide' ? guideSrc : null, count)
  const order = sample?.order ?? guideFrames.map((_, i) => i + 1)
  const title = videoSheet ? cell.start !== 'view' && !cell.still ? '采用的三面战斗姿势' : '采用的设计稿' : `采用的${directionLabel}`
  const usesGuide = !!sample || guide

  return (
    <Collapsible open={expanded} onOpenChange={setExpanded} data-testid="motion-refs">
      <CollapsibleTrigger render={<Button variant="ghost" className="group/refs" />}>
        <ChevronRightIcon data-icon="inline-start" className="transition-transform group-data-[panel-open]/refs:rotate-90" />
        参考
        {videoSheet ? <img src={videoSheet} alt="" className={cn(THUMB, 'pixel object-contain')} /> : frames.length > 0 ? (
          <span className={THUMB} aria-hidden="true">
            <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={1} className="absolute inset-0 size-full object-contain" />
          </span>
        ) : <ImagesIcon className="text-muted-foreground" />}
        {guideSrc && <img src={guideSrc} alt="" className={cn(THUMB, 'pixel object-contain', !usesGuide && 'opacity-50')} />}
      </CollapsibleTrigger>
      <CollapsibleContent className={cn(stack('sm'), 'pb-2 pt-1')}>
        <div className={row('sm', { align: 'start', wrap: true })}>
          <div className={stack('xs')}>
            <Press disabled={!videoSheet && !reference} onClick={() => setPreview('view')} aria-label={`放大${title}`} className={cn(TILE, 'cursor-zoom-in')}>
              {videoSheet ? <img src={videoSheet} alt={title} className="pixel size-full object-contain" /> : frames.length > 0
                ? <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={2} stage={stage} className="absolute inset-0 size-full object-contain p-1.5" />
                : <span className="text-xs text-white/60">{reference ? '加载中…' : '尚未采用'}</span>}
            </Press>
            <span className="text-xs text-muted-foreground">{title}</span>
          </div>
          {guideSrc && <>
            <div className={cn(stack('xs'), !usesGuide && 'opacity-50')}>
              <Press onClick={() => setPreview('guide')} aria-label="放大引导动画" className={cn(TILE, 'cursor-zoom-in')}>
                {guideFrames.length > 0
                  ? <PixelPlayer frames={guideFrames} order={order} ms={ms} durations={sample?.durations} zoom={2} className="absolute inset-0 size-full object-contain p-1.5" />
                  : <Spinner />}
              </Press>
              <span className="text-xs text-muted-foreground">引导图 · {count} 帧</span>
            </div>
            <div className={cn(stack('xs'), !usesGuide && 'opacity-50')}>
              <Press onClick={() => setPreview('guide')} aria-label="放大引导图序列" className={cn(TILE, 'cursor-zoom-in')}>
                <img src={guideSrc} alt="" className="pixel size-full object-contain" />
              </Press>
              <span className="text-xs text-muted-foreground">序列</span>
            </div>
          </>}
        </div>
        {guideSrc && !sample && <label className={cn(row('xs', { align: 'center' }), 'cursor-pointer text-xs')}>
          <Checkbox checked={guide} onCheckedChange={v => onGuide(v === true)} />用引导图抽卡
        </label>}
      </CollapsibleContent>
      <Dialog open={preview != null} onOpenChange={open => { if (!open) setPreview(null) }}>
        <DialogContent className="max-w-4xl sm:max-w-4xl">
          <DialogHeader><DialogTitle>{preview === 'view' ? title : '动作引导图'}</DialogTitle></DialogHeader>
          {preview === 'view' && videoSheet && <img src={videoSheet} alt={title} className="pixel max-h-[75vh] w-full object-contain" />}
          {preview === 'view' && !videoSheet && frames.length > 0 && (
            <div className="relative aspect-square max-h-[75vh] w-full overflow-hidden rounded-md bg-stage">
              <PixelPlayer frames={frames} order={[1]} ms={1000} zoom={4} stage={stage} className="absolute inset-0 size-full object-contain p-4" />
            </div>
          )}
          {preview === 'guide' && guideSrc && (
            <div className={stack('sm')}>
              <div className="relative aspect-[3/2] max-h-[40vh] w-full overflow-hidden rounded-md bg-stage">
                {guideFrames.length > 0 && <PixelPlayer frames={guideFrames} order={order} ms={ms} durations={sample?.durations} zoom={4} className="absolute inset-0 size-full object-contain p-2" />}
              </div>
              <img src={guideSrc} alt="引导图序列，按从左到右、从上到下排列" className="pixel max-h-[40vh] w-full rounded-md bg-stage object-contain" />
            </div>
          )}
        </DialogContent>
      </Dialog>
    </Collapsible>
  )
}
