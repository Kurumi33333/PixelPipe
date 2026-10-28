// Typed client for backend/pixelpipe/api.py. All project data is scoped by project id.
import type { components } from './api.gen'

export type Verdict = 'pass' | 'warn' | 'fail' | 'skip'

export interface ProjectSummary { id: string; name: string; description: string }

export interface ClipDef { clip: string; frames: number; ms: number; loop: boolean; directions: string[]; mirror?: string[]; pose_guide?: string }

/** The project's overall look, written by the art-style agent from the world text (handbook §58). */
export interface ArtStyle { summary: string; style_words: string[]; made_at?: string }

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

export interface CharacterSummary {
  id: string
  name: string
  template: string | null
  template_label: string | null
  asset_class: string
  bible_status: 'draft' | 'confirmed'
  progress: Progress
  anchor_candidate_id: number | null
  sheet_id: number | null
  /** candidate whose preview.gif stands for the character (anchor, else an approved clip); null = nothing drawn yet */
  thumb_candidate_id?: number | null
  /** library shelf: from the bible's category, else the asset class */
  category?: AssetCategory
}

export type AssetCategory = 'character' | 'creature' | 'building' | 'plant' | 'prop' | 'decal'
/** shelves in display order; Unity use: buildings + terrain are 3D kit models, the rest are pixel billboards */
export const CATEGORY_LABEL: Record<AssetCategory, string> = {
  character: '人物', creature: '生物', building: '建筑', plant: '植物', prop: '场景道具', decal: '贴花与天空',
}

export type CellStatus = 'empty' | 'drawing' | 'review' | 'rework' | 'approved'

export interface Cell {
  spec_id: number
  clip: string
  direction: string
  status: CellStatus
  pending_draws: number
  to_review: number
  /** may be drawn now: views and props need the approved sheet, motions the approved view of their direction */
  ready: boolean
  /** the clip whose adopted still of the same direction it is drawn from: 'view', or 'stance' for the battle clips (§156) */
  start?: string
  /** a single still in a new pose (the battle stance): drawn by Codex, never a video */
  still?: boolean
  rejected: number
  candidates: number
  /** ms: the clip's frame time; play_ms: per-slot durations set by hand */
  show_candidate: { id: number; play_order: number[] | null; play_ms?: number[] | null; ms?: number; frames: number } | null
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
  look?: Record<string, string>
  /** grip classes the character uses, primary first (its cells keep the plain clip names) */
  grips?: string[]
}

// Response types come from the backend's OpenAPI schema (src/api.gen.ts, regenerate with `npm run gen:api`).
type Schemas = components['schemas']

/** The project's world: written text plus uploaded documents (md / txt / html, which roster changes rewrite). */
export type World = Schemas['World']

/** A roster change the Agent proposed: nothing is stored until it is applied (handbook §39). */
export type RosterProposal = Schemas['RosterProposal']

/** One entry of the asset roster (handbook §25): an asset found in the setting document, not yet / already built. */
export type RosterEntry = Schemas['RosterEntry']

/** A built asset with no roster entry (made before the roster, or synced from files); an "adopt" proposal brings it in. */
export type Orphan = Schemas['Orphan']

/** The prompt book (handbook §136): every prompt a character's draws send, and one of them taken apart in Chinese. */
export type PromptBookEntry = Schemas['PromptBookEntry']
export type PromptPreview = Schemas['PromptPreview']

/** The pipeline as a graph for the workflow overview page. */
export type Workflow = Schemas['Workflow']

/** Where a picture came from (the prompt, what the image tool really received, time taken); `null` fields = not recorded. */
export interface Origin { prompt: string | null; sent_prompt: string | null; verbatim: boolean | null; elapsed_s: number | null; engine: string | null; images: number; variation: string | null; look: Record<string, string> | null; look_locked: string[]; edit_of?: number | null; edit_change?: string | null; variant_of?: number | null
  /** a motion drawn row by row (§101): how many rows, and which of them came back empty */
  rows_total?: number | null; missing_rows?: number[] }

/** One character design sheet draw (handbook §23). */
/** The steps of a character that can have rejected pictures cleared out (handbook §65). */
export type PurgeScope = 'sheets' | 'views' | 'motions'
export interface SheetRow { origin?: Origin; progress?: { started_at: number | null; typical_s: number }; id: number; status: string; pick: 'pending' | 'approved' | 'rejected'; error: string | null; created_at: string }

