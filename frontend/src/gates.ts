// Plain-language reading of the gate details (backend imaging/gates.py). Only the numbers the
// gates already report are used, so these stay in step with the thresholds without duplicating them.
import { GATE_LABEL, type GateResult, type Report, type Verdict } from './api'

const num = (g: GateResult, k: string) => (typeof g[k] === 'number' ? (g[k] as number) : undefined)

function explain(key: string, g: GateResult): string {
  switch (key) {
    case 'G1_background': {
      const border = num(g, 'border_key') ?? 1, std = num(g, 'bg_std') ?? 0, residue = num(g, 'residue') ?? 0
      if (residue >= 0.002) return `格子之外有杂点（残留 ${(residue * 100).toFixed(2)}%），背景没抠干净`
      if (std >= 12) return '背景色不均匀，渐变或有阴影，抠图不可靠'
      if (border <= 0.99) return `画面边缘只有 ${(border * 100).toFixed(1)}% 是纯背景色，边缘有杂色`
      return '背景需要看一眼'
    }
    case 'G2_layout': {
      const sprites = num(g, 'sprites'), cells = num(g, 'cells'), touching = num(g, 'touching_edge') ?? 0
      if (touching > 0) return `${touching} 个角色贴到了格子边缘，可能被截断`
      if (sprites !== cells) return `识别到 ${sprites} 个角色，但只占了 ${cells} 个格子，有的格子里角色粘在一起或为空`
      return `识别到 ${sprites} 个角色，数量和预期不符`
    }
    case 'G3_grid': {
      const ns = num(g, 'non_square') ?? 0, spread = num(g, 'x_scale_spread') ?? 0
      if (ns >= 0.05) return `像素块不是正方形（宽高差 ${(ns * 100).toFixed(1)}%），像素感被拉伸了`
      return `各帧像素大小不一致（差 ${(spread * 100).toFixed(1)}%），帧之间缩放有差异`
    }
    case 'G4_baseline': {
      const feet = num(g, 'feet_spread') ?? 0, head = num(g, 'head_x_spread') ?? 0
      if (feet > 1) return `脚底高度在帧间抖动 ${feet}px，角色会上下跳`
      return `头部左右晃动 ${head}px，角色会左右漂`
    }
    case 'G5_motion': {
      const holds = (g.holds_after_position as number[] | undefined) ?? []
      if (holds.length) return `第 ${holds.join('、')} 帧之后画面几乎没变化，像重复帧或停顿`
      return `相邻帧变化过大（最大 ${num(g, 'max_step')}，平均 ${num(g, 'mean_step')}），动作不连贯`
    }
    case 'G5b_cycle':
      return `左右脚没有形成完整一步（左右平衡 ${num(g, 'amp_balance')}），循环起来会单腿跳`
    case 'G6_size': {
      const h = num(g, 'native_height'), band = g.band as [number, number] | undefined
      const own = num(g, 'own_height')
      if (own != null && h != null) return `和这个角色已采用的动画比${h > own ? '大' : '小'} ${Math.round(Math.abs(h / own - 1) * 100)}%（${h}px，其他动画约 ${Math.round(own)}px），切换动画时像素粗细会跳变`
      if (g.fits_class_cell === false) return '角色比这类资产的帧格还大，放不进去'
      if (h != null && band) return h < band[0] ? `角色偏小（${h}px，应在 ${band[0]}–${band[1]}px）` : `角色偏大（${h}px，应在 ${band[0]}–${band[1]}px）`
      return '身高不在范围内'
    }
    case 'G7_identity': {
      const off = num(g, 'off') ?? 0, mix = num(g, 'mix') ?? 0, size = num(g, 'size') ?? 1
      if (off > 0.05) return `${Math.round(off * 100)}% 的画面用了锚点里没有的颜色（发色或服装可能变了）`
      if (Math.abs(size - 1) > 0.1) return `比锚点${size > 1 ? '大' : '小'} ${Math.round(Math.abs(size - 1) * 100)}%，像素粗细会不一致`
      return `各颜色占比和锚点差异大（${mix}），部件可能多了、少了或换了颜色`
    }
    case 'G8_gait': {
      const bad = [...((g.fails as string[]) ?? []), ...((g.warns as string[]) ?? [])]
      const why: Record<string, string> = {
        head_diff: '脸或头发每帧不一样（变形 / 闪烁）', head_w: '头的大小在帧间忽大忽小', glitch: '有一帧和前后帧都对不上（坏帧）',
        bob: '头顶上下起伏过大', bob_jump: '某两帧之间头突然上下跳', area_dev: '某帧身体面积偏差大（缺了肢体或画大画小）',
        max_step: '相邻两帧差太多（跳帧）', leg_amp: '腿几乎没动，像在滑行',
      }
      return bad.map(k => why[k] ?? k).join('；') || '步态不连贯'
    }
    case 'G10_frames': {
      const bad = (g.bad_frames as number[] | undefined) ?? []
      return `第 ${bad.join('、')} 帧和其他帧不一致（身高相差最多 ${Math.round((num(g, 'height_dev') ?? 0) * 100)}%，身体面积相差最多 ${Math.round((num(g, 'area_dev') ?? 0) * 100)}%），可能画大画小或缺了肢体，建议重抽`
    }
    case 'G13_edge':
      return '视频里人物碰到了画面边缘，转出来的像素图可能缺一块（头、脚或手臂）。看一眼动图，缺得不明显就采用，缺得明显就放弃重抽'
    case 'G12_loop':
      return `视频里没找到明确的循环周期，系统按最接近开头的位置猜了一段（约 ${num(g, 'period') ?? '—'} 帧，首尾差异 ${num(g, 'closure') ?? '—'}，接缝比 ${num(g, 'seam_ratio') ?? '—'}）。请看一眼动图，首尾接得上就采用，接不上再重抽`
    case 'G11_redraw':
      if (g.video) return `相邻帧有 ${Math.round((num(g, 'share') ?? 0) * 100)}% 的像素不同（正常待机在 ${Math.round((num(g, 'warn_at') ?? 0.2) * 100)}% 以下）：视频里有真实的动作或压缩噪点，不一定是画坏了。请看一眼动图，能用就采用`
      return `每帧都像重画了一遍：相邻帧有 ${Math.round((num(g, 'share') ?? 0) * 100)}% 的像素不同（正常待机在 15% 以下，超过 ${Math.round((num(g, 'fail_at') ?? 0.28) * 100)}% 会抖），建议重抽`
    case 'G9_pose': {
      const r = num(g, 'r'), shift = num(g, 'best_shift'), best = num(g, 'best_r')
      if (shift && best != null && r != null && best - r > 0.2) return `姿势对得上引导，但帧序错位了 ${shift} 格（对齐后 ${best}）`
      const bad = (g.bad_frames as number[] | undefined) ?? []
      return `腿的动作和引导图对不上（相关 ${r ?? '—'}，至少 0.6）${bad.length ? `；偏差最大的帧：${bad.join('、')}` : ''}`
    }
    default:
      return JSON.stringify(g)
  }
}

export interface GateIssue { key: string; label: string; verdict: Verdict; text: string }

/** Gates that did not pass, fail first, each with a sentence saying what is wrong. */
export function gateIssues(r: Report | null | undefined): GateIssue[] {
  if (!r?.gates) return []
  return Object.entries(r.gates)
    .filter(([, g]) => g.verdict === 'fail' || g.verdict === 'warn')
    .map(([key, g]) => ({ key, label: GATE_LABEL[key] ?? key, verdict: g.verdict, text: explain(key, g) }))
    .sort((a, b) => (a.verdict === b.verdict ? 0 : a.verdict === 'fail' ? -1 : 1))
}
