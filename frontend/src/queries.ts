// Server state via TanStack Query. Query keys are always scoped by project id.
import { notify } from '@/lib/notify'
import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, GATE_LABEL, type AnimationPayload, type Candidate, type CharacterDetail, type FlowImageOptions, type PurgeScope, type QuickFields, type RosterEntry, type RosterProposal, type SheetPromptPreview, type Status, type VideoResolution } from './api'
import { setUndo } from './undo'
import { useConfirm } from '@/components/confirm'
import { useFlowSubmission } from '@/components/flow-cooldown'

export const qk = {
  status: ['status'] as const,
  projects: ['projects'] as const,
  project: (pid: string) => ['project', pid] as const,
  characters: (pid: string) => ['project', pid, 'characters'] as const,
  specs: (pid: string) => ['project', pid, 'specs'] as const,
  spec: (pid: string, sid: number) => ['project', pid, 'spec', sid] as const,
  candidates: (pid: string, sid: number) => ['project', pid, 'spec', sid, 'candidates'] as const,
  generations: (pid: string) => ['project', pid, 'generations'] as const,
  bibleSave: (pid: string, cid: string) => ['bible-save', pid, cid] as const,
}

export function errorText(e: unknown) {
  return e instanceof Error ? e.message : String(e)
}

function onError(e: unknown) {
  notify.fail('操作失败', e)
}

// --- queries ------------------------------------------------------------------------
export const useStatus = () => useQuery({ queryKey: qk.status, queryFn: api.status, refetchInterval: 2000 })
export const useProjects = () => useQuery({ queryKey: qk.projects, queryFn: api.projects })
export const useProject = (pid: string) => useQuery({ queryKey: qk.project(pid), queryFn: () => api.project(pid) })
/** Characters with matrix progress; polled while any of them has draws in flight. */
export const useCharacters = (pid: string) =>
  useQuery({
    queryKey: qk.characters(pid),
    queryFn: () => api.characters(pid),
    refetchInterval: q => (q.state.data?.some(c => c.progress.drawing > 0) ? 3000 : false),
  })
export const useTemplates = (pid: string) => useQuery({ queryKey: ['project', pid, 'templates'], queryFn: () => api.templates(pid) })

/** The sizes the pipeline fixes for every character, quoted by the format page (§435). */

/** How many clips each character puts in the export pack: one request per character, all through one hook call. The four views
 *  are the references the motions are drawn from, never clips in the pack, so they do not count. */
export function usePackClips(pid: string, ids: string[]) {
  return useQueries({
    queries: ids.map(cid => ({
      queryKey: ['project', pid, 'character', cid, 'pack-clips'],
      queryFn: async () => (await api.character(pid, cid)).cells.filter(c => c.status === 'approved' && c.clip !== 'view').length,
    })),
    combine: results => ({
      ready: results.every(r => r.data != null),
      counts: Object.fromEntries(ids.map((cid, i) => [cid, results[i]?.data ?? 0])) as Record<string, number>,
    }),
  })
}

/** The height in metres the game's table holds for this character, and the rows it is drawn in (§436 E). */
export const useCharacterHeight = (pid: string, cid: string) =>
  useQuery({ queryKey: ['project', pid, 'character', cid, 'height'], queryFn: () => api.characterHeight(pid, cid), enabled: !!cid })

/** One character's asset matrix; polled while draws or conversions are running. */
export const useCharacter = (pid: string, cid: string) =>
  useQuery({
    queryKey: ['project', pid, 'character', cid],
    queryFn: () => api.character(pid, cid),
    enabled: !!cid,
    refetchInterval: q => (q.state.data?.cells.some(c => c.status === 'drawing') || q.state.data?.sheets.some(s => s.status === 'queued' || s.status === 'running') ? 2000 : false),
  })

/** The approved motion cells with their measured figures, for the playtest review (§176). Read once per visit: the page edits its own copy. */
export const usePlaytest = (pid: string, cid: string, enabled = true) =>
  useQuery({ queryKey: ['playtest', pid, cid], queryFn: () => api.playtest(pid, cid), enabled, staleTime: Infinity, gcTime: 0, refetchOnWindowFocus: false })   // outside ['project', pid]: other saves invalidate that, and a refetch restarted the page's loop

