// Typed client for backend/pixelpipe/api.py. All project data is scoped by project id.
import type { components } from './api.gen'

export type Verdict = 'pass' | 'warn' | 'fail' | 'skip'

export type TextureBrief = components['schemas']['TextureBrief']
export type TextureDraft = TextureBrief & { id: number; status: 'queued' | 'running' | 'review' | 'failed'; error?: string }
const drafts = (pid: string) => `${P(pid)}/tools/texture-drafts`

export interface ProjectSummary { id: string; name: string; description: string }

export interface ClipDef { clip: string; frames: number; ms: number; loop: boolean; directions: string[]; mirror?: string[]; pose_guide?: string }


export interface ProjectConfig {
  id: string
  name: string
  art: {
    view?: string; style_tags: string; tile_px: number; ppu: number; palette_colors: number; outline?: string
    reserved_colors?: Record<string, { hint: string; only_for: string }>
  }
  generation: { chroma_key: string; sheet_layout: [number, number] }
  classes: Record<string, { cell?: [number, number]; native_height_px?: [number, number]; pivot?: string }>
  animation_sets: Record<string, ClipDef[]>
}

export interface Character {
  id: string
  name: string
  asset_class: string
  bible: { description?: string; animation_set?: string; forbidden?: string[] }
}

export interface SheetPromptPreview {
  prompt: string
  random: number
  references: { index: number; label: string; required?: boolean }[]
  chroma_key: string
  chroma_options: Record<string, string>
  creature_look?: {
    default_form: string
    common: Schemas['LookParam'][]
    by_form: Record<string, Schemas['LookParam'][]>
  }
}

// --- asset templates / characters / matrix / review (§21) ---------------------------------
export interface TemplateSlot { clip: string; label: string; direction: string }
export interface AssetTemplate {
  label: string
  description: string
  asset_class: string
  animation_set: string
  identity_anchor: { clip: string; direction: string }
  draws_per_cell: number
  slots: TemplateSlot[]
}

export interface Progress { approved: number; total: number; review: number; drawing: number }
export type StepState = 'todo' | 'doing' | 'drawing' | 'failed' | 'done'

export interface CharacterSummary {
  pack_clips: number
  search_cells?: (Pick<Cell, 'spec_id' | 'clip' | 'direction'> & { label: string; review: number; failed: boolean })[]
  search_sheets?: { id: number; failed: boolean }[]
  id: string
  name: string
  family_id?: string
  variant_name?: string
  variant_count?: number
  life_stage_order?: number | null
  template: string | null
  template_label: string | null
  asset_class: string
  progress: Progress
  step_states?: Record<'sheet' | 'views' | 'motions', StepState>
  anchor_candidate_id: number | null
  sheet_id: number | null
  /** candidate whose preview.gif stands for the character (anchor, else an approved clip); null = nothing drawn yet */
  thumb_candidate_id?: number | null
  /** changes when that candidate is hand-edited: the cache-buster of its preview */
  thumb_rev?: string | null
  /** library shelf: from the bible's category, else the asset class */
  category?: AssetCategory
  /** archived characters are hidden from the lists, the overview and the pack; their files stay (§436 B) */
  archived?: boolean
}

export type AssetCategory = 'character' | 'creature' | 'building' | 'plant' | 'prop' | 'decal'
/** shelves in display order; Unity use: buildings + terrain are 3D kit models, the rest are pixel billboards */
export const CATEGORY_LABEL: Record<AssetCategory, string> = {
  character: '人物', creature: '生物', building: '建筑', plant: '植物', prop: '场景道具', decal: '贴花与天空',
}

export type CellStatus = 'empty' | 'drawing' | 'review' | 'rework' | 'approved' | 'failed'

export interface Cell {
  spec_id: number
  clip: string
  direction: string
  status: CellStatus
  pending_draws: number
  to_review: number
  review_ids: number[]
  /** may be drawn now: views and props need the approved sheet, motions the approved view of their direction */
  ready: boolean
  /** the clip whose adopted still of the same direction it is drawn from: 'view', or 'stance' for the battle clips (§156) */
  start?: string
  /** a single still in a new pose (the battle stance): drawn by Codex, never a video */
  still?: boolean
  flow_image_guide?: { layout: [number, number]; order: number[]; durations: number[] } | null
  rejected: number
  candidates: number
  /** ms: the clip's frame time; play_ms: per-slot durations set by hand */
  show_candidate: { id: number; rev?: string; play_order: number[] | null; play_ms?: number[] | null; ms?: number; frames: number } | null
  is_anchor: boolean
  /** the grip class the cell belongs to (§165): 'attack@staff' is staff's, a plain per-grip clip the primary's; null = every grip */
  grip?: string | null
}

/** A grip class (§165): what the hands hold; it has its own cells of the per-grip clips (stance, attack, cast…). */
export interface GripClass { id: string; label: string; clips: string[] }

export interface CharacterBible {
  id: string
  name: string
  template?: string
  idea?: string
  description?: string
  key_features?: string[]
  forbidden?: string[]
  animation_set?: string
  proportions?: string
  outfit?: string[]
  accessories?: string[]
  palette?: { name: string; hex: string }[]
  sheet_prompt?: string
  sheet_negative?: string
  chroma_key?: string
  look?: Record<string, string>
  /** grip classes the character uses, primary first (its cells keep the plain clip names) */
  grips?: string[]
}

