import { ArrowLeftIcon, ArrowRightIcon, CheckIcon, FlipHorizontalIcon, RulerIcon, Grid3x3Icon, ImageIcon, PencilIcon, RepeatIcon, RotateCwIcon } from 'lucide-react'
import { useEffect, useMemo, useRef, useState } from 'react'
import { VideoChip } from '@/components/video-preview'
import { row, stack } from '@/components/layout'
import { Branchable, branchFrom } from '@/components/branching'
import { EditPanel } from '@/components/edit-change'
import { OriginButton } from '@/components/origin-button'
import { AdjustMenu, CandidateBar, Ring, STAGE_TILE } from '@/components/tile'
import { DeleteOne } from '@/components/delete-rejected'
import { SizeCompareDialog } from '@/components/size-compare'
import { LoopPickerDialog } from '@/components/loop-picker'
import { ImageZoom } from '@/components/image-zoom'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { DropdownMenuGroup, DropdownMenuItem } from '@/components/ui/dropdown-menu'
import { Spinner } from '@/components/ui/spinner'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { cn } from '@/lib/utils'
import { api, ENGINE_LABEL, GATE_LABEL, type Candidate, type Verdict } from './api'
import { GateIssues, VERDICT_TEXT, VerdictBadge } from './common'
import { notify } from '@/lib/notify'
import { PixelPlayer, frameBust, useFrames, useFramesById, STAGE_FIGURE, opaqueBox, type Stage } from './pixel'
import { ScaleControls } from './PixelEditPage'
import { EMPTY_EDIT, applyEdit, frameH, frameW, isEmptyEdit, rebaseMarks } from './frameEdit'
import { useSpecMutations } from './queries'