/** The drawn four-view rows of a character; polled while a row is being drawn or cut. */
export const useViewSets = (pid: string, cid: string, drawing: boolean) =>
  useQuery({
    queryKey: ['project', pid, 'character', cid, 'view-sets'],
    queryFn: () => api.viewSets(pid, cid),
    refetchInterval: q => (drawing || q.state.data?.some(s => Object.values(s.views).some(c => c.report == null)) ? 2000 : false),
  })

export function useCharacterMutations(pid: string, cid: string) {
  const qc = useQueryClient()
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', pid] })
  const updateBible = useMutation({
    mutationKey: qk.bibleSave(pid, cid),
    scope: { id: JSON.stringify(qk.bibleSave(pid, cid)) },
    mutationFn: (v: { fields: Parameters<typeof api.updateBible>[2]; confirm: boolean }) => api.updateBible(pid, cid, v.fields, v.confirm),
    onSuccess: (_d, v) => { refresh(); notify.ok(v.confirm ? '设定已采用' : '设定已保存') },
    onError,
  })
  const drawSheets = useMutation({
    mutationFn: (v: { n: number; referenceIndices: number[] }) => api.drawSheets(pid, cid, v.n, undefined, v.referenceIndices),
    onSuccess: r => { refresh(); notify.ok(`已加入队列：${r.sheets.length} 张设定集`, 'Codex · 每张约 1 分钟') },
    onError,
  })
  const queued = (r: { sheets: number[] }, what: string) => { refresh(); notify.ok(`已加入队列：${r.sheets.length} 张${what}`, '全新会话，不带之前的上下文') }
  const drawVariants = useMutation({ mutationFn: (v: { sid: number; n: number; referenceIndices: number[] }) => api.drawSheetVariants(pid, cid, v.sid, v.n, undefined, v.referenceIndices), onSuccess: r => queued(r, '变体'), onError })
  const drawEdits = useMutation({ mutationFn: (v: { sid: number; change: string; n: number }) => api.drawSheetEdits(pid, cid, v.sid, v.change, v.n), onSuccess: r => queued(r, '修改稿'), onError })
  const approveSheet = useMutation({
    mutationFn: (sid: number) => api.approveSheet(pid, cid, sid),
    onSuccess: () => { refresh(); notify.ok('设计稿已采用', '接下来画四面，再以四面为参考画动作') },
    onError,
  })
  const rejectSheet = useMutation({ mutationFn: (sid: number) => api.rejectSheet(pid, cid, sid), onSuccess: refresh, onError })
  const approveSet = useMutation({
    mutationFn: (candidate: number) => api.approveSet(pid, candidate),
    onSuccess: () => { refresh(); notify.ok('四面已采用', '各方向的动作现在可以抽了') },
    onError,
  })
  return { updateBible, drawSheets, drawVariants, drawEdits, approveSheet, rejectSheet, approveSet }
}

export function useRestartCharacter(pid: string, cid: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: () => api.restartCharacter(pid, cid),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['project', pid] })
      qc.invalidateQueries({ queryKey: ['playtest', pid, cid], refetchType: 'none' })
      qc.invalidateQueries({ queryKey: ['playtest-height', pid, cid] })
      try { localStorage.removeItem(`pp.joinDone2.${pid}.${cid}`) } catch { /* private mode */ }
      notify.ok('后续内容已清掉', '已有设计稿保留，可以接着选稿或继续抽稿。')
    },
    onError,
  })
}

export function useCharacterVariantMutations(pid: string, cid: string) {
  const qc = useQueryClient()
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', pid] })
  const create = useMutation({
    mutationFn: (name: string) => api.createCharacterVariant(pid, cid, name),
    onSuccess: (_d, name) => { refresh(); notify.ok(`已添加「${name}」变体`, '它有自己的设计稿和制作进度。') },
    onError,
  })
  const rename = useMutation({
    mutationFn: (name: string) => api.renameCharacterVariant(pid, cid, name),
    onSuccess: (_d, name) => { refresh(); notify.ok(`变体已改名为「${name}」`) },
    onError,
  })
  return { create, rename }
}