// Response types come from the backend's OpenAPI schema (src/api.gen.ts, regenerate with `npm run gen:api`).
type Schemas = components['schemas']
export type VideoResolution = NonNullable<Schemas['DrawVideo']['resolution']>
export type FlowImageOptions = Required<Schemas['FlowImageOptions']>
export type FlowImageModelInfo = Schemas['FlowImageModelInfo']
export type FlowImageCatalog = Schemas['FlowImageCatalog']

/** The project's world: written text plus uploaded documents (md / txt / html, which roster changes rewrite). */
export type World = Schemas['World']

/** A roster change the Agent proposed: nothing is stored until it is applied (handbook §39). */
export type RosterProposal = Schemas['RosterProposal']
export type QuickFields = Partial<Pick<RosterEntry, 'template' | 'idea' | 'category' | 'race'>>

/** One entry of the asset roster (handbook §25): an asset found in the setting document, not yet / already built. */
export type RosterEntry = Schemas['RosterEntry']

/** A built asset with no roster entry (made before the roster, or synced from files); an "adopt" proposal brings it in. */
export type Orphan = Schemas['Orphan']

/** The height in metres the game's own table holds, and the rows a conversion draws that character in (§436 E). */
export interface CharacterHeight { id: string; height_m: number | null; rows: number }

/** A paragraph of a world document that names a character: the character card's 「文档段落」 (handbook §280). */

/** The prompt book (handbook §136): every prompt a character's draws send, and one of them taken apart in Chinese. */

/** The pipeline as a graph for the workflow overview page. */
export type Workflow = Schemas['Workflow']
export type BatchProductionStatus = Schemas['BatchProductionStatus']

/** Where a picture came from (the prompt, what the image tool really received, time taken); `null` fields = not recorded. */
export interface Origin { generation_id?: number | null; inputs?: string[]; /** which table `generation_id` is an id of: where the input pictures are served from */ inputs_of?: 'generations' | 'sheets'; prompt: string | null; /** the Chinese reading of the prompt (saved with new draws) */ prompt_zh?: string | null; sent_prompt: string | null; verbatim: boolean | null; elapsed_s: number | null; engine: string | null; images: number; variation: string | null; look: Record<string, string> | null; look_locked: string[]; edit_of?: number | null; edit_change?: string | null; variant_of?: number | null
  /** a motion drawn row by row (§101): how many rows, and which of them came back empty */
  rows_total?: number | null; missing_rows?: number[] }

/** One character design sheet draw (handbook §23). */
/** The steps of a character that can have rejected pictures cleared out (handbook §65). */
export type PurgeScope = 'sheets' | 'views' | 'motions'
export interface SheetRow { origin?: Origin; progress?: { started_at: number | null; typical_s: number }; id: number; status: string; pick: 'pending' | 'approved' | 'rejected'; error: string | null; created_at: string; chroma_key?: string }

export interface CharacterDetail extends CharacterSummary {
  playtest_locked: boolean
  review_sheets: number[]
  family_id: string
  family_name: string
  variant_name: string
  variants: { id: string; variant_name: string }[]
  life_stage?: { previous: CreatureStage | null; next: CreatureStage | null } | null
  bible: CharacterBible
  sheets: SheetRow[]
  cells: Cell[]
  clip_labels: Record<string, string>
  grips: string[]
  /** the clips each grip class has its own cells of */
  per_grip: string[]
  grip_classes: GripClass[]
  draws_per_cell: number
  anchor_slot: { clip: string; direction: string } | null
  roster_source: { idea: string; source: string } | null
}

interface CreatureStage { id: string | null; variant_name: string; sheet_id: number | null }

export interface Spec {
  id: number
  character_id: string
  animation_set: string
  clip: string
  direction: string
  status: 'open' | 'approved'
  counts?: Record<string, number>
  clip_def?: ClipDef
  /** file version of the pose-guide sheet; part of its image URL so a redrawn guide is fetched again */
  pose_guide_rev?: number | null
  prompt?: string
}

export interface GateResult { verdict: Verdict; [k: string]: unknown }

export interface Report {
  overall?: Verdict
  error?: string
  gates?: Record<string, GateResult>
  order?: {
    order: number[]
    steps: number[]
    mean_step: number
    max_step: number
    cycle: { complete: boolean; amp_balance: number; dur_balance: number; sign_changes: number }
  }
  conversion?: { cell: [number, number]; block_px: [number, number]; native_sizes: [number, number][]; notes: string[] }
}

export interface FrameEdit { /** width / height in percent, 100 when absent (§144) */ sw?: number; sh?: number; flip: boolean; dx: number; dy: number; erase: [number, number][]; /** hand-painted pixels, palette colours only */ paint?: [number, number, string][] }
export type Edits = Record<string, FrameEdit>
export interface AnimationPayload { order: number[]; durations?: number[]; edits?: Edits }

export interface Candidate {
  rev?: string
  id: number
  generation_id: number
  spec_id: number
  status: 'pending' | 'rejected' | 'approved' | 'error'
  report: Report | null
  play_order: number[] | null
  /** per-frame ms aligned with play_order; null = the clip default */
  play_ms: number[] | null
  /** manual touch-ups keyed by frame number; null = untouched */
  edits: Edits | null
  reject_reasons: string[] | null
  /** a conversion of this candidate is running in the backend (kept in the database, so a reloaded page still shows it) */
  busy?: { kind: string; since: number } | null
  /** which image backend drew it */
  engine?: Engine
  origin?: Origin
  created_at: string
}

