// Server state via TanStack Query. Query keys are always scoped by project id.
import { useState } from 'react'
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from '@/components/ui/toast'
import { api, ENGINE_LABEL, GATE_LABEL, type AnimationPayload, type Candidate, type Engine, type PurgeScope, type RosterEntry, type RosterProposal, type Status } from './api'
import { setUndo } from './undo'

export const qk = {
  status: ['status'] as const,
  projects: ['projects'] as const,
  project: (pid: string) => ['project', pid] as const,
  characters: (pid: string) => ['project', pid, 'characters'] as const,
  specs: (pid: string) => ['project', pid, 'specs'] as const,
  spec: (pid: string, sid: number) => ['project', pid, 'spec', sid] as const,
  candidates: (pid: string, sid: number) => ['project', pid, 'spec', sid, 'candidates'] as const,
  generations: (pid: string) => ['project', pid, 'generations'] as const,
}

export function errorText(e: unknown) {
  return e instanceof Error ? e.message : String(e)
}

function onError(e: unknown) {
  toast.add({ title: '操作失败', description: errorText(e), type: 'error' })
}

// --- queries ------------------------------------------------------------------------
export const useStatus = () => useQuery({ queryKey: qk.status, queryFn: api.status, refetchInterval: 2000 })
export const useProjects = () => useQuery({ queryKey: qk.projects, queryFn: api.projects })
export function useArtStyle(pid: string) {
  const qc = useQueryClient()
  const style = useQuery({ queryKey: ['project', pid, 'art-style'], queryFn: () => api.artStyle(pid) })
  const analyze = useMutation({ mutationFn: () => api.analyzeArtStyle(pid), onSuccess: d => qc.setQueryData(['project', pid, 'art-style'], d), onError })
  return { style: style.data, loading: style.isLoading, analyze }
}

export const useProject = (pid: string) => useQuery({ queryKey: qk.project(pid), queryFn: () => api.project(pid) })
/** Characters with matrix progress; polled while any of them has draws in flight. */
export const useCharacters = (pid: string) =>
  useQuery({
    queryKey: qk.characters(pid),
    queryFn: () => api.characters(pid),
    refetchInterval: q => (q.state.data?.some(c => c.progress.drawing > 0) ? 3000 : false),
  })
export const useTemplates = (pid: string) => useQuery({ queryKey: ['project', pid, 'templates'], queryFn: () => api.templates(pid) })

/** One character's asset matrix; polled while draws or conversions are running. */
export const useCharacter = (pid: string, cid: string) =>
  useQuery({
    queryKey: ['project', pid, 'character', cid],
    queryFn: () => api.character(pid, cid),
    enabled: !!cid,
    refetchInterval: q => (q.state.data?.cells.some(c => c.status === 'drawing') || q.state.data?.sheets.some(s => s.status === 'queued' || s.status === 'running') ? 2000 : false),
  })

/** The drawn four-view rows of a character; polled while a row is being drawn or cut. */
export const useViewSets = (pid: string, cid: string, drawing: boolean) =>
  useQuery({
    queryKey: ['project', pid, 'character', cid, 'view-sets'],
    queryFn: () => api.viewSets(pid, cid),
    refetchInterval: q => (drawing || q.state.data?.some(s => Object.values(s.views).some(c => c.report == null)) ? 2000 : false),
  })

/** Review inbox across characters. */
export const useReview = (pid: string) =>
  useQuery({ queryKey: ['project', pid, 'review'], queryFn: () => api.review(pid), refetchInterval: 5000 })