/** What a fresh design-sheet draw would send now (follows the look and the typed prompts). */
export const useSheetPrompt = (pid: string, ch: Pick<CharacterDetail, 'id' | 'bible' | 'life_stage'>, referenceIndices: number[] = [], enabled = true) => {
  const selected = [...new Set(referenceIndices)].sort((a, b) => a - b)
  return useQuery<SheetPromptPreview>({
    queryKey: ['project', pid, 'sheet-prompt', ch.id, JSON.stringify(ch.bible), selected, ch.life_stage?.previous?.sheet_id],
    queryFn: () => api.sheetPrompt(pid, ch.id, selected),
    enabled,
    placeholderData: (data, query) => query?.queryKey[1] === pid && query.queryKey[3] === ch.id ? data : undefined,
  })
}


export const useWorld = (pid: string) => useQuery({ queryKey: ['project', pid, 'world'], queryFn: () => api.world(pid) })
/** The asset roster; polled while design sheets are being drawn. */
export const useRoster = (pid: string, batchWorking = false) => useQuery({ queryKey: ['project', pid, 'roster'], queryFn: () => api.roster(pid),
  refetchInterval: q => (batchWorking || q.state.data?.some(e => e.sheets.some(s => s.status === 'queued' || s.status === 'running')) ? 3000 : false) })

