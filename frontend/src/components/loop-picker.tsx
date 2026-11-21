// Hand pick of the loop: the automatic cycle finder is sometimes wrong, so the video is shown with a start and a length slider
// and plays only the chosen stretch over and over; "应用" cuts the frames again on exactly that stretch (no Flow points).
import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Slider } from '@/components/ui/slider'
import { Spinner } from '@/components/ui/spinner'
import { LoadingState, ErrorState } from '@/components/states'
import { Muted, row, stack } from '@/components/layout'
import { api } from '@/api'

const MIN_LEN = 8

export function LoopPickerDialog({ open, onClose, pid, cid, onApply }: {
  open: boolean; onClose: () => void; pid: string; cid: number
  /** null = back to the automatic pick */
  onApply: (pick: { start: number; period: number } | null) => Promise<unknown>
}) {
  const info = useQuery({ queryKey: ['loop-info', pid, cid], queryFn: () => api.loopInfo(pid, cid), enabled: open, staleTime: 0, gcTime: 0 })
  return (
    <Dialog open={open} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="max-w-xl sm:max-w-xl">
        <DialogHeader><DialogTitle>#{cid} 手动选循环段</DialogTitle></DialogHeader>
        {info.isPending && <LoadingState />}
        {info.isError && <ErrorState error={info.error} />}
        {info.data && <Picker pid={pid} info={info.data} onClose={onClose} onApply={onApply} />}
      </DialogContent>
    </Dialog>
  )
}

function Picker({ pid, info, onClose, onApply }: {
  pid: string; info: { generation_id: number; frames: number; fps: number; start: number; period: number; manual: boolean }
  onClose: () => void; onApply: (pick: { start: number; period: number } | null) => Promise<unknown>
}) {
  const last = Math.max(info.frames - 2, MIN_LEN + 1)
  const [start, setStart] = useState(Math.min(Math.max(Math.round(info.start), 0), last - MIN_LEN))
  const [len, setLen] = useState(Math.min(Math.max(Math.round(info.period) || 48, MIN_LEN), last))
  const [busy, setBusy] = useState(false)
  const ref = useRef<HTMLVideoElement>(null)
  const maxLen = Math.min(last, info.frames - 1 - start)
  const L = Math.min(len, maxLen)
  const t0 = start / info.fps, t1 = (start + L) / info.fps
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
  return (
    <div className={stack('sm')} data-testid="loop-picker">
      <video ref={ref} src={api.generationVideo(pid, info.generation_id)} muted loop={false} playsInline className="mx-auto max-h-72 rounded-md bg-stage" />
      <div className={stack('xs')}>
        <div className={row('sm', { align: 'center' })}><span className="w-12 text-xs font-medium">起点</span><span className="w-36 shrink-0 text-xs tabular-nums">第 {start} 帧 · {t0.toFixed(2)} s</span>
          <Slider min={0} max={last - MIN_LEN} step={1} value={[start]} onValueChange={v => setStart(Array.isArray(v) ? v[0] : v)} /></div>
        <div className={row('sm', { align: 'center' })}><span className="w-12 text-xs font-medium">长度</span><span className="w-36 shrink-0 text-xs tabular-nums">{L} 帧 · {(L / info.fps).toFixed(2)} s</span>
          <Slider min={MIN_LEN} max={Math.max(maxLen, MIN_LEN + 1)} step={1} value={[L]} onValueChange={v => setLen(Array.isArray(v) ? v[0] : v)} /></div>
      </div>
      <Muted size="sm">视频一共 {info.frames} 帧。拖到上面反复播放的这一段看起来首尾能接上、动作幅度均匀为止，再点应用；{info.manual ? '现在用的是你手选的一段。' : `现在是自动选的：第 ${Math.round(info.start)} 帧起，长 ${Math.round(info.period)} 帧。`}</Muted>
      {busy && (
        <div className={row('xs', { align: 'center' })} role="status" data-testid="loop-progress">
          <Spinner /><span className="text-xs">正在从视频重新转帧并跑检查… 已 {waited} 秒（一般 10–20 秒）</span>
        </div>
      )}
      <DialogFooter>
        {info.manual && <Button size="sm" variant="outline" disabled={busy} onClick={() => apply(null)}>恢复自动</Button>}
        <Button size="sm" variant="ghost" disabled={busy} onClick={onClose}>取消</Button>
        <Button size="sm" disabled={busy} onClick={() => apply({ start, period: L })}>{busy && <Spinner className="mr-1.5" />}应用</Button>
      </DialogFooter>
    </div>
  )
}
