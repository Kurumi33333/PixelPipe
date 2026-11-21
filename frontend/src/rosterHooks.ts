// Character-level state for the left list (handbook §280, task sheet F2).
// Backend P2 / P3 are landing in parallel, so the few response fields `api.gen.ts` cannot know yet are typed here by hand:
// `GET /characters?archived=true` and proposals that carry `character_id`. Once `npm run gen:api`
// has them, these aliases can be replaced by the generated schemas without touching the callers.
import { useMemo } from 'react'
import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { notify } from '@/lib/notify'
import {
  api, P, req, type CharacterSummary, type RosterProposal, type StepState,
} from './api'

/** A character row as the workbench needs it: archived characters are only returned with `?archived=true`, each flagged. */
export type NavCharacter = CharacterSummary & { archived?: boolean }

/** A proposal as P2 writes it (`schemas.RosterProposal`): which character it belongs to, its per-item list, and the
 *  per-item result of an apply. `api.gen.ts` predates these fields; their shapes are copied from the backend schema, so
 *  regenerating the types later keeps this intersection valid. */
export interface ProposalItem { key: string; kind: string; label: string; id?: string | null; doc?: string | null; status?: string | null; note?: string }
export interface ProposalConflict { key: string; doc?: string; reason: string }
export type CharacterProposal = RosterProposal & {
  character_id?: string | null
  name?: string
  error?: string | null
  items?: ProposalItem[]
  applied?: string[]
  conflicts?: ProposalConflict[]
  /** a delete: not reversible, the zip under `backup_zip` is the only way back */
  irreversible?: boolean
  backup_zip?: string | null
}

function onError(e: unknown) {
  notify.fail('操作失败', e)
}

// --- queries ---------------------------------------------------------------------------------
/** Every character, archived ones included (they sit in the sidebar's bottom group). Polled while a draw is in flight. */
export const useNavCharacters = (pid: string) =>
  useQuery({
    queryKey: ['project', pid, 'characters', 'all'],
    queryFn: () => req<NavCharacter[]>('GET', `${P(pid)}/characters?archived=true`),
    refetchInterval: q => (q.state.data?.some(c => !c.archived && Object.values(c.step_states ?? {}).includes('drawing')) ? 3000 : false),
  })

/** The proposal list with the fields P2 adds; it shares its cache entry with `useRosterProposals` (same endpoint). */
export const useCharacterProposals = (pid: string) =>
  useQuery({
    queryKey: ['project', pid, 'roster-proposals'],
    queryFn: async () => (await api.rosterProposals(pid)) as CharacterProposal[],
    // A pending proposal can finish or be applied in another view.
    refetchInterval: q => (q.state.data?.some(p => p.status === 'pending') ? 5000 : false),
  })

/** Pending document proposals per character id (the row badge). */
export function usePendingProposals(pid: string) {
  const { data = [] } = useCharacterProposals(pid)
  return useMemo(() => {
    const out = new Map<string, CharacterProposal[]>()
    for (const p of data) {
      if (p.status !== 'pending' || !p.character_id) continue
      out.set(p.character_id, [...(out.get(p.character_id) ?? []), p])
    }
    return out
  }, [data])
}

// --- the four step dots ----------------------------------------------------------------------
/** 设计稿 / 四面 / 动作 / 试玩, in the order the work happens. */
export const CHARACTER_STEPS = [
  { key: 'sheet', label: '设计稿' },
  { key: 'views', label: '四面' },
  { key: 'motions', label: '动作' },
  { key: 'play', label: '试玩' },
] as const
export type StepKey = (typeof CHARACTER_STEPS)[number]['key']
export type CharacterSteps = Record<StepKey, StepState>
export const STEP_STATE_LABEL: Record<StepState, string> = {
  done: '已完成', doing: '进行中', drawing: '抽取中', failed: '抽取失败', todo: '未开始',
}

/** Step dots for every listed character (archived ones keep none: that group only offers "恢复"). */
export function useCharacterSteps(pid: string, chars: NavCharacter[]): Map<string, CharacterSteps> {
  const steps = new Map<string, CharacterSteps>()
  for (const c of chars) {
    if (c.archived || !c.step_states) continue
    const playable = c.step_states.motions === 'done' || (c.progress.total > 0 && c.progress.approved === c.progress.total)
    steps.set(c.id, { ...c.step_states, play: playable ? 'doing' : 'todo' })
  }
  // 试玩 needs the person's own verdict, and that endpoint measures every approved frame: ask only for characters whose
  // motions are all adopted (usually a handful). It shares its key with the character page while that page is open.
  const testable = chars.filter(c => steps.get(c.id)?.play === 'doing')
  const plays = useQueries({
    queries: testable.map(c => ({
      queryKey: ['playtest', pid, c.id],
      queryFn: () => api.playtest(pid, c.id),
      // it measures every approved frame, so keep it cheap: a long stale time, and the playtest page's own invalidations
      // still refresh the dot when the verdict or the tuning changes
      staleTime: 5 * 60_000,
      refetchOnWindowFocus: false,
    })),
  })
  testable.forEach((c, i) => {
    if (plays[i]?.data?.passed) steps.get(c.id)!.play = 'done'
  })
  return steps
}

// --- mutations -------------------------------------------------------------------------------
function useWorkbenchRefresh(pid: string) {
  const qc = useQueryClient()
  return () => {
    qc.invalidateQueries({ queryKey: ['project', pid, 'characters'] })   // also the `all` (archived included) list
    qc.invalidateQueries({ queryKey: ['project', pid, 'roster'] })
    qc.invalidateQueries({ queryKey: ['project', pid, 'roster-proposals'] })
  }
}

/** Archive keeps every file and only hides the character; restore brings it back. Deleting for good lives in the card (F1). */
export function useCharacterArchive(pid: string) {
  const refresh = useWorkbenchRefresh(pid)
  const archive = useMutation({
    mutationFn: (cid: string) => req<{ id: string; archived: boolean }>('POST', `${P(pid)}/characters/${encodeURIComponent(cid)}/archive`),
    onSuccess: () => {
      refresh()
      notify.ok('已归档', '素材原样保留，可在侧栏「已归档」里恢复。')
    },
    onError,
  })
  const restore = useMutation({
    mutationFn: (cid: string) => req<{ id: string; archived: boolean }>('POST', `${P(pid)}/characters/${encodeURIComponent(cid)}/restore`),
    onSuccess: () => {
      refresh()
      notify.ok('已恢复')
    },
    onError,
  })
  return { archive, restore }
}
