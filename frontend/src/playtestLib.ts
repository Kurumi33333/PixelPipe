// Shared bits of the playtest review (handbook §176, §180): names, the size/offset fixes, and which action leads into which.
import type { CellFix, PlayCell } from './api'

export const GRIP_LABEL: Record<string, string> = { '': '空手', onehand: '单手近战', staff: '法杖' }
export const CLIP_LABEL: Record<string, string> = {
  idle: '待机', walk: '走', run: '跑', stance: '战斗姿势', battle_idle: '战斗待机', attack: '攻击', cast: '施法', interact: '互动', hurt: '受击',
}
export const PER_GRIP = new Set(['stance', 'battle_idle', 'attack', 'cast'])

/** The action a clip comes from, and goes back to: standing → walking → running; a battle action starts from the battle stance. */
const LEADS_FROM: Record<string, string> = {
  idle: 'walk', walk: 'idle', run: 'walk', stance: 'idle', battle_idle: 'stance', attack: 'stance', cast: 'stance', hurt: 'idle', interact: 'idle',
}

export const NO_FIX: CellFix = { scale: 1, dx: 0, dy: 0 }
export const fixOf = (t: Record<string, CellFix>, name: string): CellFix => t[name] ?? NO_FIX
export const label = (c: { clip: string; grip: string | null }) => `${CLIP_LABEL[c.clip.split('@')[0]] ?? c.clip}${c.grip ? ` · ${GRIP_LABEL[c.grip] ?? c.grip}` : ''}`
export const baseClip = (c: PlayCell) => c.clip.split('@')[0]

/** The cell this one joins to (same direction, same grip when the clip has grips), if it has been approved. */
export function leadsFrom(c: PlayCell, byName: Map<string, PlayCell>): PlayCell | null {
  const base = LEADS_FROM[baseClip(c)]
  if (!base) return null
  const grip = c.grip && PER_GRIP.has(base) ? `@${c.grip}` : ''
  return byName.get(`${base}${grip}_${c.direction}`) ?? byName.get(`${base}_${c.direction}`) ?? null
}

/** Figure height of the k-th frame of the cell's playback (px, with the fix applied). */
export const heightAt = (c: PlayCell, t: Record<string, CellFix>, k: number) => c.fh[c.order[k] - 1] * fixOf(t, c.name).scale

export type Join = { text: string; diff: number }
/** What to look at where two actions meet: the frame handed over on the way in, the frame handed back, or the loop's own seam. */
export function joins(c: PlayCell, p: PlayCell | null, t: Record<string, CellFix>): Join[] {
  const first = 0, last = c.order.length - 1
  const pct = (a: number, b: number) => (a / b - 1) * 100
  const out: Join[] = []
  if (p) {
    const d = pct(heightAt(c, t, first), heightAt(p, t, p.order.length - 1))
    out.push({ text: `进入：${label(p)}的最后一帧 ${heightAt(p, t, p.order.length - 1).toFixed(0)}px → ${label(c)}的第一帧 ${heightAt(c, t, first).toFixed(0)}px`, diff: d })
  }
  if (c.loop) out.push({ text: `循环：最后一帧 ${heightAt(c, t, last).toFixed(0)}px → 第一帧 ${heightAt(c, t, first).toFixed(0)}px`, diff: pct(heightAt(c, t, first), heightAt(c, t, last)) })
  else if (p) {
    const d = pct(heightAt(c, t, last), heightAt(p, t, 0))
    out.push({ text: `回去：${label(c)}的最后一帧 ${heightAt(c, t, last).toFixed(0)}px → ${label(p)}的第一帧 ${heightAt(p, t, 0).toFixed(0)}px`, diff: d })
  }
  return out
}
export const worst = (js: Join[]) => js.reduce((m, j) => Math.abs(j.diff) > Math.abs(m) ? j.diff : m, 0)
export const tone = (d: number) => Math.abs(d) > 6 ? 'fail' : Math.abs(d) > 3 ? 'warn' : 'pass'
