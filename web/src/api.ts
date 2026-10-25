// Typed client for backend/pixelpipe/api.py. All project data is scoped by project id.
import type { components } from './api.gen'

export type Verdict = 'pass' | 'warn' | 'fail' | 'skip'

export interface ProjectSummary { id: string; name: string; description: string }

export interface ClipDef { clip: string; frames: number; ms: number; loop: boolean; directions: string[]; mirror?: string[] }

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
  rejected: number
  candidates: number
  show_candidate: { id: number; play_order: number[] | null; frames: number } | null
  is_anchor: boolean
}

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

/** The pipeline as a graph for the workflow overview page. */
export type Workflow = Schemas['Workflow']

/** One character design sheet draw (handbook §23). */
export interface SheetRow { id: number; status: string; pick: 'pending' | 'approved' | 'rejected'; error: string | null; created_at: string }

export interface CharacterDetail extends CharacterSummary {
  bible: CharacterBible
  sheets: SheetRow[]
  cells: Cell[]
  clip_labels: Record<string, string>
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

export interface FrameEdit { flip: boolean; dx: number; dy: number; erase: [number, number][] }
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
  created_at: string
}

export type Engine = 'codex' | 'nanobanana'
export const ENGINE_LABEL: Record<Engine, string> = { codex: 'Codex', nanobanana: 'Nano Banana' }

/** What this tool spent through Antigravity (its own quota is server-side and not readable headless). */
export interface NanoUsage {
  five_hour: { calls: number; images: number; tokens: number }
  weekly: { calls: number; images: number; tokens: number }
  avg_s: number | null
  available: boolean
}

export interface Status {
  queue: number
  /** how many generations run at once (1..4) */
  concurrency: number
  quota: { five_hour_pct: number | null; weekly_pct: number | null } | null
  reject_tags: string[]
  /** image source behind the draw button: real Codex, offline simulator, or switched off */
  generation: 'codex' | 'fake' | 'disabled'
  nanobanana?: NanoUsage
}

export interface Generation { id: number; spec_id: number; status: string; error: string | null; engine?: Engine; created_at: string }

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
  setConcurrency: (concurrency: number) => req<{ concurrency: number }>('PUT', '/api/queue', { concurrency }),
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
  rosterSheets: (pid: string, n: number, ids?: string[]) => req<{ characters: string[] }>('POST', `${P(pid)}/roster/sheets`, { n, ids }),
  character: (pid: string, cid: string) => req<CharacterDetail>('GET', `${P(pid)}/characters/${cid}`),
  updateBible: (pid: string, cid: string, fields: Partial<CharacterBible>, confirm: boolean) =>
    req<CharacterDetail>('PUT', `${P(pid)}/characters/${cid}/bible`, { fields, confirm }),
  draftBible: (pid: string, cid: string) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/bible/draft`),
  fill: (pid: string, cid: string, v: { per_cell?: number }) =>
    req<{ cells: number; draws: number }>('POST', `${P(pid)}/characters/${cid}/fill`, v),
  drawSheets: (pid: string, cid: string, n: number) => req<{ sheets: number[] }>('POST', `${P(pid)}/characters/${cid}/sheets`, { n }),
  approveSheet: (pid: string, cid: string, sid: number) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/approve`),
  rejectSheet: (pid: string, cid: string, sid: number) => req<CharacterDetail>('POST', `${P(pid)}/characters/${cid}/sheets/${sid}/reject`),
  sheetImage: (pid: string, sid: number) => `${P(pid)}/sheets/${sid}/image`,
  review: (pid: string) => req<ReviewItem[]>('GET', `${P(pid)}/review`),
  specs: (pid: string) => req<Spec[]>('GET', `${P(pid)}/specs`),
  spec: (pid: string, sid: number) => req<Spec>('GET', `${P(pid)}/specs/${sid}`),
  createSpec: (pid: string, character_id: string, clip: string, direction: string) =>
    req<Spec>('POST', `${P(pid)}/specs`, { character_id, clip, direction }),
  draw: (pid: string, sid: number, n: number, engine: Engine = 'codex') => req<{ generations: number[] }>('POST', `${P(pid)}/specs/${sid}/draw`, { n, engine }),
  importRaw: (pid: string, sid: number, path: string) => req<{ candidate: number }>('POST', `${P(pid)}/specs/${sid}/import`, { path }),
  flow: (pid: string, sid: number) => req<FlowInfo>('GET', `${P(pid)}/specs/${sid}/flow`),
  importVideo: (pid: string, sid: number, path: string, direct: boolean) =>
    req<VideoImport>('POST', `${P(pid)}/specs/${sid}/video`, { path, direct }),
  candidates: (pid: string, sid: number) => req<Candidate[]>('GET', `${P(pid)}/specs/${sid}/candidates`),
  generations: (pid: string) => req<Generation[]>('GET', `${P(pid)}/generations`),
  setOrder: (pid: string, cid: number, p: AnimationPayload) => req<Candidate>('PUT', `${P(pid)}/candidates/${cid}/order`, p),
  reject: (pid: string, cid: number, reasons: string[]) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/reject`, { reasons }),
  reprocess: (pid: string, cid: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/reprocess`),
  approve: (pid: string, cid: number) => req<{ path: string; replaced: number[] }>('POST', `${P(pid)}/candidates/${cid}/approve`),
  unapprove: (pid: string, cid: number, restore?: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/unapprove`, { restore: restore ?? null }),
  unreject: (pid: string, cid: number) => req<Candidate>('POST', `${P(pid)}/candidates/${cid}/unreject`),
  exportUnity: (pid: string, assets_dir: string) => req<{ written: string[]; skipped: string[] }>('POST', `${P(pid)}/export/unity`, { assets_dir }),
  artStyle: (pid: string) => req<ArtStyle | null>('GET', `${P(pid)}/art-style`),
  analyzeArtStyle: (pid: string) => req<ArtStyle>('POST', `${P(pid)}/art-style/analyze`),
  libraryCounts: (pid: string) => req<Record<string, number>>('GET', `${P(pid)}/library`),
  clearLibrary: (pid: string, roster: boolean) =>
    req<{ backup: string; files: number; removed: Record<string, number> }>('POST', `${P(pid)}/library/clear`, { roster }),
  file: (pid: string, cid: number, name: string, bust = '') => `${P(pid)}/candidates/${cid}/file/${name}${bust ? `?v=${bust}` : ''}`,
}

/** Flow video helper for one spec: the prompt, the first-frame image to paste into Flow, and the imported video's 8-frame reference grid (if any). */
export interface FlowInfo { prompt: string; ref_image: string; sheet_image: string; video_ref: string | null }
export interface VideoImport { video_ref: string; candidate: number | null; period: number }

export const DIR_LABEL: Record<string, string> = { s: '南（正面）', n: '北（背面）', e: '东（右）', w: '西（左）' }
export const DIR_SHORT: Record<string, string> = { s: '正面', n: '背面', e: '右', w: '左' }
export const CELL_LABEL: Record<CellStatus, string> = { empty: '未开始', drawing: '抽卡中', review: '待审', rework: '需返工', approved: '已采用' }
export const GATE_LABEL: Record<string, string> = {
  G1_background: '背景', G2_layout: '布局', G3_grid: '网格', G4_baseline: '脚底',
  G5_motion: '流畅', G5b_cycle: '左右完整', G6_size: '身高', G7_identity: '同一人', G8_gait: '步态', G9_pose: '姿势', G10_frames: '逐帧',
}