export function useCharacterMutations(pid: string, cid: string) {
  const qc = useQueryClient()
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', pid] })
  const updateBible = useMutation({
    mutationFn: (v: { fields: Parameters<typeof api.updateBible>[2]; confirm: boolean }) => api.updateBible(pid, cid, v.fields, v.confirm),
    onSuccess: (_d, v) => { refresh(); toast.add({ title: v.confirm ? '设定已确认' : '设定已保存', type: 'success' }) },
    onError,
  })
  const drawSheets = useMutation({
    mutationFn: (v: { n: number; engine: Exclude<Engine, 'video'> }) => api.drawSheets(pid, cid, v.n, v.engine),
    onSuccess: r => { refresh(); toast.add({ title: `已加入队列：${r.sheets.length} 张设定集`, description: `${ENGINE_LABEL[currentEngine()]} · 每张约 ${currentEngine() === 'nanobanana' ? '2–3' : '1'} 分钟`, type: 'success' }) },
    onError,
  })
  const queued = (r: { sheets: number[] }, what: string) => { refresh(); toast.add({ title: `已加入队列：${r.sheets.length} 张${what}`, description: '全新会话，不带之前的上下文', type: 'success' }) }
  const drawVariants = useMutation({ mutationFn: (v: { sid: number; n: number }) => api.drawSheetVariants(pid, cid, v.sid, v.n, currentEngine()), onSuccess: r => queued(r, '变体'), onError })
  const drawEdits = useMutation({ mutationFn: (v: { sid: number; change: string; n: number }) => api.drawSheetEdits(pid, cid, v.sid, v.change, v.n, currentEngine()), onSuccess: r => queued(r, '修改稿'), onError })
  const approveSheet = useMutation({
    mutationFn: (sid: number) => api.approveSheet(pid, cid, sid),
    onSuccess: () => { refresh(); toast.add({ title: '设定集已定稿', description: '接下来画四面，再以四面为参考画动作', type: 'success' }) },
    onError,
  })
  const rejectSheet = useMutation({ mutationFn: (sid: number) => api.rejectSheet(pid, cid, sid), onSuccess: refresh, onError })
  const approveSet = useMutation({
    mutationFn: (candidate: number) => api.approveSet(pid, candidate),
    onSuccess: () => { refresh(); toast.add({ title: '四面已采用', description: '各方向的动作现在可以抽了', type: 'success' }) },
    onError,
  })
  return { updateBible, drawSheets, drawVariants, drawEdits, approveSheet, rejectSheet, approveSet }
}

/** What a fresh design-sheet draw would send now (follows the look and the typed prompts). */
export const useSheetPrompt = (pid: string, ch: { id: string; bible: unknown }) =>
  useQuery({ queryKey: ['project', pid, 'sheet-prompt', ch.id, JSON.stringify(ch.bible)], queryFn: () => api.sheetPrompt(pid, ch.id), placeholderData: keepPreviousData })

export const usePromptBook = (pid: string, cid: string) =>
  useQuery({ queryKey: ['project', pid, 'prompt-book', cid], queryFn: () => api.promptBook(pid, cid), enabled: !!cid })
export const usePromptPreview = (pid: string, cid: string, key: string, noGuide: boolean) =>
  useQuery({ queryKey: ['project', pid, 'prompt-book', cid, key, noGuide], queryFn: () => api.promptPreview(pid, cid, key, noGuide), enabled: !!cid && !!key, placeholderData: keepPreviousData })

export const useWorld = (pid: string) => useQuery({ queryKey: ['project', pid, 'world'], queryFn: () => api.world(pid) })
/** The asset roster; polled while design sheets are being drawn. */
export const useRoster = (pid: string) => useQuery({ queryKey: ['project', pid, 'roster'], queryFn: () => api.roster(pid),
  refetchInterval: q => (q.state.data?.some(e => e.sheets.some(s => s.status === 'queued' || s.status === 'running')) ? 3000 : false) })

export const useRosterOrphans = (pid: string) => useQuery({ queryKey: ['project', pid, 'roster-orphans'], queryFn: () => api.rosterOrphans(pid) })
export const useRosterProposals = (pid: string) => useQuery({ queryKey: ['project', pid, 'roster-proposals'], queryFn: () => api.rosterProposals(pid) })
export const useRosterCatalog = (pid: string, on: boolean) => useQuery({ queryKey: ['project', pid, 'roster-catalog'], queryFn: () => api.rosterCatalog(pid), enabled: on })

export function useWorldMutations(pid: string) {
  const qc = useQueryClient()
  const set = (d: unknown) => qc.setQueryData(['project', pid, 'world'], d)
  return {
    save: useMutation({ mutationFn: (text: string) => api.saveWorld(pid, text), onSuccess: set, onError }),
    addDoc: useMutation({ mutationFn: (v: { name: string; data: string }) => api.addWorldDoc(pid, v.name, v.data), onSuccess: set, onError }),
    removeDoc: useMutation({ mutationFn: (name: string) => api.deleteWorldDoc(pid, name), onSuccess: set, onError }),
  }
}