/** One drawn four-view row (§59.20): a single draw of all four views, cut into the four view cells (keyed by direction). */
export interface ViewSet {
  key: string
  generation_id: number
  engine: Engine | null
  created_at: string
  edit_of: number | null   // the candidate this one-picture edit was drawn from
  edit_change: string | null   // set when this "set" is a one-picture edit of another cut
  views: Record<string, Candidate>
}

export type Engine = 'codex' | 'flow' | 'video' | 'flow_image'
export const ENGINE_LABEL: Record<Engine, string> = { codex: 'Codex', flow: 'Flow 生图', video: '视频', flow_image: 'Flow 生图' }

/** Google Flow points (§123): the balance last read from Flow and what this tool spent; balance is null until read once. */
export interface FlowPoints { balance: number | null; at: string | null; last_cost: number | null; spent: { day: number; week: number; total: number }; jobs: number }
export type FlowVideoAccount = Schemas['FlowVideoAccount']

export interface Status {
  /** draws still waiting for a worker */
  queue: number
  /** draws a worker is busy with right now */
  running?: number
  /** how many generations can run at once */
  workers?: number
  quota: { five_hour_pct: number | null; weekly_pct: number | null } | null
  /** draws are refused once quota.weekly_pct reaches this */
  weekly_limit_pct: number
  reject_tags: string[]
  /** image source behind the draw button: real Codex, offline simulator, or switched off */
  generation: 'codex' | 'fake' | 'disabled'
  flow?: FlowPoints
  flow_video_account?: FlowVideoAccount | null
  flow_image_catalog?: FlowImageCatalog
}

/** A video job (§116) reports the real step it is on: the ordered steps, the current one, Flow's own percentage, and when each step began. */
export interface VideoStages { stages: { key: string; label: string }[]; stage: string | null; stage_pct: number | null; stage_log: [string, number][] }
export interface Generation { has_video?: boolean; recoverable?: boolean; recovery_mode?: 'checkpoint' | 'latest' | null; progress?: { started_at: number | null; typical_s: number } & Partial<VideoStages>; id: number; spec_id: number; spec_ids?: number[] | null; status: string; error: string | null; engine?: Engine; created_at: string; edit_of?: number | null; row?: number | null; group?: string | null }

/** Playtest review (§176): an approved motion cell with its measured figure, and the size/offset fixes made while playing. */
export interface PlayCell {
  name: string; clip: string; direction: string; grip: string | null; frames: number; order: number[]; ms: number[]; loop: boolean
  mirror_from?: string | null
  cell: [number, number]; body_h: number; body_w: number; feet: number; cx: number
  /** the hand edit on the frames, width / height in percent (§144); rev changes whenever the approved pictures do */
  sw: number; sh: number; dx: number; rev: number
  /** per frame, by file number - 1: figure height, feet gap to the cell bottom, sideways offset of its centre */
  fh: number[]; ff: number[]; fx: number[]
}
export interface CellFix { scale: number; dx: number; dy: number }
export interface PlaytestVerdict { passed: boolean; publish?: { clips: number; written: number; note: string } | null }
export interface Playtest extends PlaytestVerdict { cells: PlayCell[]; tuning: Record<string, CellFix>; ppu: number }

// --- effect library (§481) ---
export interface FxEffect { id: string; category: string; name: string; desc: string; tags: string[]; size: [number, number]; origin: [number, number]; duration: number; loop: boolean; fps: number; actor: boolean; palette: string[] | null; custom?: boolean; slug?: string; base?: string | null; prompt?: string | null; change?: string | null; status?: FxStatus; parent?: string | null; at?: number }
export type FxStatus = 'candidate' | 'adopted' | 'rejected'
export interface FxJob { id: string; request: string; base: string | null; status: 'running' | 'done' | 'failed'; stage: string; slug: string | null; error: string | null; started: number }
export interface FxCatalog { categories: { id: string; name: string; blurb: string }[]; palettes: Record<string, string[]>; effects: FxEffect[]; revision?: number }
export interface FxOptions { palette?: string[]; seed?: number; flip?: boolean; light?: number }
export interface FxItem {
  effect: string; name: string; clip: string; cell: [number, number]; pivot: [number, number]; loop: boolean; fps: number; scale: number
  options: FxOptions; category: string; adopted_at: string; rev: number; frames: { name: string; rect: number[]; duration_ms: number }[]
}
export interface AtlasHit { idx: number; caption: string; subject: string; tag?: string; group?: string }
export interface AtlasItem extends AtlasHit { slug: string; at: number; licence: string; tag: string; group: string }
export interface AtlasStatus { queue: { waiting: number; active: number }; index: { state: 'none' | 'building' | 'ready' | 'failed'; done: number; total: number; error: string | null } }
export interface FxLibrary { items: FxItem[]; favorites: string[]; ready: boolean }

export class FlowCooldownError extends Error {
  readonly until: number
  readonly remainingSeconds: number

  constructor(until: number, remainingSeconds: number) {
    super('Flow 正在冷却')
    this.until = until
    this.remainingSeconds = remainingSeconds
  }
}