export function useBatchProduction(pid: string) {
  const qc = useQueryClient()
  const key = ['project', pid, 'batch-production'] as const
  const status = useQuery({
    queryKey: key,
    queryFn: () => api.batchProduction(pid),
    refetchInterval: q => q.state.data?.working || q.state.data?.review.length ? 2500 : false,
  })
  const start = useMutation({
    mutationFn: () => api.startBatchProduction(pid),
    onSuccess: data => { qc.setQueryData(key, data); qc.invalidateQueries({ queryKey: qk.project(pid) }) },
    onError,
  })
  return { status, start }
}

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
  const cacheProposal = (proposal: RosterProposal) => qc.setQueryData<RosterProposal[]>(['project', pid, 'roster-proposals'], current =>
    [proposal, ...(current ?? []).filter(item => item.id !== proposal.id)].slice(0, 30))
  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['project', pid, 'roster'] })
    qc.invalidateQueries({ queryKey: ['project', pid, 'roster-orphans'] })
    qc.invalidateQueries({ queryKey: qk.characters(pid) })
  }
  return {
    plan: useMutation({ mutationKey: ['roster-draft'], mutationFn: (v: { mode: RosterProposal['kind']; request?: string; ids?: string[]; category?: RosterEntry['category'] }) => api.planRoster(pid, v.mode, v.request, v.ids, v.category ?? undefined),
      onSuccess: cacheProposal, onError }),
    selectCandidates: useMutation({ mutationFn: (v: { id: number; ids: string[] }) => api.selectRosterCandidates(pid, v.id, v.ids),
      onSuccess: cacheProposal, onError }),
    editCandidate: useMutation({ mutationKey: ['roster-draft'], mutationFn: (v: { proposalId: number; id: string; fields: Parameters<typeof api.patchRoster>[2] }) =>
      api.editRosterCandidate(pid, v.proposalId, v.id, v.fields), onSuccess: cacheProposal, onError }),
    removeCandidate: useMutation({ mutationKey: ['roster-draft'], mutationFn: (v: { proposalId: number; id: string }) =>
      api.removeRosterCandidate(pid, v.proposalId, v.id), onSuccess: cacheProposal, onError }),
    decide: useMutation({ mutationFn: (v: { id: number; action: 'apply' | 'reject' | 'rollback'; only?: string[] }) => api.decideProposal(pid, v.id, v.action, v.only),
      onSuccess: () => {
        refresh()
        for (const k of ['roster-proposals', 'roster-catalog', 'world']) qc.invalidateQueries({ queryKey: ['project', pid, k] })
        // an apply can write a character's bible fields and its height
        qc.invalidateQueries({ queryKey: ['project', pid, 'character'] })
      }, onError }),
    patch: useMutation({ mutationKey: ['roster-draft'], mutationFn: (v: { id: string; fields: Parameters<typeof api.patchRoster>[2] }) => api.patchRoster(pid, v.id, v.fields),
      onSuccess: cacheProposal, onError }),
    quickCandidates: useMutation({ mutationFn: (v: { id: number; ids: string[]; fields: QuickFields }) => api.quickRosterCandidates(pid, v.id, v.ids, v.fields),
      onSuccess: cacheProposal, onError }),
    dismiss: useMutation({ mutationFn: (v: { id: number; ids: string[]; dismissed: boolean }) => api.dismissRosterCandidates(pid, v.id, v.ids, v.dismissed),
      onSuccess: cacheProposal, onError }),
    quickEntries: useMutation({ mutationFn: (v: { ids: string[]; fields: QuickFields }) => api.quickRosterEntries(pid, v.ids, v.fields),
      onSuccess: done => { done.forEach(cacheProposal); refresh() }, onError }),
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
/** `fresh`: always read the list again on mount (an editor that seeds a working copy from it must not start from a cached, older one). */
export function useCandidates(pid: string, sid: number, drawing: boolean, fresh = false) {
  return useQuery({
    refetchOnMount: fresh ? 'always' : true,
    queryKey: qk.candidates(pid, sid),
    queryFn: () => api.candidates(pid, sid),
    refetchInterval: q => (drawing || q.state.data?.some(c => c.report == null || c.busy) ? 2000 : false),
  })
}

// --- mutations ----------------------------------------------------------------------
export function useProjectMutations(pid: string) {
  const qc = useQueryClient()
  const invalidateProject = () => qc.invalidateQueries({ queryKey: ['project', pid] })

  const syncCharacters = useMutation({
    mutationFn: () => api.syncCharacters(pid),
    onSuccess: chars => { invalidateProject(); notify.ok(`已同步 ${chars.length} 个角色`) },
    onError,
  })
  const createSpec = useMutation({
    mutationFn: (v: { character_id: string; clip: string; direction: string }) => api.createSpec(pid, v.character_id, v.clip, v.direction),
    onSuccess: invalidateProject,
    onError,
  })
  const clearLibrary = useMutation({
    mutationFn: (roster: boolean) => api.clearLibrary(pid, roster),
    onSuccess: r => {
      qc.invalidateQueries({ queryKey: ['project', pid] })
      const description = [`备份：${r.backup}`, r.updated_docs ? `已同步 ${r.updated_docs} 份文档` : null,
        r.cleanup_pending ? `暂存文件仍在：${r.staging}` : null].filter(Boolean).join(' · ')
      ;(r.cleanup_pending ? notify.warn : notify.ok)(r.cleanup_pending ? '资产已清空，仍有暂存文件' : `已清空资产库（${r.files} 个文件）`, description)
    },
    onError,
  })
  return { syncCharacters, createSpec, clearLibrary }
}

export function useSpecMutations(pid: string, sid: number, opts: { onAdopted?: () => void } = {}) {
  const qc = useQueryClient()
  const ask = useConfirm()
  // Candidates, specs, matrices and progress all live under ['project', pid].
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', pid] })
  // Optimistically patch one candidate in the wall, then refetch.
  const patch = (cid: number, fn: (c: Candidate) => Candidate) =>
    qc.setQueryData<Candidate[]>(qk.candidates(pid, sid), old => old?.map(c => (c.id === cid ? fn(c) : c)))

  const draw = useMutation({
    mutationFn: ({ n }: { n: number }) => api.draw(pid, sid, n),
    onSuccess: r => { refresh(); notify.ok(`已加入队列：${r.generations.length} 张（Codex）`, '每张约 1 分钟，完成后会出现在候选墙上') },
    onError,
  })
  const setOrder = useMutation({
    mutationFn: ({ cid, ...p }: { cid: number } & AnimationPayload) => api.setOrder(pid, cid, p),
    onMutate: v => patch(v.cid, c => ({ ...c, play_order: v.order, play_ms: v.durations ?? c.play_ms })),
    onSuccess: () => { refresh(); notify.ok('动画已保存') },
    onError: e => { refresh(); onError(e) },
  })
  const drawEdits = useMutation({
    mutationFn: (v: { cid: number; change: string; n: number }) => api.drawCandidateEdits(pid, v.cid, v.change, v.n),
    onSuccess: r => { refresh(); notify.ok(`已加入队列：${r.generations.length} 张修改稿`, '以这张图为参考，只改你说的一处') },
    onError,
  })
  const redrawRow = useMutation({
    mutationFn: (v: { cid: number; row: number }) => api.redrawRow(pid, v.cid, v.row),
    onSuccess: (_r, v) => { refresh(); notify.ok(`已加入队列：重画第 ${v.row + 1} 排`, '其余几排保留，完成后是一张新候选') },
    onError,
  })
  const unreject = useMutation({ mutationFn: (cid: number) => api.unreject(pid, cid), onSettled: refresh, onError })
  const unapprove = useMutation({
    mutationFn: (v: { cid: number; restore?: number }) => api.unapprove(pid, v.cid, v.restore),
    onSuccess: () => { refresh(); notify.ok('已撤销采用') },
    onError,
  })
  const withUndo = (title: string, undo: () => void, description?: string) => {
    setUndo(undo)
    notify.ok(title, description, { actionProps: { children: '撤销 (U)', onClick: () => { setUndo(null); undo() } } })
  }
  const reject = useMutation({
    mutationFn: (v: { cid: number; reasons: string[]; quiet?: boolean }) => api.reject(pid, v.cid, v.reasons),
    onMutate: v => patch(v.cid, c => ({ ...c, status: 'rejected', reject_reasons: v.reasons })),
    onSuccess: (_d, v) => { if (!v.quiet) withUndo(`已淘汰 #${v.cid}`, () => unreject.mutate(v.cid)) },
    onSettled: refresh,
    onError,
  })
  // A failed blocking gate (background / layout / gait) refuses the adoption; the person is the judge, so a confirmation dialog (not a toast)
  // names what failed and lets them adopt anyway.
  const approve = useMutation({
    mutationFn: (v: number | { cid: number; force: boolean }) => typeof v === 'number' ? api.approve(pid, v) : api.approve(pid, v.cid, v.force),
    onSuccess: (r, v) => {
      const cid = typeof v === 'number' ? v : v.cid
      refresh()
      withUndo('已采用并晋升', () => unapprove.mutate({ cid, restore: r.replaced[0] }), r.path)
      opts.onAdopted?.()
    },
    onError: async (e, v) => {
      const text = errorText(e)
      if (typeof v !== 'number' || !text.includes('force=True')) return onError(e)
      const gates = Object.keys(GATE_LABEL).filter(k => text.includes(`${k}:`)).map(k => GATE_LABEL[k]).join('、')
      const ok = await ask({
        title: `#${v} 没过硬性检查，仍然采用吗？`,
        description: `没过的检查：${gates || '未知'}。一般说明帧序列或动作坏了；你看过觉得没问题，可以照样采用。`,
        confirmLabel: '仍然采用',
      })
      if (ok) approve.mutate({ cid: v, force: true })
    },
  })
  const reprocess = useMutation({
    mutationFn: (cid: number) => api.reprocess(pid, cid),
    onSuccess: (_c, cid) => notify.info(`#${cid} 开始重新转像素`, '在后台转，刷新页面也不会丢；转完会提示。'),
    onSettled: refresh, onError,
  })
  const setLoop = useMutation({
    mutationFn: ({ cid, pick }: { cid: number; pick: { start: number; period: number } | null }) => api.setLoop(pid, cid, pick),
    onSuccess: (_c, { cid, pick }) => notify.info(`#${cid} ${pick ? '按你选的循环段重新转帧中' : '恢复自动选段中'}`, '在后台转，刷新页面也不会丢；转完会提示。'),
    onSettled: refresh, onError,
  })
  const reprocessVideo = useMutation({
    mutationFn: (gid: number) => api.reprocessVideo(pid, gid),
    onSuccess: (_r, gid) => notify.info(`#${gid} 重新处理中`, '用已下载的视频，不扣 Flow 点数；仍失败会提示原因。'),
    onSettled: refresh, onError,
  })
  const recoverFlowImage = useMutation({
    mutationFn: (gid: number) => api.recoverFlowImage(pid, gid),
    onSuccess: (_r, gid) => notify.info(`#${gid} 正在重取 Flow 图片`, '只取回已有结果，不会再次提交生图；取回后会放到候选区供你检查。'),
    onSettled: refresh, onError,
  })
  const dismissGen = useMutation({
    mutationFn: (gid: number) => api.dismissGeneration(pid, gid),
    onSuccess: (_r, gid) => notify.ok(`#${gid} 已放弃`, '这条失败记录已从列表移除。'),
    onSettled: refresh, onError,
  })
  return { draw, drawEdits, redrawRow, setOrder, reject, approve, reprocess, setLoop, reprocessVideo, recoverFlowImage, dismissGen, unreject, unapprove, withUndo }
}

export function useCreateProject() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (v: { id: string; name: string }) => api.createProject(v.id, v.name),
    onSuccess: () => qc.invalidateQueries({ queryKey: qk.projects }),
    onError,
  })
}