export interface CharacterDetail extends CharacterSummary {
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

export interface ReviewItem {
  id: number
  spec_id: number
  report: Report
  play_order: number[]
  play_ms: number[] | null
  edits: Edits | null
  origin?: Origin
  character_id: string
  character_name: string
  clip: string
  clip_label: string
  direction: string
}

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

export type Engine = 'codex' | 'nanobanana' | 'video'
export const ENGINE_LABEL: Record<Engine, string> = { codex: 'Codex', nanobanana: 'Nano Banana', video: '视频' }

/** What this tool spent through Antigravity (its own quota is server-side and not readable headless). */
export interface NanoUsage {
  five_hour: { calls: number; images: number; tokens: number }
  weekly: { calls: number; images: number; tokens: number }
  avg_s: number | null
  available: boolean
}

/** Google Flow points (§123): the balance last read from Flow and what this tool spent; balance is null until read once. */
export interface FlowPoints { balance: number | null; at: string | null; last_cost: number | null; spent: { day: number; week: number; total: number }; jobs: number }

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
  nanobanana?: NanoUsage
  flow?: FlowPoints
}

/** A video job (§116) reports the real step it is on: the ordered steps, the current one, Flow's own percentage, and when each step began. */
export interface VideoStages { stages: { key: string; label: string }[]; stage: string | null; stage_pct: number | null; stage_log: [string, number][] }
export interface Generation { has_video?: boolean; progress?: { started_at: number | null; typical_s: number } & Partial<VideoStages>; id: number; spec_id: number; status: string; error: string | null; engine?: Engine; created_at: string; edit_of?: number | null; row?: number | null; group?: string | null }

async function req<T>(method: string, url: string, body?: unknown): Promise<T> {
  const r = await fetch(url, {
    method,
    headers: body ? { 'Content-Type': 'application/json' } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  })
  if (!r.ok) {
    let msg = `${r.status} ${r.statusText}`
    try { msg = (await r.json()).detail ?? msg } catch { /* keep status text */ }
    throw new Error(msg)
  }
  return r.json() as Promise<T>
}

const P = (pid: string) => `/api/projects/${encodeURIComponent(pid)}`