export async function req<T>(method: string, url: string, body?: unknown): Promise<T> {
  const r = await fetch(url, {
    method,
    headers: body ? { 'Content-Type': 'application/json' } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  })
  if (!r.ok) {
    let detail: unknown
    try { detail = (await r.json()).detail } catch { /* keep status text */ }
    if (r.status === 409 && detail && typeof detail === 'object' &&
        'code' in detail && detail.code === 'FLOW_COOLDOWN' &&
        'until' in detail && typeof detail.until === 'number' &&
        'remaining_seconds' in detail && typeof detail.remaining_seconds === 'number') {
      throw new FlowCooldownError(detail.until, detail.remaining_seconds)
    }
    throw new Error(String(detail ?? `${r.status} ${r.statusText}`))
  }
  return r.json() as Promise<T>
}

export const P = (pid: string) => `/api/projects/${encodeURIComponent(pid)}`

export const api = {
  status: () => req<Status>('GET', '/api/status'),
  flowRefresh: () => req<FlowPoints>('POST', '/api/flow/refresh'),
  syncFlowImageModels: () => req<FlowImageCatalog>('POST', '/api/flow/image-models/sync'),
  saveFlowVideoAccount: (active: FlowVideoAccount['active']) => req<FlowVideoAccount>('PUT', '/api/flow/video-account', { active }),
  openFlowVideoLogin: () => req<{ opened: boolean }>('POST', '/api/flow/video-account/login', { account: 'browser' }),
  lookParams: () => req<Schemas['LookParam'][]>('GET', '/api/look-params'),
  projects: () => req<ProjectSummary[]>('GET', '/api/projects'),
  createProject: (id: string, name: string, description = '') => req<{ id: string }>('POST', '/api/projects', { id, name, description }),
  project: (pid: string) => req<ProjectConfig>('GET', P(pid)),
  syncCharacters: (pid: string) => req<Character[]>('POST', `${P(pid)}/characters/sync`),
  characters: (pid: string) => req<CharacterSummary[]>('GET', `${P(pid)}/characters`),
  templates: (pid: string) => req<Record<string, AssetTemplate>>('GET', `${P(pid)}/templates`),
  rosterOrphans: (pid: string) => req<Orphan[]>('GET', `${P(pid)}/roster/orphans`),
  world: (pid: string) => req<World>('GET', `${P(pid)}/world`),
  saveWorld: (pid: string, text: string) => req<World>('PUT', `${P(pid)}/world`, { text }),
  addWorldDoc: (pid: string, name: string, data: string) => req<World>('POST', `${P(pid)}/world/docs`, { name, data }),
  worldDocFile: (pid: string, name: string) => `${P(pid)}/world/docs/${encodeURIComponent(name)}/file`,
  proposalDoc: (pid: string, prid: number, name: string, side: 'before' | 'after') =>
    `${P(pid)}/roster/proposals/${prid}/docs/${encodeURIComponent(name)}?side=${side}`,
  deleteWorldDoc: (pid: string, name: string) => req<World>('DELETE', `${P(pid)}/world/docs/${encodeURIComponent(name)}`),
  roster: (pid: string) => req<RosterEntry[]>('GET', `${P(pid)}/roster`),
  batchProduction: (pid: string) => req<BatchProductionStatus>('GET', `${P(pid)}/batch-production`),
  startBatchProduction: (pid: string) => req<BatchProductionStatus>('POST', `${P(pid)}/batch-production`),
  planRoster: (pid: string, mode: RosterProposal['kind'], request = '', ids: string[] = [], category?: AssetCategory) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/plan`, { mode, request, ids, category }),
  selectRosterCandidates: (pid: string, proposalId: number, ids: string[]) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${proposalId}/select`, { ids }),
  editRosterCandidate: (pid: string, proposalId: number, id: string, fields: Partial<Pick<RosterEntry, 'name' | 'template' | 'idea' | 'category' | 'race'>>) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${proposalId}/candidates/${encodeURIComponent(id)}/edit`, { fields }),
  removeRosterCandidate: (pid: string, proposalId: number, id: string) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${proposalId}/candidates/${encodeURIComponent(id)}/remove`),
  /** Direct writes (handbook §351): fields that never touch the world prose need no Codex pass and no review. */
  quickRosterCandidates: (pid: string, proposalId: number, ids: string[], fields: QuickFields) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${proposalId}/candidates/quick`, { ids, fields }),
  dismissRosterCandidates: (pid: string, proposalId: number, ids: string[], dismissed: boolean) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${proposalId}/candidates/dismiss`, { ids, dismissed }),
  quickRosterEntries: (pid: string, ids: string[], fields: QuickFields) =>
    req<RosterProposal[]>('POST', `${P(pid)}/roster/quick`, { ids, fields }),
  rosterProposals: (pid: string) => req<RosterProposal[]>('GET', `${P(pid)}/roster/proposals`),
  /** `only`: the item keys to apply / reject; empty = every pending item (§280 D, an anchor that moved costs its own item only). */
  decideProposal: (pid: string, id: number, action: 'apply' | 'reject' | 'rollback', only: string[] = []) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${id}/${action}`, only.length ? { only } : undefined),
  rosterCatalog: (pid: string) => req<{ text: string }>('GET', `${P(pid)}/roster/catalog`),
  patchRoster: (pid: string, id: string, fields: Partial<Pick<RosterEntry, 'name' | 'template' | 'idea' | 'category' | 'race'>>) =>
    req<RosterProposal>('PATCH', `${P(pid)}/roster/${id}`, { fields }),
  buildRoster: (pid: string, ids: string[], confirm: boolean) =>
    req<{ created: string[]; errors: { id: string; error: string }[] }>('POST', `${P(pid)}/roster/build`, { ids, confirm }),
  character: (pid: string, cid: string) => req<CharacterDetail>('GET', `${P(pid)}/characters/${cid}`),
  characterHeight: (pid: string, cid: string) => req<CharacterHeight>('GET', `${P(pid)}/characters/${cid}/height`),
  /** A character card edit: a proposal for the passages about it plus the bible fields and the height; nothing is written yet. */
  /** Deleting a built character: the passages about it, then the character itself (backed up first, not reversible). */
  createCharacterVariant: (pid: string, cid: string, name: string) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/variants`, { name }),
  renameCharacterVariant: (pid: string, cid: string, name: string) => req<CharacterDetail>('PUT', `${P(pid)}/characters/${cid}/variant`, { name }),
  restartCharacter: (pid: string, cid: string) => req<Schemas['CharacterRestart']>('POST', `${P(pid)}/characters/${cid}/restart`),
  playtest: (pid: string, cid: string) => req<Playtest>('GET', `${P(pid)}/characters/${cid}/playtest`),
  setTuning: (pid: string, cid: string, cells: Record<string, CellFix | null>) => req<Record<string, CellFix>>('PUT', `${P(pid)}/characters/${cid}/tuning`, { cells }),
  approvedFrame: (pid: string, cid: string, cell: string, n: number, rev = 0) => `${P(pid)}/characters/${cid}/approved/${encodeURIComponent(cell)}/frames/${String(n).padStart(2, '0')}.png?v=${rev}`,
  fxCatalog: () => req<FxCatalog>('GET', '/api/effects/catalog'),
  fxThumb: (id: string, rev = 0, small = false) => `/api/effects/thumb/${id}.png?v=3.${rev}${small ? '&s=1' : ''}`,
  fxPreviewModule: (module: string, rev: number) => `/api/effects/preview/module/${rev}/${module}`,
  fxPreviewPoster: (id: string, rev: number) => `/api/effects/preview/poster/${id}.png?v=${rev}`,
  fxSheet: (id: string, opts: FxOptions, rev = 0) => { const q = [Object.keys(opts).length ? `opts=${encodeURIComponent(JSON.stringify(opts))}` : '', rev ? `v=${rev}` : ''].filter(Boolean).join('&'); return `/api/effects/sheet/${id}.png${q ? `?${q}` : ''}` },
  fxCustom: (pid: string) => req<{ items: FxEffect[]; broken: { slug: string; error: string }[] }>('GET', `${P(pid)}/effects/custom`),
  fxCustomCreate: (pid: string, name: string, base?: string) => req<FxEffect>('POST', `${P(pid)}/effects/custom`, { name, base: base ?? null }),
  fxGenerate: (pid: string, prompt: string, base?: string, n = 1) => req<{ jobs: FxJob[] }>('POST', `${P(pid)}/effects/generate`, { prompt, base: base ?? null, n }),
  fxGenJobs: (pid: string) => req<{ jobs: FxJob[] }>('GET', `${P(pid)}/effects/generate`),
  fxGenDismiss: (pid: string, id: string) => req<{ removed: string }>('DELETE', `${P(pid)}/effects/generate/${id}`),
  fxCustomSource: (pid: string, slug: string) => req<{ code: string }>('GET', `${P(pid)}/effects/custom/${slug}/source`),
  fxCustomSave: (pid: string, slug: string, body: { code?: string; name?: string; status?: FxStatus }) => req<FxEffect>('PUT', `${P(pid)}/effects/custom/${slug}`, body),
  fxCustomPurge: (pid: string) => req<{ removed: string[] }>('DELETE', `${P(pid)}/effects/custom`),
  fxCustomRemove: (pid: string, slug: string) => req<{ removed: string }>('DELETE', `${P(pid)}/effects/custom/${slug}`),
  fxLibrary: (pid: string) => req<FxLibrary>('GET', `${P(pid)}/effects`),
  fxFavorite: (pid: string, id: string, on: boolean) => req<{ favorites: string[] }>('PUT', `${P(pid)}/effects/favorite`, { id, on }),
  fxAdopt: (pid: string, body: { id: string; options: FxOptions; scale: number; name?: string; slug?: string }) => req<FxItem>('POST', `${P(pid)}/effects/adopt`, body),
  fxRename: (pid: string, slug: string, name: string) => req<FxItem>('PUT', `${P(pid)}/effects/library/${encodeURIComponent(slug)}`, { name }),
  fxRemove: (pid: string, slug: string) => req<{ removed: string }>('DELETE', `${P(pid)}/effects/library/${encodeURIComponent(slug)}`),
  fxLibraryImage: (pid: string, slug: string, rev: number) => `${P(pid)}/effects/library/${encodeURIComponent(slug)}.png?v=${rev}`,
  atlasStatus: () => req<AtlasStatus>('GET', '/api/atlas/status'),
  atlasIndex: () => req<AtlasStatus['index']>('POST', '/api/atlas/index'),
  atlasSearch: (q: string, offset: number, length = 36) => req<{ total: number; items: AtlasHit[] }>('GET', `/api/atlas/search?q=${encodeURIComponent(q)}&offset=${offset}&length=${length}`),
  atlasImg: (idx: number) => `/api/atlas/img/${idx}.png`,
  atlasItems: (pid: string) => req<{ items: AtlasItem[] }>('GET', `${P(pid)}/atlas`),
  atlasCollect: (pid: string, items: AtlasHit[]) => req<{ items: AtlasItem[] }>('POST', `${P(pid)}/atlas`, { items }),
  atlasRemove: (pid: string, slug: string) => req<{ removed: string }>('DELETE', `${P(pid)}/atlas/${encodeURIComponent(slug)}`),
  atlasSpriteUrl: (pid: string, slug: string, scale = 1) => `${P(pid)}/atlas/${encodeURIComponent(slug)}.png?scale=${scale}`,
  atlasPackUrl: (pid: string, scale = 1) => `${P(pid)}/atlas/pack?scale=${scale}`,
  fxPackUrl: (pid: string) => `${P(pid)}/effects/pack`,
  approvedNormal: (pid: string, cid: string, cell: string, n: number, strength: number, rev = 0) => `${P(pid)}/characters/${cid}/approved/${encodeURIComponent(cell)}/normals/${String(n).padStart(2, '0')}.png?strength=${strength}&v=${rev}`,
  normalStrength: (pid: string, cid: string) => req<{ strength: number; available: boolean }>('GET', `${P(pid)}/characters/${cid}/normal-strength`),
  setNormalStrength: (pid: string, cid: string, strength: number | null) => req<{ strength: number; available: boolean }>('PUT', `${P(pid)}/characters/${cid}/normal-strength`, { strength }),
  standardHeight: (pid: string, cid: string) => req<{ height: number | null }>('GET', `${P(pid)}/characters/${cid}/standard-height`),
  setStandardHeight: (pid: string, cid: string, height: number | null) => req<{ height: number | null }>('PUT', `${P(pid)}/characters/${cid}/standard-height`, { height }),
  normalizeHeights: (pid: string, cid: string) => req<{ cell: string }[]>('POST', `${P(pid)}/characters/${cid}/normalize`),
  undoNormalize: (pid: string, cid: string) => req<string[]>('DELETE', `${P(pid)}/characters/${cid}/normalize`),
  setPlaytestPassed: (pid: string, cid: string, passed: boolean) => req<PlaytestVerdict>('PUT', `${P(pid)}/characters/${cid}/playtest-passed`, { passed }),
  setCellBody: (pid: string, cid: string, cell: string, sw: number, sh: number, dx = 0) => req<{ sw: number; sh: number; dx: number }>('PUT', `${P(pid)}/characters/${cid}/cells/${encodeURIComponent(cell)}/body`, { sw, sh, dx }),
  updateBible: (pid: string, cid: string, fields: Partial<CharacterBible>, confirm: boolean) =>
    req<CharacterDetail>('PUT', `${P(pid)}/characters/${cid}/bible`, { fields, confirm }),
  sheetPrompt: (pid: string, cid: string, referenceIndices: number[] = []) => {
    const query = new URLSearchParams()
    referenceIndices.forEach(index => query.append('reference_indices', String(index)))
    const suffix = query.size ? `?${query}` : ''
    return req<SheetPromptPreview>('GET', `${P(pid)}/characters/${cid}/sheet-prompt${suffix}`)
  },
  sheetReferenceImage: (pid: string, cid: string, index: number, sheetId?: number | null) =>
    `${P(pid)}/characters/${cid}/sheet-reference/${index}${sheetId == null ? '' : `?v=${sheetId}`}`,
  drawSheets: (pid: string, cid: string, n: number, engine: Engine = 'codex', referenceIndices: number[] = []) =>
    req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets`, { n, engine, reference_indices: referenceIndices }),
  drawSheetVariants: (pid: string, cid: string, sid: number, n: number, engine: Engine = 'codex', referenceIndices: number[] = []) =>
    req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/variants`, { n, reroll: [], engine, reference_indices: referenceIndices }),
  drawSheetEdits: (pid: string, cid: string, sid: number, change: string, n: number, engine: Engine = 'codex') => req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/edits`, { change, n, engine }),
  approveSheet: (pid: string, cid: string, sid: number) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/approve`),
  rejectSheet: (pid: string, cid: string, sid: number) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/reject`),
  inputImage: (pid: string, base: 'generations' | 'sheets', id: number, name: string) => `${P(pid)}/${base}/${id}/inputs/${encodeURIComponent(name)}`,
  poseGuideImage: (pid: string, sid: number, engine?: Engine) => `${P(pid)}/specs/${sid}/pose-guide${engine ? `?engine=${engine}` : ''}`,
  generationVideo: (pid: string, gid: number) => `${P(pid)}/generations/${gid}/video`,
  dismissGeneration: (pid: string, gid: number) => req<{ generation: number }>('POST', `${P(pid)}/generations/${gid}/dismiss`),
  reprocessVideo: (pid: string, gid: number) => req<{ generation: number; video_reused: boolean }>('POST', `${P(pid)}/generations/${gid}/reprocess`),
  recoverFlowImage: (pid: string, gid: number) => req<{ generation: number; recovery: 'checkpoint' | 'latest' }>('POST', `${P(pid)}/generations/${gid}/recover`),
  sheetImage: (pid: string, sid: number) => `${P(pid)}/sheets/${sid}/image`,
  specs: (pid: string) => req<Spec[]>('GET', `${P(pid)}/specs`),
  spec: (pid: string, sid: number) => req<Spec>('GET', `${P(pid)}/specs/${sid}`),
  createSpec: (pid: string, character_id: string, clip: string, direction: string) =>
    req<Spec>('POST', `${P(pid)}/specs`, { character_id, clip, direction }),
  redrawRow: (pid: string, cid: number, row: number, n = 1, engine: Engine = 'codex') => req<{ generations: number[] }>('POST', `${P(pid)}/candidates/${cid}/redraw-row`, { row, n, engine }),
  drawCandidateEdits: (pid: string, cid: number, change: string, n: number, engine: Engine = 'codex') => req<{ generations: number[] }>('POST', `${P(pid)}/candidates/${cid}/edits`, { change, n, engine }),
  drawVideo: (pid: string, sid: number, n: number, resolution: VideoResolution, confirmedCooldownUntil?: number) =>
    req<{ generations: number[] }>('POST', `${P(pid)}/specs/${sid}/draw-video`, {
      n, resolution, confirmed_cooldown_until: confirmedCooldownUntil,
    }),
  draw: (pid: string, sid: number, n: number, engine: Engine = 'codex', noGuide = false, flowImageOptions?: FlowImageOptions, confirmedCooldownUntil?: number) =>
    req<{ generations: number[] }>('POST', `${P(pid)}/specs/${sid}/draw`, {
      n, engine, no_guide: noGuide, flow_image_options: flowImageOptions, confirmed_cooldown_until: confirmedCooldownUntil,
    }),
  candidates: (pid: string, sid: number) => req<Candidate[]>('GET', `${P(pid)}/specs/${sid}/candidates`),
  generations: (pid: string) => req<Generation[]>('GET', `${P(pid)}/generations`),
  videoReference: (pid: string, sid: number, rev: string) => `${P(pid)}/specs/${sid}/video-reference?v=${encodeURIComponent(rev)}`,
  candidate: (pid: string, cid: number) => req<Candidate>('GET', `${P(pid)}/candidates/${cid}`),
  palette: (pid: string, cid: number) => req<{ colors: string[] }>('GET', `${P(pid)}/candidates/${cid}/palette`),
  setOrder: (pid: string, cid: number, p: AnimationPayload) => req<Candidate>('PUT', `${P(pid)}/candidates/${cid}/order`, p),
  reject: (pid: string, cid: number, reasons: string[]) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/reject`, { reasons }),
  loopInfo: (pid: string, cid: number) => req<{ generation_id: number; frames: number; fps: number; output_frames: number; frame_ms: number; start: number; period: number; manual: boolean }>('GET', `${P(pid)}/candidates/${cid}/loop`),
  loopFrames: (pid: string, cid: number) => `${P(pid)}/candidates/${cid}/loop/frames?v=2`,
  setLoop: (pid: string, cid: number, pick: { start: number; period: number } | null) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/loop`, pick ?? {}),
  reprocess: (pid: string, cid: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/reprocess`),
  approve: (pid: string, cid: number, force = false) => req<{ path: string; replaced: number[] }>('POST', `${P(pid)}/candidates/${cid}/approve${force ? '?force=true' : ''}`),
  approveSet: (pid: string, cid: number) => req<CharacterDetail>('POST', `${P(pid)}/candidates/${cid}/approve-set`),
  viewSets: (pid: string, cid: string) => req<ViewSet[]>('GET', `${P(pid)}/characters/${cid}/view-sets`),
  unapprove: (pid: string, cid: number, restore?: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/unapprove`, { restore: restore ?? null }),
  deleteCandidate: (pid: string, cid: number) => req<{ deleted: number[] }>('DELETE', `${P(pid)}/candidates/${cid}`),
  purgeRejected: (pid: string, cid: string, scope: PurgeScope) => req<{ deleted: number[] }>('POST', `${P(pid)}/characters/${cid}/purge-rejected`, { scope }),
  unreject: (pid: string, cid: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/unreject`),
  /** The zip of every approved clip, or of one character's: a plain download link, not a fetch to parse. */
  packUrl: (pid: string, cid?: string) => `${P(pid)}/export/pack${cid ? `?character=${encodeURIComponent(cid)}` : ''}`,
  trash: (pid: string) => req<components['schemas']['TrashListing']>('GET', `${P(pid)}/trash`),
  restoreTrash: (pid: string, id: string) => req<{ restored: string; label: string }>('POST', `${P(pid)}/trash/${encodeURIComponent(id)}/restore`),
  purgeTrash: (pid: string, id: string) => req<{ purged: string; bytes: number }>('DELETE', `${P(pid)}/trash/${encodeURIComponent(id)}`),
  emptyTrash: (pid: string, olderThanDays?: number) => req<{ purged: number; bytes: number }>('POST', `${P(pid)}/trash/empty`, { older_than_days: olderThanDays ?? null }),
  purgeAllLegacyBackups: (pid: string) => req<{ purged: number; bytes: number }>('POST', `${P(pid)}/trash/legacy/purge-all`),
  purgeLegacyBackup: (pid: string, path: string) => req<{ purged: string; bytes: number }>('POST', `${P(pid)}/trash/legacy/purge`, { path }),
  libraryCounts: (pid: string) => req<Record<string, number>>('GET', `${P(pid)}/library`),
  clearLibrary: (pid: string, roster: boolean) =>
    req<{ backup: string; files: number; removed: Record<string, number>; updated_docs: number; cleanup_pending: boolean; staging?: string }>('POST', `${P(pid)}/library/clear`, { roster }),
  file: (pid: string, cid: number, name: string, bust = '') => `${P(pid)}/candidates/${cid}/file/${name}${bust ? `?v=${bust}` : ''}`,
  textureDrafts: (pid: string) => req<{ families: Record<string, string>; items: TextureDraft[] }>('GET', drafts(pid)),
  textureReference: (pid: string, family: string) => `${drafts(pid)}/reference/${encodeURIComponent(family)}`,
  textureDraftPreview: (pid: string, id: number) => `${drafts(pid)}/${id}/preview`,
  generateTexture: (pid: string, body: TextureBrief) => req<TextureDraft>('POST', drafts(pid), body),
  approveTexture: (pid: string, id: number) => req<ProjectTexture>('POST', `${drafts(pid)}/${id}/approve`),
  rejectTexture: (pid: string, id: number) => req('POST', `${drafts(pid)}/${id}/reject`),
  toolsTextures: (pid: string) => req<{ items: ProjectTexture[]; export_directories: TextureExportDirectory[]; spritefusion_available: boolean }>('GET', `${P(pid)}/tools/textures`),
  importTextureSource: (pid: string, body: { name: string; data: string }) =>
    req<ProjectTexture>('POST', `${P(pid)}/tools/textures/source`, body),
  saveTextureSettings: (pid: string, tid: string, body: Partial<ProjectTexture> & { name: string }) =>
    req<ProjectTexture>('PATCH', `${P(pid)}/tools/textures/${encodeURIComponent(tid)}/settings`, body),
  classifyTexture: (pid: string, body: { data?: string; tid?: string }) =>
    req<TextureClassifyResult>('POST', `${P(pid)}/tools/textures/classify`, body),
  pixelizeTexture: (pid: string, body: {
    name: string; data: string; texture_id?: string; target_size: number; palette_colors: number;
    contrast: number; black_level: number; white_level: number; saturation: number; hue: number;
    seamless_edge: number; normal_strength: number; normal_method?: 'auto' | 'spritefusion' | 'luminance'; generate_normal: boolean
  }) => req<ProjectTexture>('POST', `${P(pid)}/tools/textures/pixelize`, body),
  regenerateTextureNormal: (pid: string, tid: string, body: { strength: number; method: 'auto' | 'spritefusion' | 'luminance' }) =>
    req<ProjectTexture>('POST', `${P(pid)}/tools/textures/${encodeURIComponent(tid)}/normal`, body),
  generateStandaloneNormal: (pid: string, body: { name: string; data: string; strength: number; method: 'auto' | 'spritefusion' | 'luminance' }) =>
    req<ProjectTexture>('POST', `${P(pid)}/tools/textures/generate-normal`, body),
  exportTexture: (pid: string, tid: string, body: { name: string; directory: string }) =>
    req<{ ok: boolean; written: string[]; directory: string; item: ProjectTexture }>('POST', `${P(pid)}/tools/textures/${encodeURIComponent(tid)}/export`, body),
  deleteProjectTexture: (pid: string, tid: string) => req<{ ok: boolean }>('DELETE', `${P(pid)}/tools/textures/${encodeURIComponent(tid)}`),
  textureFile: (pid: string, tid: string, kind: 'albedo' | 'normal' | 'source' | 'pixel_base' | 'normal_base') => `${P(pid)}/tools/textures/${encodeURIComponent(tid)}/file/${kind}`,
}