/** Reads the Flow points balance from Flow now (a few seconds; waits behind a running video job). */
export function useFlowRefresh() {
  const qc = useQueryClient()
  return useMutation({ mutationFn: api.flowRefresh, onSuccess: f => qc.setQueryData<Status>(qk.status, s => (s ? { ...s, flow: f } : s)), onError })
}

/** Draw into many cells with one click: one queue entry per spec (the same endpoint a single cell uses), n pictures each. */
export function useBulkDraw(pid: string) {
  const qc = useQueryClient()
  const submitFlow = useFlowSubmission()
  return useMutation({
    mutationFn: async (v: { specs: number[]; n: number; noGuide?: boolean; engine?: 'flow_image'; flowImageOptions?: FlowImageOptions }) => {
      if (v.engine === 'flow_image') {
        const queued = await submitFlow(v.specs, (sid, until) => api.draw(pid, sid, v.n, v.engine, v.noGuide, v.flowImageOptions, until))
        return { ...v, queued }
      }
      for (const sid of v.specs) await api.draw(pid, sid, v.n, v.engine, v.noGuide, v.flowImageOptions)
      return { ...v, queued: v.specs.length }
    },
    onSuccess: v => {
      if (!v.queued) return
      qc.invalidateQueries({ queryKey: ['project', pid] })
      notify.ok(v.engine === 'flow_image' ? '已加入 Flow 生图队列' : `已加入队列：${v.queued} 格 × ${v.n} 张`)
    },
    onError,
  })
}

