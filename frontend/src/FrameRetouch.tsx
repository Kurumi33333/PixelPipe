import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { ArrowDownIcon, ArrowLeftIcon, ArrowRightIcon, ArrowUpIcon, FlipHorizontal2Icon, RotateCcwIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Slider } from '@/components/ui/slider'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { api, type Edits, type FrameEdit } from './api'
import { EMPTY_EDIT, frameH, frameW, isEmptyEdit, rebaseMarks, type Frame } from './frameEdit'
import { PixelWorkbench, ScaleControls, type EditHistory } from './PixelEditPage'
import { FrameThumb } from './pixel'

const key = (f: number) => String(f)

/**
 * Per-frame pixel touch-ups of a motion, on the same workbench as the four views (§84): brush, eraser, fill, eyedropper with the
 * palette, plus squashing / stretching all frames together (§144), shifting and flipping whole frames. Edits belong to the frame number, so every slot that plays it changes together.
 * The original frames are kept on the server, so any edit can be taken back.
 */
export function FrameRetouch({ pid, candId, raw, view, total, edits, frame, history, onEdits, onCommit }: {
  pid: string
  candId: number
  /** the untouched frames (edits are drawn on top of these) */
  raw: Frame[]
  /** the adopted view of the same direction, offered as a see-through overlay */
  view?: Frame
  total: number
  edits: Edits
  frame: number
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
  // erase / paint are in the frame as shown: any change of size, flip or shift carries them along, so they stay on the same body pixels
  const fw = frameW(raw[0]), fh = frameH(raw[0])
  const geo = (ed: FrameEdit, to: FrameEdit) => rebaseMarks(ed, to, fw, fh)
  const shift = (dx: number, dy: number) => onCommit(change(ed => geo(ed, { ...ed, dx: ed.dx + dx, dy: ed.dy + dy })))
  // width / height in percent, set on every frame at once so the motion keeps one body; read from the frame on the bench
  const sw = edit.sw ?? 100, sh = edit.sh ?? 100
  const scaleAll = (k: 'sw' | 'sh', v: number) => onCommit(all => {
    const out = { ...all }
    for (let f = 1; f <= total; f++) {
      const had = all[key(f)] ?? EMPTY_EDIT
      const next = geo(had, { ...had, [k]: v })
      if (next[k] === 100) delete next[k]
      if (isEmptyEdit(next)) delete out[key(f)]
      else out[key(f)] = next
    }
    return out
  })
  const allFlipped = total > 0 && Array.from({ length: total }, (_, i) => edits[key(i + 1)]?.flip).every(Boolean)
  // the adopted view laid see-through over the frame (§149): compare the proportions while squashing / stretching
  const [ghost, setGhost] = useState(0)

  return (
      <PixelWorkbench orig={raw[frame - 1]} overlay={view && ghost ? { img: view, opacity: ghost } : undefined} colors={palQ.data?.colors ?? []} edit={edit} onEdit={e => onEdits(change(() => e))} history={history}
        title={<span className="text-sm font-medium">帧 {frame}</span>}
        actions={<Button size="sm" variant="outline" disabled={!edit.erase.length && !edit.paint?.length && !edit.flip && !edit.dy} onClick={() => onCommit(change(ed => ({ ...EMPTY_EDIT, sw: ed.sw, sh: ed.sh, dx: ed.dx })))}><RotateCcwIcon data-icon="inline-start" />复原此帧</Button>}
        aside={<>
          {view && (
            <div className={stack('xs')}>
              <span className="text-xs font-medium">叠加四面图 {ghost ? `${Math.round(ghost * 100)}%` : '（关）'}</span>
              <div className={row('xs', { align: 'center' })}>
                <Slider className="flex-1" min={0} max={0.8} step={0.05} value={ghost} onValueChange={v => setGhost(Array.isArray(v) ? v[0] : v)} aria-label="四面图叠加透明度" />
                <Button size="sm" variant={ghost ? 'default' : 'secondary'} onClick={() => setGhost(g => (g ? 0 : 0.4))}>{ghost ? '关' : '开'}</Button>
              </div>
            </div>
          )}
          <ScaleControls sw={sw} sh={sh} label="胖瘦 / 高矮（所有帧一起）" onChange={scaleAll} />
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
            <Button size="sm" variant={edit.flip ? 'default' : 'secondary'} onClick={() => onCommit(change(ed => geo(ed, { ...ed, flip: !ed.flip })))}>
              <FlipHorizontal2Icon data-icon="inline-start" />翻转此帧
            </Button>
            <Button size="sm" variant={allFlipped ? 'default' : 'secondary'}
              onClick={() => onCommit(all => {
                const out = { ...all }
                for (let f = 1; f <= total; f++) {
                  const had = all[key(f)] ?? EMPTY_EDIT
                  const next = geo(had, { ...had, flip: !allFlipped })
                  if (isEmptyEdit(next)) delete out[key(f)]
                  else out[key(f)] = next
                }
                return out
              })}>
              <FlipHorizontal2Icon data-icon="inline-start" />翻转全部
            </Button>
          </div>
          <Muted>顺序是先胖瘦高矮，再翻转、平移，最后才是画和擦；变瘦以中线为轴，变高变矮脚底不动。画擦的位置按你看到的画面记。改动随下面的「保存」一起存，不会重新跑 Gate，改完请自己看脚底和轮廓。</Muted>
        </>} />
  )
}

/** Which frame the workbench edits: the frames with their edits, a dot on the edited ones. Lives under the preview (§87). */
export function FramePicker({ frames, total, edits, frame, onFrame, zoom }: {
  frames: Frame[]; total: number; edits: Edits; frame: number; onFrame: (f: number) => void; zoom: number
}) {
  return (
    <section className={stack('xs')}>
      <h3 className="text-xs text-muted-foreground">选要修的帧（● 已修）</h3>
      <div className={row('xs', { wrap: true })} role="group" aria-label="选择要修正的帧" data-testid="retouch-frames">
        {Array.from({ length: total }, (_, i) => (
          <div key={i} className={cn('relative', !isEmptyEdit(edits[key(i + 1)]) && 'after:absolute after:top-0.5 after:right-0.5 after:size-2 after:rounded-full after:bg-primary')}>
            <FrameThumb img={frames[i]} label={String(i + 1)} active={i + 1 === frame} zoom={zoom} onClick={() => onFrame(i + 1)} />
          </div>
        ))}
      </div>
    </section>
  )
}