export function useRosterMutations(pid: string) {
  const qc = useQueryClient()
  const setRoster = (d: RosterEntry[]) => qc.setQueryData(['project', pid, 'roster'], d)
  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['project', pid, 'roster'] })
    qc.invalidateQueries({ queryKey: ['project', pid, 'roster-orphans'] })
    qc.invalidateQueries({ queryKey: qk.characters(pid) })
  }
  return {
    plan: useMutation({ mutationFn: (v: { mode: RosterProposal['kind']; request?: string; ids?: string[] }) => api.planRoster(pid, v.mode, v.request, v.ids),
      onSuccess: () => qc.invalidateQueries({ queryKey: ['project', pid, 'roster-proposals'] }), onError }),
    decide: useMutation({ mutationFn: (v: { id: number; action: 'apply' | 'reject' | 'rollback' }) => api.decideProposal(pid, v.id, v.action),
      onSuccess: () => { refresh(); for (const k of ['roster-proposals', 'roster-catalog', 'world']) qc.invalidateQueries({ queryKey: ['project', pid, k] }) }, onError }),
    patch: useMutation({ mutationFn: (v: { id: string; fields: Parameters<typeof api.patchRoster>[2] }) => api.patchRoster(pid, v.id, v.fields), onSuccess: setRoster, onError }),
    build: useMutation({ mutationFn: (v: { ids: string[]; confirm: boolean }) => api.buildRoster(pid, v.ids, v.confirm), onSuccess: refresh, onError }),
  }
}

export const useSpecs = (pid: string) => useQuery({ queryKey: qk.specs(pid), queryFn: () => api.specs(pid) })
export const useSpec = (pid: string, sid: number) => useQuery({ queryKey: qk.spec(pid, sid), queryFn: () => api.spec(pid, sid) })

/** Generations, polled only while some are still queued or running. */
export const useGenerations = (pid: string) =>
  useQuery({
    queryKey: qk.generations(pid),
    queryFn: () => api.generations(pid),
    refetchInterval: q => (q.state.data?.some(g => g.status === 'queued' || g.status === 'running') ? 2000 : false),
  })

/** Candidates of a spec; poll while conversions are in flight or draws are pending. */
export function useCandidates(pid: string, sid: number, drawing: boolean) {
  return useQuery({
    queryKey: qk.candidates(pid, sid),
    queryFn: () => api.candidates(pid, sid),
    refetchInterval: q => (drawing || q.state.data?.some(c => c.report == null) ? 2000 : false),
  })
}

// --- mutations ----------------------------------------------------------------------
export function useProjectMutations(pid: string) {
  const qc = useQueryClient()
  const invalidateProject = () => qc.invalidateQueries({ queryKey: ['project', pid] })

  const syncCharacters = useMutation({
    mutationFn: () => api.syncCharacters(pid),
    onSuccess: chars => { invalidateProject(); toast.add({ title: `已同步 ${chars.length} 个角色`, type: 'success' }) },
    onError,
  })
  const createSpec = useMutation({
    mutationFn: (v: { character_id: string; clip: string; direction: string }) => api.createSpec(pid, v.character_id, v.clip, v.direction),
    onSuccess: invalidateProject,
    onError,
  })
  const exportUnity = useMutation({
    mutationFn: (dir: string) => api.exportUnity(pid, dir),
    onSuccess: r => toast.add({ title: `已导出 ${r.written.length} 个片段`, description: r.skipped.length ? `跳过 ${r.skipped.length} 个非工作台格式的资产` : undefined, type: 'success' }),
    onError,
  })
  const clearLibrary = useMutation({
    mutationFn: (roster: boolean) => api.clearLibrary(pid, roster),
    onSuccess: r => {
      qc.invalidateQueries({ queryKey: ['project', pid] })
      toast.add({ title: `已清空资产库（${r.files} 个文件）`, description: `备份：${r.backup}`, type: 'success' })
    },
    onError,
  })
  return { syncCharacters, createSpec, exportUnity, clearLibrary }
}

