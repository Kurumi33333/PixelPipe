import { DIR_LABEL, DIR_SHORT, type CharacterSummary, type ProjectTexture, type TextureDraft } from '@/api'

const aliases: Record<string, string> = {
  run: '奔跑 跑步', walk: '步行 走路', view: '四面 朝向', idle: '站立 待机',
  soil: '泥土 土地 土路', dirt: '泥土 土路', grass: '草地 草皮', moss: '苔藓',
  brick: '砖 石砖', rock: '岩石 岩壁', stone: '石头 石砖', cliff: '悬崖 岩壁',
}
const review = '待审 待审核 审核 待验收 review pending'
const failed = '失败 出错 failed error'

export function matchCommand(value: string, search: string) {
  const text = value.toLowerCase()
  const terms = search.trim().toLowerCase().split(/\s+/)
  if (!terms.every(term => text.includes(term))) return 0
  const words = text.split(/\s+/)
  return terms.every(term => words.includes(term)) ? 1 : .7
}

type Target =
  | { type: 'character'; cid: string; spec?: number; sheet?: number }
  | { type: 'tools'; texture?: string; draft?: number }
export type SearchItem = { title: string; value: string; hint: string; target: Target }

export function searchableAssets(chars: CharacterSummary[], textures: ProjectTexture[], drafts: TextureDraft[]) {
  const results: SearchItem[] = []
  for (const c of chars) {
    const name = (c.variant_count ?? 1) > 1 ? `${c.name} · ${c.variant_name ?? '默认'}` : c.name
    const keys = [name, c.id, c.family_id, c.variant_name].join(' ')
    for (const sheet of c.search_sheets ?? []) {
      results.push({
        title: `${name} · 设计稿 #${sheet.id}`, hint: sheet.failed ? '失败' : '待审',
        value: `sheet 设计稿 ${sheet.id} #${sheet.id} ${keys} ${sheet.failed ? failed : review}`,
        target: { type: 'character', cid: c.id, sheet: sheet.id },
      })
    }
    for (const cell of c.search_cells ?? []) {
      const { spec_id: id, clip, direction: dir } = cell
      const title = `${name} · ${cell.label} · ${DIR_SHORT[dir] ?? dir}`
      const hint = [cell.review ? `待审 ${cell.review}` : '', cell.failed ? '生成失败' : ''].filter(Boolean).join(' · ')
      const value = ['动作 资产格 spec', id, '#' + id, keys, title, clip, aliases[clip.split('@')[0]], dir,
        DIR_LABEL[dir], dir === 'w' ? '右侧 右面 东 镜像' : '', cell.review ? review : '', cell.failed ? failed : ''].join(' ')
      results.push({ title, value, hint: hint || '#' + id, target: { type: 'character', cid: c.id, spec: id } })
    }
  }
  for (const item of drafts) {
    const state = item.status === 'review' ? review : item.status === 'failed' ? failed : '排队 生成中'
    results.push({
      title: item.name, hint: item.status === 'review' ? '贴图待审' : item.status === 'failed' ? '贴图失败' : '贴图生成中',
      value: ['贴图 草稿 draft', item.id, item.name, item.family, aliases[item.family], state].join(' '),
      target: { type: 'tools', draft: item.id },
    })
  }
  for (const item of textures) {
    const keys = [item.name, item.id, item.ground_family].join(' ')
    const synonyms = keys.toLowerCase().split(/[^a-z]+/).map(word => aliases[word]).join(' ')
    results.push({
      title: item.name, hint: `贴图 · ${item.target_size}px`,
      value: `贴图 纹理 texture ${keys} ${synonyms}`, target: { type: 'tools', texture: item.id },
    })
  }
  return results
}