/** Each spec identifies one clip. Each submitted video supplies its directions. */
export function useBulkDrawVideo(pid: string) {
  const qc = useQueryClient()
  const submitFlow = useFlowSubmission()
  return useMutation({
    mutationFn: async (v: { specs: number[]; n: number; resolution: VideoResolution }) => {
      const queued = await submitFlow(v.specs, (sid, until) => api.drawVideo(pid, sid, v.n, v.resolution, until))
      return { ...v, queued }
    },
    onSuccess: v => {
      if (v.queued) notify.ok(`已加入队列：${v.queued} 个动作 × ${v.n} 段 ${v.resolution} 视频`)
    },
    onSettled: () => qc.invalidateQueries({ queryKey: ['project', pid] }),
    onError,
  })
}

/** Permanent deletion of what was rejected (handbook §65): one picture, or everything rejected in one step of a character. */
export function useDeleteRejected(pid: string, cid: string) {
  const qc = useQueryClient()
  const done = (title: string) => (r: { deleted: number[] }) => {
    qc.invalidateQueries({ queryKey: ['project', pid] })
    notify.ok(r.deleted.length ? `${title}（${r.deleted.length}）` : '没有可删除的')
  }
  const onError = (e: Error) => notify.fail('删除失败', e.message)
  return {
    one: useMutation({ mutationFn: (candidate: number) => api.deleteCandidate(pid, candidate), onSuccess: done('已彻底删除'), onError }),
    purge: useMutation({ mutationFn: (scope: PurgeScope) => api.purgeRejected(pid, cid, scope), onSuccess: done('已清空已淘汰'), onError }),
  }
}
