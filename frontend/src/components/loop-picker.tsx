// Hand pick of the loop: the automatic cycle finder is sometimes wrong, so the video is shown with a start and a length slider
// and plays only the chosen stretch over and over; "应用" cuts the frames again on exactly that stretch (no Flow points).
import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Slider } from '@/components/ui/slider'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { Spinner } from '@/components/ui/spinner'
import { LoadingState, ErrorState } from '@/components/states'
import { Muted, row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { Ring } from '@/components/tile'
import { cn } from '@/lib/utils'
import { api } from '@/api'

const MIN_LEN = 8

function ExtractedFrame({ atlas, index }: { atlas: HTMLImageElement; index: number }) {
  const canvas = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d')
    if (!ctx) return
    ctx.clearRect(0, 0, 96, 128)
    ctx.drawImage(atlas, (index % 8) * 96, Math.floor(index / 8) * 128, 96, 128, 0, 0, 96, 128)
  }, [atlas, index])
  return <canvas ref={canvas} width={96} height={128} aria-hidden className="pixel block h-full w-full" />
}

export function LoopPickerDialog({ open, onClose, pid, cid, onApply }: {
  open: boolean; onClose: () => void; pid: string; cid: number
  /** null = back to the automatic pick */
  onApply: (pick: { start: number; period: number } | null) => Promise<unknown>
}) {
  const info = useQuery({ queryKey: ['loop-info', pid, cid], queryFn: () => api.loopInfo(pid, cid), enabled: open, staleTime: 0, gcTime: 0 })
  const [mode, setMode] = useState<'video' | 'frames'>('video')
  return (
    <Dialog open={open} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className={mode === 'frames' ? 'h-[min(38rem,calc(100dvh-3rem))] max-w-5xl grid-rows-[auto_minmax(0,1fr)] gap-3 sm:max-w-5xl' : 'max-w-xl sm:max-w-xl'}>
        <DialogHeader className="flex-row items-center gap-4 pr-8">
          <DialogTitle>#{cid} 手动选循环段</DialogTitle>
          <ToggleGroup variant="outline" size="sm" value={[mode]} onValueChange={v => { if (v[0] === 'video' || v[0] === 'frames') setMode(v[0]) }} aria-label="选择循环段方式">
            <ToggleGroupItem value="video">视频选段</ToggleGroupItem><ToggleGroupItem value="frames">逐帧选首尾</ToggleGroupItem>
          </ToggleGroup>
        </DialogHeader>
        {info.isPending && <LoadingState className="h-48" />}
        {info.isError && <ErrorState error={info.error} />}
        {info.data && <Picker pid={pid} cid={cid} mode={mode} info={info.data} onClose={onClose} onApply={onApply} />}
      </DialogContent>
    </Dialog>
  )
}