export function CandidateTile({ pid, cand, refView, onDelete, deleting, ms, tags, m, onEdit, editing, onToggleEdit, onCloseEdit, playing = true }: {
  playing?: boolean
  pid: string; refView: { id: number; rev?: number | string } | null; cand: Candidate; onDelete?: () => void; deleting?: boolean; editing: boolean; onToggleEdit: () => void; onCloseEdit: () => void; ms: number; tags: string[]; m: ReturnType<typeof useSpecMutations>; onEdit: () => void
}) {
  const shown = useFrames(pid, cand, frameBust(cand))
  const [comparing, setComparing] = useState(false)
  // quick size fix (the playtest step's 胖瘦 / 高矮 / 左右移动, here on the candidate): the same edit on every frame, kept in the candidate's per-frame edits
  const [fix, setFix] = useState<{ sw: number; sh: number; dx: number } | null>(null)
  const orig = useFrames(pid, fix ? cand : null, `${frameBust(cand)}-ed`, cand.edits ? 'frames_orig' : 'frames')   // the untouched frames: loaded only while the panel is open
  const fixEdits = useMemo(() => {
    if (!fix || !orig.length) return null
    const w = frameW(orig[0]), h = frameH(orig[0])
    const out: Record<string, typeof EMPTY_EDIT> = {}
    orig.forEach((_, i) => {
      const had = cand.edits?.[String(i + 1)] ?? EMPTY_EDIT
      const next = rebaseMarks(had, { ...had, sw: fix.sw, sh: fix.sh, dx: fix.dx }, w, h)
      if (next.sw === 100) delete next.sw
      if (next.sh === 100) delete next.sh
      if (!isEmptyEdit(next)) out[String(i + 1)] = next
    })
    return out
  }, [fix, orig, cand.edits])
  const frames = useMemo(() => (fixEdits ? orig.map((f, i) => applyEdit(f, fixEdits[String(i + 1)])) : shown), [fixEdits, orig, shown])
  const openFix = () => { const e = cand.edits?.['1']; setFix({ sw: e?.sw ?? 100, sh: e?.sh ?? 100, dx: e?.dx ?? 0 }) }
  const saveFix = () => {
    if (!fixEdits || !cand.play_order) return
    m.setOrder.mutate({ cid: cand.id, order: cand.play_order, durations: cand.play_ms ?? undefined, edits: Object.keys(fixEdits).length ? fixEdits : cand.edits ? {} : undefined }, { onSuccess: () => { setFix(null); setComparing(false) } })
  }
  const mirrored = shown.length > 0 && shown.every((_, i) => cand.edits?.[String(i + 1)]?.flip)
  const mirrorFrames = () => {
    if (!cand.play_order || !shown.length) return
    const edits: NonNullable<Candidate['edits']> = {}
    shown.forEach((frame, i) => {
      const key = String(i + 1)
      const previous = cand.edits?.[key] ?? EMPTY_EDIT
      const width = frameW(frame)
      const next = {
        ...previous, flip: !previous.flip, dx: -previous.dx,
        erase: previous.erase.map(([x, y]): [number, number] => [width - 1 - x, y]),
        paint: previous.paint?.map(([x, y, color]): [number, number, string] => [width - 1 - x, y, color]),
      }
      if (!isEmptyEdit(next)) edits[key] = next
    })
    m.setOrder.mutate({ cid: cand.id, order: cand.play_order, durations: cand.play_ms ?? undefined, edits })
  }
  const refFrames = useFramesById(pid, refView ? refView.id : null, 1, String(refView?.rev ?? ''))
  const stage = useMemo<Stage>(() => ({ ...STAGE_FIGURE, mark: refFrames[0] ? opaqueBox(refFrames[0])?.height : undefined }), [refFrames])
  // one click: scale the whole clip in proportion so its tallest frame is as tall as the reference (the same two numbers the dialog's summary compares)
  const tallest = (fs: typeof frames) => Math.max(0, ...fs.map(f => opaqueBox(f)?.height ?? 0))
  const refH = useMemo(() => tallest(refFrames), [refFrames])
  const curH = useMemo(() => tallest(frames), [frames])
  const fitToRef = () => setFix(f => {
    if (!f || !refH || !curH) return f
    const k = refH / curH
    const cl = (v: number) => Math.min(150, Math.max(50, Math.round(v)))
    return { ...f, sw: cl(f.sw * k), sh: cl(f.sh * k) }
  })
  const [rejecting, setRejecting] = useState(false)
  const [reasons, setReasons] = useState<string[]>([])
  const [picking, setPicking] = useState(false)   // the hand loop picker
  const [showRaw, setShowRaw] = useState(false)
  const imageEngine = cand.engine && cand.engine !== 'video' ? ENGINE_LABEL[cand.engine] : null
  const openRaw = () => setShowRaw(true)
  const reprocessing = !!cand.busy || m.reprocess.isPending || m.setLoop.isPending   // the conversion runs in the backend and its state is in the database: it survives a reload
  const wasBusy = useRef(false)
  useEffect(() => {
    if (wasBusy.current && !cand.busy) (cand.report?.overall === 'fail' || cand.status === 'error' ? notify.warn : notify.ok)(`#${cand.id} 转换完成`, cand.status === 'error' ? '转换出错，看卡片上的提示。' : cand.report?.overall === 'fail' ? '还有没通过的检查，看卡片下面的标签。' : '帧和检查结果都已更新。')
    wasBusy.current = !!cand.busy
  }, [cand.busy, cand.id, cand.report, cand.status])
  const r = cand.report
  const failed = cand.status === 'error'
  const processing = !r && !failed
  const approved = cand.status === 'approved'
  const pendingDecision = reprocessing || m.approve.isPending || m.reject.isPending || m.setOrder.isPending
  const rows = cand.origin?.rows_total ?? 0
  const missing = cand.origin?.missing_rows ?? []
  const redraw = rows > 1 && <DropdownMenuGroup data-testid="redraw-rows">
    {Array.from({ length: rows }, (_, i) => (
      <DropdownMenuItem key={i} disabled={m.redrawRow.isPending} title="只重画这一排，其余保留，生成新候选"
        onClick={() => m.redrawRow.mutate({ cid: cand.id, row: i })}>
        <RotateCwIcon />重画第 {i + 1} 排{missing.includes(i) && '（缺失）'}
      </DropdownMenuItem>
    ))}
  </DropdownMenuGroup>
  return (
    <Branchable open={editing} data-testid="candidate-tile" data-status={cand.status}
      panel={<EditPanel title={`在 #${cand.id} 上继续`} placeholder="想改哪一处？如：腰带换成红色" hint="只以这一张为参考，重画会消耗生成额度。" busy={m.drawEdits.isPending}
        onSubmit={change => m.drawEdits.mutateAsync({ cid: cand.id, change, n: 2 })} onClose={onCloseEdit} />}>
      <CandidateBar>
        <div className={row('xs', { align: 'center' })}>
          <span className="text-xs tabular-nums text-muted-foreground">#{cand.id}</span>
          <OriginButton origin={cand.origin} title={`候选 #${cand.id}`} />
          {cand.engine === 'video'
            ? <VideoChip pid={pid} gid={cand.generation_id} title={`候选 #${cand.id}`} />
            : <Button size="xs" variant="ghost" onClick={openRaw} data-testid="engine-badge" title="查看原始返图"
              aria-label={`${imageEngine ?? '图片'} · 查看原始返图`}><ImageIcon />{imageEngine ?? '原图'}</Button>}
        </div>
        {r?.overall && <VerdictBadge v={r.overall}>{VERDICT_TEXT[r.overall]}</VerdictBadge>}
      </CandidateBar>
      <div {...branchFrom(cand.id)} className={cn(STAGE_TILE, cand.status === 'rejected' && 'opacity-40')}>
        {processing && <span className="flex items-center text-xs text-white/60"><Spinner className="mr-1.5" />转换中</span>}
        {failed && <span className="px-3 text-center text-xs text-white/70">{r?.error || '转换失败'}</span>}
        {!processing && !failed && cand.play_order && <PixelPlayer playing={playing} frames={frames} order={cand.play_order} ms={ms} durations={cand.play_ms} zoom={3} stage={stage} className="absolute inset-0 size-full object-contain p-1.5" />}
        {reprocessing && <span className="absolute inset-0 flex items-center justify-center bg-black/55 text-xs text-white"><Spinner className="mr-1.5" />{cand.engine === 'video' ? '正在从视频重新转帧…' : '正在重新转像素…'}</span>}
        {approved && <Ring className="ring-pass" />}
      </div>
      {!processing && <CandidateBar>
        <AdjustMenu disabled={pendingDecision} editing={editing} onToggleEdit={failed ? undefined : onToggleEdit} redraw={redraw}>
          {!failed && <>
            <DropdownMenuItem onClick={() => { setComparing(true); if (cand.play_order) openFix() }}>
              <RulerIcon />对比尺寸与调整
            </DropdownMenuItem>
            <DropdownMenuItem onClick={onEdit}><PencilIcon />帧序</DropdownMenuItem>
            <DropdownMenuItem disabled={!shown.length || !cand.play_order || comparing} onClick={mirrorFrames}>
              <FlipHorizontalIcon />{mirrored ? '取消水平镜像' : '水平镜像'}
            </DropdownMenuItem>
            {cand.engine === 'video' && <DropdownMenuItem onClick={() => setPicking(true)}><RepeatIcon />手动选循环段</DropdownMenuItem>}
          </>}
          <DropdownMenuItem onClick={() => m.reprocess.mutate(cand.id)}>
            <Grid3x3Icon />{cand.engine === 'video' ? '从原视频重新转帧' : '从原图重新转像素'}
          </DropdownMenuItem>
        </AdjustMenu>
        <div className={row('xs', { align: 'center' })}>
          {cand.status === 'rejected'
            ? onDelete && <DeleteOne label={` #${cand.id}`} busy={!!deleting || pendingDecision} onConfirm={onDelete} />
            : <Button size="sm" variant="ghost" disabled={pendingDecision} data-review-action="reject" aria-label={`淘汰 #${cand.id}`} onClick={() => setRejecting(true)}>淘汰</Button>}
          {!failed && (approved
            ? <span className={cn(row('xs', { align: 'center' }), 'text-xs text-pass')}><CheckIcon className="size-3.5" />已采用</span>
            : <Button size="sm" data-review-action="approve" disabled={pendingDecision} onClick={() => m.approve.mutate(cand.id)}><CheckIcon />采用</Button>)}
        </div>
      </CandidateBar>}
      {missing.length > 0 && <span className="text-xs text-fail">缺少第 {missing.map(i => i + 1).join('、')} 排，可在调整中重画</span>}
      <Dialog open={rejecting} onOpenChange={setRejecting}>
        <DialogContent>
          <DialogHeader><DialogTitle>淘汰候选 #{cand.id}？</DialogTitle></DialogHeader>
          {tags.length > 0 && <>
            <span className="text-sm text-muted-foreground">淘汰原因（可选）</span>
            <ToggleGroup multiple variant="outline" size="sm" spacing={1} value={reasons} onValueChange={v => setReasons(v as string[])} className="flex-wrap" aria-label="淘汰原因">
              {tags.map(t => <ToggleGroupItem key={t} value={t}>{t}</ToggleGroupItem>)}
            </ToggleGroup>
          </>}
          <DialogFooter>
            <Button variant="outline" onClick={() => setRejecting(false)}>取消</Button>
            <Button variant="destructive" disabled={pendingDecision} onClick={() => m.reject.mutate({ cid: cand.id, reasons }, { onSuccess: () => setRejecting(false) })}>确认淘汰</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
      {r?.overall && (
        <div className={row('xs', { wrap: true, align: 'center' })}>
          {r.gates && Object.entries(r.gates).filter(([, g]) => g.verdict !== 'pass' && g.verdict !== 'skip').map(([k, g]) => (
            <VerdictBadge key={k} v={g.verdict as Verdict} detail={JSON.stringify(g, null, 1)}>{GATE_LABEL[k] ?? k}</VerdictBadge>
          ))}
          <PassedGates gates={r.gates} />
        </div>
      )}
      <GateIssues report={r} />
      {showRaw && <ImageZoom zoom={{ src: api.file(pid, cand.id, 'raw.png'), title: `候选 #${cand.id} · 原始返图` }} onClose={() => setShowRaw(false)} />}
      {cand.engine === 'video' && <LoopPickerDialog open={picking} onClose={() => setPicking(false)} pid={pid} cid={cand.id} onApply={pick => m.setLoop.mutateAsync({ cid: cand.id, pick })} />}
      <SizeCompareDialog open={comparing} onClose={() => { setComparing(false); setFix(null) }} title={`#${cand.id} 和采用的参考图比大小`} band={(r?.gates?.G6_size?.band as [number, number] | undefined) ?? null}
        items={[{ label: '参考', frames: refFrames, color: '#7dd3fc' }, { label: `#${cand.id}`, frames, order: cand.play_order ?? undefined, ms, color: '#fbbf24' }].filter(i => i.frames.length)}
        footer={fix && (
          <div className={stack('xs')} data-testid="quick-fix">
            <ScaleControls sw={fix.sw} sh={fix.sh} label="胖瘦 / 高矮（所有帧一起，上面的图同步变化）" onChange={(k, v) => setFix(f => f && { ...f, [k]: v })} onChangePair={(sw, sh) => setFix(f => f && { ...f, sw, sh })} />
            <div className={row('xs', { align: 'center' })}>
              <span className="text-xs font-medium">左右移动</span>
              <Button size="icon-sm" variant="secondary" aria-label="左移 1 像素" onClick={() => setFix(f => f && { ...f, dx: Math.max(-40, f.dx - 1) })}><ArrowLeftIcon /></Button>
              <span className="w-16 text-center text-xs tabular-nums">{fix.dx > 0 ? '右' : fix.dx < 0 ? '左' : ''} {Math.abs(fix.dx)} px</span>
              <Button size="icon-sm" variant="secondary" aria-label="右移 1 像素" onClick={() => setFix(f => f && { ...f, dx: Math.min(40, f.dx + 1) })}><ArrowRightIcon /></Button>
              <Button size="sm" variant="outline" className="ml-auto" disabled={!refH || !curH || Math.abs(refH / curH - 1) < .02} onClick={fitToRef}
                title="宽和高一起按同一个比例缩，让最高的一帧和参考一样高">拉回参考高度</Button>
            </div>
          </div>
        )}
        actions={fix && <>
          <Button size="sm" variant="ghost" onClick={() => { setComparing(false); setFix(null) }}>取消</Button>
          <Button size="sm" disabled={!fixEdits || m.setOrder.isPending} onClick={saveFix}>{m.setOrder.isPending && <Spinner className="mr-1.5" />}保存</Button>
        </>} />
      {cand.reject_reasons?.length ? <p className="text-[11px] text-fail">淘汰原因：{cand.reject_reasons.join('、')}</p> : null}
    </Branchable>
  )
}

/** The checks that passed, folded into one chip ("11 项通过"); a click lists them so nothing is hidden for good. */
function PassedGates({ gates }: { gates?: Record<string, { verdict: string }> }) {
  const [open, setOpen] = useState(false)
  const ok = Object.entries(gates ?? {}).filter(([, g]) => g.verdict === 'pass')
  if (!ok.length) return null
  return (
    <>
      <Button size="xs" variant="ghost" className="text-pass" aria-expanded={open} onClick={() => setOpen(o => !o)} title="点开看通过了哪些">{ok.length} 项通过{open ? ' ▴' : ' ▾'}</Button>
      {open && ok.map(([k, g]) => <VerdictBadge key={k} v={g.verdict as Verdict}>{GATE_LABEL[k] ?? k}</VerdictBadge>)}
    </>
  )
}
