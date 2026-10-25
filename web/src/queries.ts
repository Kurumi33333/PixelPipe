// Server state via TanStack Query. Query keys are always scoped by project id.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from '@/components/ui/toast'
import { api, ENGINE_LABEL, type AnimationPayload, type Candidate, type Engine, type RosterEntry, type RosterProposal } from './api'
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
export function useSetConcurrency() {
  const qc = useQueryClient()
  return useMutation({ mutationFn: (n: number) => api.setConcurrency(n), onSuccess: () => qc.invalidateQueries({ queryKey: qk.status }), onError })
}
export const useStatus = () => useQuery({ queryKey: qk.status, queryFn: api.status, refetchInterval: 5000 })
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
  const draftBible = useMutation({
    mutationFn: () => api.draftBible(pid, cid),
    onSuccess: () => { refresh(); toast.add({ title: 'Agent 已补全设定', description: '检查一下，没问题就点"确认设定"', type: 'success' }) },
    onError,
  })
  const fill = useMutation({
    mutationFn: (v: { per_cell?: number }) => api.fill(pid, cid, v),
    onSuccess: r => {
      refresh()
      toast.add({ title: r.draws ? `已加入队列：${r.cells} 格 × 抽卡 = ${r.draws} 张` : '没有需要抽卡的格子', description: r.draws ? '每张约 1 分钟，生成完会进入审核收件箱' : undefined, type: 'success' })
    },
    onError,
  })
  const drawSheets = useMutation({
    mutationFn: (n: number) => api.drawSheets(pid, cid, n),
    onSuccess: r => { refresh(); toast.add({ title: `已加入队列：${r.sheets.length} 张设定集`, description: '每张约 1 分钟', type: 'success' }) },
    onError,
  })
  const approveSheet = useMutation({
    mutationFn: (sid: number) => api.approveSheet(pid, cid, sid),
    onSuccess: () => { refresh(); toast.add({ title: '设定集已定稿', description: '之后的动作都会以它为参考', type: 'success' }) },
    onError,
  })
  const rejectSheet = useMutation({ mutationFn: (sid: number) => api.rejectSheet(pid, cid, sid), onSuccess: refresh, onError })
  return { updateBible, draftBible, fill, drawSheets, approveSheet, rejectSheet }
}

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
    sheets: useMutation({ mutationFn: (v: { n: number; ids?: string[] }) => api.rosterSheets(pid, v.n, v.ids), onSuccess: refresh, onError }),
  }
}

export const useSpecs = (pid: string) => useQuery({ queryKey: qk.specs(pid), queryFn: () => api.specs(pid) })
export const useSpec = (pid: string, sid: number) => useQuery({ queryKey: qk.spec(pid, sid), queryFn: () => api.spec(pid, sid) })
export const useFlow = (pid: string, sid: number) => useQuery({ queryKey: [...qk.spec(pid, sid), 'flow'] as const, queryFn: () => api.flow(pid, sid) })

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

export function useSpecMutations(pid: string, sid: number) {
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
  const importRaw = useMutation({ mutationFn: (path: string) => api.importRaw(pid, sid, path), onSuccess: refresh, onError })
  const importVideo = useMutation({
    mutationFn: (v: { path: string; direct: boolean }) => api.importVideo(pid, sid, v.path, v.direct),
    onSuccess: (r, v) => {
      refresh()
      toast.add({ title: '视频已导入', description: v.direct ? `周期 ${r.period} 帧，已生成候选 #${r.candidate}；抽卡也会用它做动作参考` : `周期 ${r.period} 帧；之后抽卡会用它做动作参考`, type: 'success' })
    },
    onError,
  })
  const setOrder = useMutation({
    mutationFn: ({ cid, ...p }: { cid: number } & AnimationPayload) => api.setOrder(pid, cid, p),
    onMutate: v => patch(v.cid, c => ({ ...c, play_order: v.order, play_ms: v.durations ?? c.play_ms })),
    onSuccess: () => { refresh(); toast.add({ title: '动画已保存', type: 'success' }) },
    onError: e => { refresh(); onError(e) },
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
  const approve = useMutation({
    mutationFn: (cid: number) => api.approve(pid, cid),
    onSuccess: (r, cid) => {
      refresh()
      withUndo('已采用并晋升', () => unapprove.mutate({ cid, restore: r.replaced[0] }), r.path)
    },
    onError,
  })
  const reprocess = useMutation({ mutationFn: (cid: number) => api.reprocess(pid, cid), onSettled: refresh, onError })
  return { draw, importRaw, importVideo, setOrder, reject, approve, reprocess, unreject, unapprove, withUndo }
}

export function useCreateProject() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (v: { id: string; name: string }) => api.createProject(v.id, v.name),
    onSuccess: () => qc.invalidateQueries({ queryKey: qk.projects }),
    onError,
  })
}