function Picker({ pid, cid, mode, info, onClose, onApply }: {
  pid: string; cid: number; mode: 'video' | 'frames'
  info: { generation_id: number; frames: number; fps: number; output_frames: number; frame_ms: number; start: number; period: number; manual: boolean }
  onClose: () => void; onApply: (pick: { start: number; period: number } | null) => Promise<unknown>
}) {
  const last = Math.max(info.frames - 2, MIN_LEN + 1)
  const [start, setStart] = useState(Math.min(Math.max(Math.round(info.start), 0), last - MIN_LEN))
  const [len, setLen] = useState(Math.min(Math.max(Math.round(info.period) || 48, MIN_LEN), last))
  const [busy, setBusy] = useState(false)
  const ref = useRef<HTMLVideoElement>(null)
  const maxLen = Math.min(last, info.frames - 2 - start)
  const L = Math.min(len, maxLen)
  const t0 = start / info.fps, t1 = (start + L) / info.fps
  const [frameStart, setFrameStart] = useState<number | null>(null)
  const [frameEnd, setFrameEnd] = useState<number | null>(null)
  const [frameError, setFrameError] = useState('')
  const [imageError, setImageError] = useState(false)
  const [atlas, setAtlas] = useState<HTMLImageElement | null>(null)
  const [previewIndex, setPreviewIndex] = useState(0)
  useEffect(() => {
    if (mode !== 'frames') return
    const controller = new AbortController()
    let objectUrl = ''
    setImageError(false)
    fetch(api.loopFrames(pid, cid), { signal: controller.signal }).then(response => {
      if (!response.ok) throw new Error('frame extraction failed')
      return response.blob()
    }).then(async blob => {
      if (controller.signal.aborted) return
      objectUrl = URL.createObjectURL(blob)
      const image = new Image()
      image.src = objectUrl
      await image.decode()
      if (!controller.signal.aborted) setAtlas(image)
    }).catch(() => { if (!controller.signal.aborted) setImageError(true) })
    return () => { controller.abort(); if (objectUrl) URL.revokeObjectURL(objectUrl); setAtlas(null) }
  }, [pid, cid, mode])
  const validFrames = frameStart !== null && frameEnd !== null && frameEnd - frameStart >= MIN_LEN && frameEnd <= info.frames - 2
  const previewFrames = validFrames ? Array.from({ length: info.output_frames }, (_, i) => Math.round(frameStart + i * (frameEnd - frameStart) / info.output_frames)) : []
  useEffect(() => {
    if (mode !== 'frames' || !validFrames) return
    const timer = window.setInterval(() => setPreviewIndex(i => (i + 1) % info.output_frames), info.frame_ms)
    return () => window.clearInterval(timer)
  }, [mode, validFrames, frameStart, frameEnd, info.output_frames, info.frame_ms])
  const selectFrame = (frame: number) => {
    setFrameError('')
    setPreviewIndex(0)
    if (frameStart === null) {
      setFrameEnd(frame)
    } else {
      setFrameEnd(frame)
      if (frame - frameStart < MIN_LEN) {
        setFrameError(`循环段至少需要 ${MIN_LEN} 帧，请选择更长的循环段`)
      } else if (frame > info.frames - 2) {
        setFrameError('尾帧需要留出视频最后一帧，请选择更早的尾帧')
      } else {
        setStart(frameStart)
        setLen(frame - frameStart)
      }
    }
  }
  const toggleFirstFrame = (frame: number) => {
    setFrameStart(current => current === frame ? null : frame)
    setFrameEnd(null)
    setFrameError('')
    setPreviewIndex(0)
  }
  const bounds = useRef({ t0, t1 })
  bounds.current = { t0, t1 }

  useEffect(() => {   // play only the chosen stretch: jump back to its start whenever the playhead leaves it
    const v = ref.current
    if (!v) return
    const tick = () => { if (v.currentTime >= bounds.current.t1 || v.currentTime < bounds.current.t0 - 0.05) v.currentTime = bounds.current.t0 }
    v.addEventListener('timeupdate', tick)
    v.currentTime = t0
    void v.play().catch(() => {})
    return () => v.removeEventListener('timeupdate', tick)
  }, [t0])

  const [waited, setWaited] = useState(0)   // seconds since "应用": the cut runs in one request (~15 s) with no stages to report
  useEffect(() => {
    if (!busy) return
    const t0 = Date.now()
    const t = setInterval(() => setWaited(Math.floor((Date.now() - t0) / 1000)), 500)
    return () => { clearInterval(t); setWaited(0) }
  }, [busy])

  const apply = (pick: { start: number; period: number } | null) => {
    setBusy(true)
    onApply(pick).then(onClose, () => {}).finally(() => setBusy(false))
  }
  const applyFrames = () => {
    if (frameStart === null || frameEnd === null) { setFrameError('请双击固定首帧，再单击选择尾帧'); return }
    if (frameEnd - frameStart < MIN_LEN) { setFrameError(`循环段至少需要 ${MIN_LEN} 帧，请选择更长的循环段`); return }
    if (frameEnd > info.frames - 2) { setFrameError('尾帧需要留出视频最后一帧，请选择更早的尾帧'); return }
    apply({ start: frameStart, period: frameEnd - frameStart })
  }
  return (
    <div className={cn(stack('sm'), mode === 'frames' && 'min-h-0')} data-testid="loop-picker">
      <video ref={ref} src={api.generationVideo(pid, info.generation_id)} muted loop={false} playsInline className={cn('mx-auto max-h-72 rounded-md bg-stage', mode === 'frames' && 'hidden')} />
      {mode === 'video' ? <><div className={stack('xs')}>
        <div className={row('sm', { align: 'center' })}><span className="w-12 text-xs font-medium">起点</span><span className="w-36 shrink-0 text-xs tabular-nums">第 {start} 帧 · {t0.toFixed(2)} s</span>
          <Slider min={0} max={last - MIN_LEN} step={1} value={[start]} onValueChange={v => setStart(Array.isArray(v) ? v[0] : v)} /></div>
        <div className={row('sm', { align: 'center' })}><span className="w-12 text-xs font-medium">长度</span><span className="w-36 shrink-0 text-xs tabular-nums">{L} 帧 · {(L / info.fps).toFixed(2)} s</span>
          <Slider min={MIN_LEN} max={Math.max(maxLen, MIN_LEN + 1)} step={1} value={[L]} onValueChange={v => setLen(Array.isArray(v) ? v[0] : v)} /></div>
      </div>
      <Muted size="sm">视频一共 {info.frames} 帧。拖到上面反复播放的这一段看起来首尾能接上、动作幅度均匀为止，再点应用；{info.manual ? '现在用的是你手选的一段。' : `现在是自动选的：第 ${Math.round(info.start)} 帧起，长 ${Math.round(info.period)} 帧。`}</Muted>
      </> : <div className="grid min-h-0 flex-1 grid-cols-[8rem_minmax(0,1fr)] gap-3">
        <div className={cn(stack('sm'), 'min-h-0 overflow-y-auto')}>
          <div className="aspect-[3/4] w-full shrink-0 overflow-hidden rounded-md bg-stage">{atlas && <ExtractedFrame atlas={atlas} index={validFrames ? previewFrames[previewIndex % previewFrames.length] : frameEnd ?? frameStart ?? 0} />}</div>
          <Muted size="sm">{validFrames ? `${info.output_frames} 帧动画预览` : '双击固定首帧，单击选尾帧'}</Muted>
          <div className="text-xs tabular-nums">首帧 {frameStart === null ? '未固定' : frameStart + 1} · 尾帧 {frameStart === null || frameEnd === null ? '未选择' : frameEnd + 1}{frameStart !== null && frameEnd !== null && <div className="mt-1">间隔 {frameEnd - frameStart} 帧</div>}</div>
          <Muted size="sm">共 {info.frames} 帧，至少选 {MIN_LEN} 帧。{frameStart === null ? '单击查看，双击固定首帧。' : '单击调整尾帧，双击首帧取消固定。'}</Muted>
          {frameError && <p role="alert" className="text-sm text-destructive">{frameError}</p>}
        </div>
        {imageError ? <ErrorState title="视频帧读取失败" /> : !atlas ? <LoadingState label="正在拆分视频帧…" /> : <div className="grid min-h-0 auto-rows-max grid-cols-[repeat(auto-fill,minmax(6rem,1fr))] content-start items-start gap-1 overflow-y-auto" aria-label="视频全部帧">
          {Array.from({ length: info.frames }, (_, i) => {
            const endpoint = i === frameStart || (frameStart !== null && i === frameEnd)
            const selected = endpoint || (i >= (frameStart ?? Infinity) && i <= (frameEnd ?? -1))
            return <Press key={i} aria-label={`第 ${i + 1} 帧`} aria-pressed={selected} onClick={() => selectFrame(i)} onDoubleClick={() => toggleFirstFrame(i)}
              className="group relative aspect-[3/4] w-full min-w-0 overflow-hidden rounded bg-stage">
              <ExtractedFrame atlas={atlas} index={i} />
              {selected ? <Ring className={endpoint ? 'ring-4 ring-pass' : 'bg-pass/10 ring-pass/60'} /> : <Ring className="ring-transparent group-hover:ring-foreground/60" />}
              {endpoint && <span className="absolute right-1 top-1 z-20 rounded bg-pass px-1 text-xs font-semibold text-black">{i === frameStart ? '首帧' : '尾帧'}</span>}
              <span className="absolute bottom-0 left-0 rounded-tr bg-black/75 px-1 text-xs text-white">{i + 1}</span>
            </Press>
          })}
        </div>}
      </div>}
      {busy && (
        <div className={row('xs', { align: 'center' })} role="status" data-testid="loop-progress">
          <Spinner /><span className="text-xs">正在从视频重新转帧并跑检查… 已 {waited} 秒（一般 10–20 秒）</span>
        </div>
      )}
      <DialogFooter>
        {info.manual && <Button size="sm" variant="outline" disabled={busy} onClick={() => apply(null)}>恢复自动</Button>}
        <Button size="sm" variant="ghost" disabled={busy} onClick={onClose}>取消</Button>
        <Button size="sm" disabled={busy || (mode === 'frames' && imageError)} onClick={() => mode === 'frames' ? applyFrames() : apply({ start, period: L })}>{busy && <Spinner className="mr-1.5" />}应用</Button>
      </DialogFooter>
    </div>
  )
}
