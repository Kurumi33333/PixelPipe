import { useQuery } from '@tanstack/react-query'
import { ArrowDownIcon, ArrowLeftIcon, ArrowRightIcon, ArrowUpIcon, FlipHorizontal2Icon, RotateCcwIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { api, type Edits, type FrameEdit } from './api'
import { EMPTY_EDIT, isEmptyEdit, type Frame } from './frameEdit'
import { PixelWorkbench, type EditHistory } from './PixelEditPage'
import { FrameThumb } from './pixel'

const key = (f: number) => String(f)

/**
 * Per-frame pixel touch-ups of a motion, on the same workbench as the four views (§84): brush, eraser, fill, eyedropper with the
 * palette, plus shifting and flipping whole frames. Edits belong to the frame number, so every slot that plays it changes together.
 * The original frames are kept on the server, so any edit can be taken back.
 */
export function FrameRetouch({ pid, candId, raw, frames, total, edits, frame, onFrame, history, onEdits, onCommit }: {
  pid: string
  candId: number
  /** the untouched frames (edits are drawn on top of these) */
  raw: Frame[]
  /** the frames with their edits, for the picker */
  frames: Frame[]
  total: number
  edits: Edits
  frame: number
  onFrame: (f: number) => void
  history: EditHistory
  /** edit change without history (used while painting; the workbench checkpoints first) */
  onEdits: (fn: (e: Edits) => Edits) => void
  /** edit change as its own undo step */
  onCommit: (fn: (e: Edits) => Edits) => void
}) {
  const palQ = useQuery({ queryKey: ['project', pid, 'candidate', candId, 'palette'], queryFn: () => api.palette(pid, candId), staleTime: Infinity })
  const edit: FrameEdit = edits[key(frame)] ?? EMPTY_EDIT
  const change = (fn: (e: FrameEdit) => FrameEdit) => (all: Edits): Edits => {
    const next = fn(all[key(frame)] ?? EMPTY_EDIT)
    const out = { ...all }
    if (isEmptyEdit(next)) delete out[key(frame)]
    else out[key(frame)] = next
    return out
  }
  const shift = (dx: number, dy: number) => onCommit(change(ed => ({ ...ed, dx: ed.dx + dx, dy: ed.dy + dy })))
  const allFlipped = total > 0 && Array.from({ length: total }, (_, i) => edits[key(i + 1)]?.flip).every(Boolean)

  return (
    <div className={cn(stack('sm'), 'h-[min(640px,72vh)]')} data-testid="retouch">
      <div className={row('xs', { wrap: true })} role="group" aria-label="选择要修正的帧">
        {Array.from({ length: total }, (_, i) => (
          <div key={i} className={cn('relative', !isEmptyEdit(edits[key(i + 1)]) && 'after:absolute after:top-0.5 after:right-0.5 after:size-2 after:rounded-full after:bg-primary')}>
            <FrameThumb img={frames[i]} label={String(i + 1)} active={i + 1 === frame} zoom={0.5} onClick={() => onFrame(i + 1)} />
          </div>
        ))}
      </div>
      <PixelWorkbench orig={raw[frame - 1]} colors={palQ.data?.colors ?? []} edit={edit} onEdit={e => onEdits(change(() => e))} history={history}
        title={<span className="text-sm font-medium">帧 {frame}</span>}
        actions={<Button size="sm" variant="outline" disabled={isEmptyEdit(edit)} onClick={() => onCommit(change(() => EMPTY_EDIT))}><RotateCcwIcon data-icon="inline-start" />复原此帧</Button>}
        aside={<>
          <div className={stack('xs')}>
            <span className="text-xs font-medium">平移整帧（当前 {edit.dx}, {edit.dy}）</span>
            <div className="grid w-fit grid-cols-3 gap-1">
              <span /><Button size="icon-sm" variant="secondary" aria-label="上移 1 像素" onClick={() => shift(0, -1)}><ArrowUpIcon /></Button><span />
              <Button size="icon-sm" variant="secondary" aria-label="左移 1 像素" onClick={() => shift(-1, 0)}><ArrowLeftIcon /></Button>
              <span />
              <Button size="icon-sm" variant="secondary" aria-label="右移 1 像素" onClick={() => shift(1, 0)}><ArrowRightIcon /></Button>
              <span /><Button size="icon-sm" variant="secondary" aria-label="下移 1 像素" onClick={() => shift(0, 1)}><ArrowDownIcon /></Button><span />
            </div>
          </div>
          <div className={row('xs', { wrap: true })}>
            <Button size="sm" variant={edit.flip ? 'default' : 'secondary'} onClick={() => onCommit(change(ed => ({ ...ed, flip: !ed.flip })))}>
              <FlipHorizontal2Icon data-icon="inline-start" />翻转此帧
            </Button>
            <Button size="sm" variant={allFlipped ? 'default' : 'secondary'}
              onClick={() => onCommit(all => {
                const out = { ...all }
                for (let f = 1; f <= total; f++) {
                  const next = { ...(all[key(f)] ?? EMPTY_EDIT), flip: !allFlipped }
                  if (isEmptyEdit(next)) delete out[key(f)]
                  else out[key(f)] = next
                }
                return out
              })}>
              <FlipHorizontal2Icon data-icon="inline-start" />翻转全部
            </Button>
          </div>
          <Muted>先翻转、再平移，最后才是画和擦；画擦的位置按你看到的画面记。改动随下面的「保存」一起存，不会重新跑 Gate，改完请自己看脚底和轮廓。</Muted>
        </>} />
    </div>
  )
}