export function useSpecMutations(pid: string, sid: number, opts: { onAdopted?: () => void } = {}) {
  const qc = useQueryClient()
  // Candidates, specs, matrices, progress and the review inbox all live under ['project', pid].
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', pid] })
  // Optimistically patch one candidate in the wall, then refetch.
  const patch = (cid: number, fn: (c: Candidate) => Candidate) =>
    qc.setQueryData<Candidate[]>(qk.candidates(pid, sid), old => old?.map(c => (c.id === cid ? fn(c) : c)))

  const draw = useMutation({
    mutationFn: ({ n, engine }: { n: number; engine: Engine }) => api.draw(pid, sid, n, engine),
    onSuccess: (r, v) => { refresh(); toast.add({ title: `已加入队列：${r.generations.length} 张（${ENGINE_LABEL[v.engine]}）`, description: v.engine === 'nanobanana' ? '每张约 2–3 分钟，完成后会出现在候选墙上' : '每张约 1 分钟，完成后会出现在候选墙上', type: 'success' }) },
    onError,
  })
  const setOrder = useMutation({
    mutationFn: ({ cid, ...p }: { cid: number } & AnimationPayload) => api.setOrder(pid, cid, p),
    onMutate: v => patch(v.cid, c => ({ ...c, play_order: v.order, play_ms: v.durations ?? c.play_ms })),
    onSuccess: () => { refresh(); toast.add({ title: '动画已保存', type: 'success' }) },
    onError: e => { refresh(); onError(e) },
  })
  const drawEdits = useMutation({
    mutationFn: (v: { cid: number; change: string; n: number; engine: Engine }) => api.drawCandidateEdits(pid, v.cid, v.change, v.n, v.engine),
    onSuccess: r => { refresh(); toast.add({ title: `已加入队列：${r.generations.length} 张修改稿`, description: '以这张图为参考，只改你说的一处', type: 'success' }) },
    onError,
  })
  const redrawRow = useMutation({
    mutationFn: (v: { cid: number; row: number; engine: Engine }) => api.redrawRow(pid, v.cid, v.row, 1, v.engine),
    onSuccess: (_r, v) => { refresh(); toast.add({ title: `已加入队列：重画第 ${v.row + 1} 排`, description: '其余几排保留，完成后是一张新候选', type: 'success' }) },
    onError,
  })
  const unreject = useMutation({ mutationFn: (cid: number) => api.unreject(pid, cid), onSettled: refresh, onError })
  const unapprove = useMutation({
    mutationFn: (v: { cid: number; restore?: number }) => api.unapprove(pid, v.cid, v.restore),
    onSuccess: () => { refresh(); toast.add({ title: '已撤销采用', type: 'success' }) },
    onError,
  })
  const withUndo = (title: string, undo: () => void, description?: string) => {
    setUndo(undo)
    toast.add({ title, description, type: 'success', actionProps: { children: '撤销 (U)', onClick: () => { setUndo(null); undo() } } })
  }
  const reject = useMutation({
    mutationFn: (v: { cid: number; reasons: string[]; quiet?: boolean }) => api.reject(pid, v.cid, v.reasons),
    onMutate: v => patch(v.cid, c => ({ ...c, status: 'rejected', reject_reasons: v.reasons })),
    onSuccess: (_d, v) => { if (!v.quiet) withUndo(`已淘汰 #${v.cid}`, () => unreject.mutate(v.cid)) },
    onSettled: refresh,
    onError,
  })
  // A failed blocking gate (background / layout / gait) refuses the adoption; the person is the judge, so the toast offers to adopt anyway.
  const approve = useMutation({
    mutationFn: (v: number | { cid: number; force: boolean }) => typeof v === 'number' ? api.approve(pid, v) : api.approve(pid, v.cid, v.force),
    onSuccess: (r, v) => {
      const cid = typeof v === 'number' ? v : v.cid
      refresh()
      withUndo('已采用并晋升', () => unapprove.mutate({ cid, restore: r.replaced[0] }), r.path)
      opts.onAdopted?.()
    },
    onError: (e, v) => {
      const text = errorText(e)
      if (typeof v !== 'number' || !text.includes('force=True')) return onError(e)
      const gates = Object.keys(GATE_LABEL).filter(k => text.includes(`${k}:`)).map(k => GATE_LABEL[k]).join('、')
      toast.add({ title: `#${v} 没过硬性检查：${gates || '未知'}`, description: '一般说明动作坏了。你看过觉得没问题，可以照样采用。', type: 'warning',
        actionProps: { children: '仍然采用', onClick: () => approve.mutate({ cid: v, force: true }) } })
    },
  })
  const reprocess = useMutation({
    mutationFn: (cid: number) => api.reprocess(pid, cid),
    onSuccess: (c, cid) => toast.add({ title: `#${cid} 已重新转像素`, type: c.report?.overall === 'fail' ? 'warning' : 'success',
      description: c.report?.overall === 'fail' ? '还有没通过的检查，看卡片下面的标签。' : '帧和检查结果都已更新。' }),
    onSettled: refresh, onError,
  })
  return { draw, drawEdits, redrawRow, setOrder, reject, approve, reprocess, unreject, unapprove, withUndo }
}