export interface ProjectTexture {
  ground_family?: string
  content_scale?: number
  id: string
  name: string
  target_size: number
  palette_colors: number
  contrast: number
  black_level?: number
  white_level?: number
  saturation?: number
  hue?: number
  seamless_edge: number
  normal_strength: number
  normal_method?: string | null
  has_normal: boolean
  revision?: string
  pixel_revision?: string
  albedo_revision?: string
  normal_base_revision?: string
  normal_revision?: string
  render_settings?: Record<string, string | number>
  has_albedo?: boolean
  canvas_view?: 'grade' | 'albedo' | 'normal'
  source_size: [number, number]
  created_at: string
  exported_to?: string | null
  exported_at?: string | null
}

export interface TextureExportDirectory {
  id: string
  label: string
  path: string
}

export interface TextureClassifyResult {
  category_en: string
  category_zh: string
  candidates: { name_en: string; label_zh: string }[]
}


export const DIR_LABEL: Record<string, string> = { s: '南（正面）', n: '北（背面）', e: '东（右）', w: '西（左）' }
export const DIR_SHORT: Record<string, string> = { s: '正面', n: '背面', e: '右侧', w: '左侧' }
export const CELL_LABEL: Record<CellStatus, string> = { empty: '未开始', drawing: '生成中', review: '候选', rework: '需返工', approved: '已采用', failed: '失败' }
export const GATE_LABEL: Record<string, string> = {
  G1_background: '背景', G2_layout: '布局', G3_grid: '网格', G4_baseline: '脚底',
  G5_motion: '流畅', G5b_cycle: '左右完整', G6_size: '身高', G7_identity: '同一人', G8_gait: '步态', G9_pose: '姿势', G10_frames: '逐帧', G11_redraw: '重画', G12_loop: '循环', G13_edge: '出框',
}