export const api = {
  status: () => req<Status>('GET', '/api/status'),
  flowRefresh: () => req<FlowPoints>('POST', '/api/flow/refresh'),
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
  planRoster: (pid: string, mode: RosterProposal['kind'], request = '', ids: string[] = []) =>
    req<RosterProposal>('POST', `${P(pid)}/roster/plan`, { mode, request, ids }),
  rosterProposals: (pid: string) => req<RosterProposal[]>('GET', `${P(pid)}/roster/proposals`),
  decideProposal: (pid: string, id: number, action: 'apply' | 'reject' | 'rollback') =>
    req<RosterProposal>('POST', `${P(pid)}/roster/proposals/${id}/${action}`),
  rosterCatalog: (pid: string) => req<{ text: string }>('GET', `${P(pid)}/roster/catalog`),
  patchRoster: (pid: string, id: string, fields: Partial<Pick<RosterEntry, 'name' | 'template' | 'idea'>>) =>
    req<RosterEntry[]>('PATCH', `${P(pid)}/roster/${id}`, { fields }),
  buildRoster: (pid: string, ids: string[], confirm: boolean) =>
    req<{ created: string[]; errors: { id: string; error: string }[] }>('POST', `${P(pid)}/roster/build`, { ids, confirm }),
  character: (pid: string, cid: string) => req<CharacterDetail>('GET', `${P(pid)}/characters/${cid}`),
  updateBible: (pid: string, cid: string, fields: Partial<CharacterBible>, confirm: boolean) =>
    req<CharacterDetail>('PUT', `${P(pid)}/characters/${cid}/bible`, { fields, confirm }),
  promptBook: (pid: string, cid: string) => req<PromptBookEntry[]>('GET', `${P(pid)}/characters/${cid}/prompt-book`),
  promptPreview: (pid: string, cid: string, key: string, noGuide: boolean) =>
    req<PromptPreview>('GET', `${P(pid)}/characters/${cid}/prompt-book/${encodeURIComponent(key)}${noGuide ? '?no_guide=true' : ''}`),
  promptBookFile: (pid: string, path: string) => `${P(pid)}/prompt-book/file?path=${encodeURIComponent(path)}`,
  sheetPrompt: (pid: string, cid: string) => req<{ prompt: string; random: number }>('GET', `${P(pid)}/characters/${cid}/sheet-prompt`),
  drawSheets: (pid: string, cid: string, n: number, engine: Engine = 'codex') => req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets`, { n, engine }),
  drawSheetVariants: (pid: string, cid: string, sid: number, n: number, engine: Engine = 'codex') => req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/variants`, { n, reroll: [], engine }),
  drawSheetEdits: (pid: string, cid: string, sid: number, change: string, n: number, engine: Engine = 'codex') => req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/edits`, { change, n, engine }),
  approveSheet: (pid: string, cid: string, sid: number) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/approve`),
  rejectSheet: (pid: string, cid: string, sid: number) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/reject`),
  poseGuideImage: (pid: string, sid: number) => `${P(pid)}/specs/${sid}/pose-guide`,
  generationVideo: (pid: string, gid: number) => `${P(pid)}/generations/${gid}/video`,
  sheetImage: (pid: string, sid: number) => `${P(pid)}/sheets/${sid}/image`,
  review: (pid: string) => req<ReviewItem[]>('GET', `${P(pid)}/review`),
  specs: (pid: string) => req<Spec[]>('GET', `${P(pid)}/specs`),
  spec: (pid: string, sid: number) => req<Spec>('GET', `${P(pid)}/specs/${sid}`),
  createSpec: (pid: string, character_id: string, clip: string, direction: string) =>
    req<Spec>('POST', `${P(pid)}/specs`, { character_id, clip, direction }),
  redrawRow: (pid: string, cid: number, row: number, n = 1, engine: Engine = 'codex') => req<{ generations: number[] }>('POST', `${P(pid)}/candidates/${cid}/redraw-row`, { row, n, engine }),
  drawCandidateEdits: (pid: string, cid: number, change: string, n: number, engine: Engine = 'codex') => req<{ generations: number[] }>('POST', `${P(pid)}/candidates/${cid}/edits`, { change, n, engine }),
  drawVideo: (pid: string, sid: number, n: number) => req<{ generations: number[] }>('POST', `${P(pid)}/specs/${sid}/draw-video`, { n }),
  draw: (pid: string, sid: number, n: number, engine: Engine = 'codex', noGuide = false) => req<{ generations: number[] }>('POST', `${P(pid)}/specs/${sid}/draw`, { n, engine, no_guide: noGuide }),
  candidates: (pid: string, sid: number) => req<Candidate[]>('GET', `${P(pid)}/specs/${sid}/candidates`),
  generations: (pid: string) => req<Generation[]>('GET', `${P(pid)}/generations`),
  candidate: (pid: string, cid: number) => req<Candidate>('GET', `${P(pid)}/candidates/${cid}`),
  palette: (pid: string, cid: number) => req<{ colors: string[] }>('GET', `${P(pid)}/candidates/${cid}/palette`),
  setOrder: (pid: string, cid: number, p: AnimationPayload) => req<Candidate>('PUT', `${P(pid)}/candidates/${cid}/order`, p),
  reject: (pid: string, cid: number, reasons: string[]) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/reject`, { reasons }),
  reprocess: (pid: string, cid: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/reprocess`),
  approve: (pid: string, cid: number, force = false) => req<{ path: string; replaced: number[] }>('POST', `${P(pid)}/candidates/${cid}/approve${force ? '?force=true' : ''}`),
  approveSet: (pid: string, cid: number) => req<CharacterDetail>('POST', `${P(pid)}/candidates/${cid}/approve-set`),
  viewSets: (pid: string, cid: string) => req<ViewSet[]>('GET', `${P(pid)}/characters/${cid}/view-sets`),
  unapprove: (pid: string, cid: number, restore?: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/unapprove`, { restore: restore ?? null }),
  deleteCandidate: (pid: string, cid: number) => req<{ deleted: number[] }>('DELETE', `${P(pid)}/candidates/${cid}`),
  purgeRejected: (pid: string, cid: string, scope: PurgeScope) => req<{ deleted: number[] }>('POST', `${P(pid)}/characters/${cid}/purge-rejected`, { scope }),
  unreject: (pid: string, cid: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/unreject`),
  exportUnity: (pid: string, assets_dir: string) => req<{ written: string[]; skipped: string[] }>('POST', `${P(pid)}/export/unity`, { assets_dir }),
  artStyle: (pid: string) => req<ArtStyle | null>('GET', `${P(pid)}/art-style`),
  analyzeArtStyle: (pid: string) => req<ArtStyle>('POST', `${P(pid)}/art-style/analyze`),
  libraryCounts: (pid: string) => req<Record<string, number>>('GET', `${P(pid)}/library`),
  clearLibrary: (pid: string, roster: boolean) =>
    req<{ backup: string; files: number; removed: Record<string, number> }>('POST', `${P(pid)}/library/clear`, { roster }),
  file: (pid: string, cid: number, name: string, bust = '') => `${P(pid)}/candidates/${cid}/file/${name}${bust ? `?v=${bust}` : ''}`,
}


export const DIR_LABEL: Record<string, string> = { s: '南（正面）', n: '北（背面）', e: '东（右）', w: '西（左）' }
export const DIR_SHORT: Record<string, string> = { s: '正面', n: '背面', e: '右侧', w: '左侧' }
export const CELL_LABEL: Record<CellStatus, string> = { empty: '未开始', drawing: '抽卡中', review: '待审', rework: '需返工', approved: '已采用' }
export const GATE_LABEL: Record<string, string> = {
  G1_background: '背景', G2_layout: '布局', G3_grid: '网格', G4_baseline: '脚底',
  G5_motion: '流畅', G5b_cycle: '左右完整', G6_size: '身高', G7_identity: '同一人', G8_gait: '步态', G9_pose: '姿势', G10_frames: '逐帧', G11_redraw: '重画',
}