export function useCreateProject() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (v: { id: string; name: string }) => api.createProject(v.id, v.name),
    onSuccess: () => qc.invalidateQueries({ queryKey: qk.projects }),
    onError,
  })
}

/** The engine every quick draw uses (localStorage pp.engine, default codex). */
export function currentEngine(): Exclude<Engine, 'video'> {
  try { return localStorage.getItem('pp.engine') === 'nanobanana' ? 'nanobanana' : 'codex' } catch { return 'codex' }
}

/** The engine as state: the choice is remembered in pp.engine, shared by every step that draws. */
export function useEngine() {
  const [engine, set] = useState<Exclude<Engine, 'video'>>(currentEngine)
  const change = (e: Exclude<Engine, 'video'>) => { set(e); try { localStorage.setItem('pp.engine', e) } catch { /* not remembered */ } }
  return [engine, change] as const
}

/** Reads the Flow points balance from Flow now (a few seconds; waits behind a running video job). */
export function useFlowRefresh() {
  const qc = useQueryClient()
  return useMutation({ mutationFn: api.flowRefresh, onSuccess: f => qc.setQueryData<Status>(qk.status, s => (s ? { ...s, flow: f } : s)), onError })
}

/** The video route (§116): n Flow videos for one motion cell, each turned into a candidate; every one costs Flow points. */
export function useDrawVideo(pid: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (v: { sid: number; n: number }) => api.drawVideo(pid, v.sid, v.n),
    onSuccess: (r, v) => { qc.invalidateQueries({ queryKey: ['project', pid] }); toast.add({ title: `已加入队列：${r.generations.length} 段视频`, description: `每段约 1 分钟、约 7 积分（${v.n} 段同时只跑一段），完成后出现在候选墙上`, type: 'success' }) },
    onError,
  })
}

/** Draw into many cells with one click: one queue entry per spec (the same endpoint a single cell uses), n pictures each. */
export function useBulkDraw(pid: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (v: { specs: number[]; n: number; noGuide?: boolean }) => {
      const engine = currentEngine()
      for (const sid of v.specs) await api.draw(pid, sid, v.n, engine, v.noGuide)
      return v
    },
    onSuccess: v => { qc.invalidateQueries({ queryKey: ['project', pid] }); toast.add({ title: `已加入队列：${v.specs.length} 格 × ${v.n} 张`, type: 'success' }) },
    onError,
  })
}

/** The video route in bulk (§153): n video jobs per cell. They join the one job queue; Flow makes one video at a time. */
export function useBulkDrawVideo(pid: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: async (v: { specs: number[]; n: number }) => {
      for (const sid of v.specs) await api.drawVideo(pid, sid, v.n)
      return v
    },
    onSuccess: v => {
      qc.invalidateQueries({ queryKey: ['project', pid] })
      toast.add({ title: `已加入队列：${v.specs.length} 格 × ${v.n} 段视频`, description: `约 ${v.specs.length * v.n * 7} 积分；一次只跑一段，每段约 1 分钟`, type: 'success' })
    },
    onError,
  })
}

/** Permanent deletion of what was rejected (handbook §65): one picture, or everything rejected in one step of a character. */
export function useDeleteRejected(pid: string, cid: string) {
  const qc = useQueryClient()
  const done = (title: string) => (r: { deleted: number[] }) => {
    qc.invalidateQueries({ queryKey: ['project', pid] })
    toast.add({ title: r.deleted.length ? `${title}（${r.deleted.length}）` : '没有可删除的', type: 'success' })
  }
  const onError = (e: Error) => toast.add({ title: '删除失败', description: e.message, type: 'error' })
  return {
    one: useMutation({ mutationFn: (candidate: number) => api.deleteCandidate(pid, candidate), onSuccess: done('已彻底删除'), onError }),
    purge: useMutation({ mutationFn: (scope: PurgeScope) => api.purgeRejected(pid, cid, scope), onSuccess: done('已清空已淘汰'), onError }),
  }
}
