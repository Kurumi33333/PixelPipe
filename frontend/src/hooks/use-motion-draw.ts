import { useState } from 'react'
import { useConfirm } from '@/components/confirm'
import { useDrawCount, useFlowImageOptions, type DrawSource } from '@/components/draw-controls'
import { useBulkDraw, useBulkDrawVideo, useStatus } from '@/queries'
import type { Cell, CharacterDetail, VideoResolution } from '@/api'

/** Single draws and batch previews use the same source, count and price. */
export function useMotionDraw(pid: string, ch: CharacterDetail, motions: Cell[], directions: Cell[], cell: Cell | null) {
  const bulk = useBulkDraw(pid)
  const [n, step] = useDrawCount('pixelpipe.cellDrawN')
  const [source, setSource] = useState<'video' | 'flow_image' | 'image'>(() => {
    try {
      const saved = localStorage.getItem('pp.motionSource')
      return saved === 'image' || saved === 'flow_image' ? saved : 'video'
    } catch { return 'video' }
  })
  const flowImage = source === 'flow_image' && !cell?.still && !!cell?.flow_image_guide
  const video = source === 'video'
  const needsSource = source === 'flow_image' && !flowImage && !cell?.still
  const confirmBatch = useConfirm()
  const changeSource = (v: DrawSource) => {
    const next = v === 'video' || v === 'flow_image' ? v : 'image'
    setSource(next)
    try { localStorage.setItem('pp.motionSource', next) } catch { /* not remembered */ }
  }
  const [vn, vstep] = useDrawCount('pixelpipe.videoDrawN', 1, 4)
  const [resolution, setResolution] = useState<VideoResolution>('360p')
  const [fn, fstep] = useDrawCount('pixelpipe.flowImageDrawN', 4, 4)
  const { data: status } = useStatus()
  const [flowImageOptions, setFlowImageOptions, modelAvailable] = useFlowImageOptions(status?.flow_image_catalog)
  const needsModel = source === 'flow_image' && !modelAvailable
  const [guide, setGuide] = useState(() => { try { return localStorage.getItem('pp.motionGuide') !== '0' } catch { return true } })   // draw with the pose-guide image + prompt line
  const changeGuide = (on: boolean) => { setGuide(on); try { localStorage.setItem('pp.motionGuide', on ? '1' : '0') } catch { /* not remembered */ } }
  const viaVideo = (c: Cell) => video && !c.still
  const canDraw = (c: Cell) => viaVideo(c) && (c.start ?? 'view') === 'view' ? ch.sheet_id != null : c.ready
  const drawable = (list: Cell[]) => list.filter(c => canDraw(c) && c.status !== 'approved' && c.pending_draws === 0)
  const vOpen = (list: Cell[]) => [...new Map(drawable(list).filter(viaVideo).map(c => [c.clip, c.spec_id])).values()]
  const iOpen = (list: Cell[]) => [...new Map(drawable(list)
    .filter(c => c.still || (source === 'flow_image' ? c.flow_image_guide && modelAvailable : !viaVideo(c)))
    .map(c => [c.still ? c.clip : c.spec_id, c.spec_id])).values()]
  // One Flow request per clip and sample, even when multiple directional cells need it.
  const bulkVideo = useBulkDrawVideo(pid)
  // Omni Flash 1.2, three seconds per grouped video.
  const perVideo = resolution === '720p' ? 9 : 3
  const singleCost = vn * perVideo
  const cost = (list: Cell[]) => vOpen(list).length * singleCost
  const affordable = (list: Cell[]) => status?.flow?.balance == null || cost(list) <= status.flow.balance
  const bulkBusy = bulkVideo.isPending || bulk.isPending
  const canRun = (list: Cell[]) => !bulkBusy && affordable(list) && (vOpen(list).length + iOpen(list).length > 0)
  const runLabel = (list: Cell[]) => {
    const v = vOpen(list).length, i = iOpen(list).length
    const poses = iOpen(list).filter(sid => list.some(c => c.spec_id === sid && c.still)).length
    const images = i - poses
    const parts = [v && `Flow 视频 · ${resolution} · ${v} 个动作 × ${vn} 段，约 ${cost(list)} 积分`,
      poses && `Codex · ${poses} 种姿势 × ${n} 组（三面）`, images && `${source === 'flow_image' ? 'Flow 生图 · ' + flowImageOptions.model : 'Codex'} · ${images} 格 × ${source === 'flow_image' ? fn : n} 张`].filter(Boolean)
    return parts.join('；') || '0 格'
  }
  const drawImages = (specs: number[]) => {
    const poses = specs.filter(sid => motions.some(c => c.spec_id === sid && c.still))
    const images = specs.filter(sid => !poses.includes(sid))
    if (poses.length) bulk.mutate({ specs: poses, n })
    if (images.length) bulk.mutate(source === 'flow_image' ? { specs: images, n: fn, engine: 'flow_image', flowImageOptions } : { specs: images, n, noGuide: !guide })
  }
  const run = async (list: Cell[], confirm: boolean) => {
    if (!canRun(list)) return
    if (confirm && !await confirmBatch({
      title: '批量生成可用动作？', description: runLabel(list), confirmLabel: '确认生成',
    })) return
    const vs = vOpen(list), is = iOpen(list)
    if (vs.length) bulkVideo.mutate({ specs: vs, n: vn, resolution })
    if (is.length) drawImages(is)
  }

  const vid = cell != null && viaVideo(cell)
  const grouped = vid || !!cell?.still
  const lowBalance = vid && status?.flow?.balance != null && singleCost > status.flow.balance
  const imageMode = source === 'flow_image' && !cell?.still
  const blocked = needsSource ? '此动作不支持 Flow 生图，请选择引擎'
    : needsModel && !cell?.still ? '模型不可用，请重新选择'
    : lowBalance ? `余额不足，需约 ${singleCost} 积分`
    : grouped && cell?.pending_draws ? '已在队列中' : null

  const disabled = !cell || !!blocked || !canDraw(cell)
  const onDraw = () => {
    if (!cell || disabled || bulkBusy) return
    if (vid) bulkVideo.mutate({ specs: [cell.spec_id], n: vn, resolution })
    else drawImages([cell.spec_id])
  }
  const batch = (list: Cell[], confirm = false) => ({
    label: runLabel(list), disabled: !canRun(list), lowBalance: !affordable(list),
    submit: () => run(list, confirm),
  })
  const otherDirections = !grouped && iOpen(directions).some(id => id !== cell?.spec_id)
  return {
    vid, flowImage, needsSource, source, changeSource, resolution, setResolution, guide, changeGuide,
    flowImageOptions, setFlowImageOptions, status, singleCost, blocked, ready: !!cell && canDraw(cell),
    all: batch(motions, true), others: otherDirections ? batch(directions) : null,
    controls: {
      n: vid ? vn : imageMode ? fn : n, step: vid ? vstep : imageMode ? fstep : step,
      unit: vid ? '段' : cell?.still ? '组' : '张', max: vid || imageMode ? 4 : 8,
      disabled, busy: bulkBusy, onDraw,
    },
  }
}
