// A blocky paper-doll that wears the look parameters. Every geometry value is a spring, so dragging a slider visibly stretches the
// figure (heads-tall ratio, build, age) and swapping a style pops the new piece in. Pure SVG rects, drawn crisp like the pixel art itself.
import { motion } from 'motion/react'
import { createContext, useContext, type ReactNode } from 'react'
import { HAIR, SKIN, TONE, type Look } from './look-palette'


const BUILD: Record<string, number> = { 瘦: 0.8, 匀称: 1, 壮实: 1.25, 圆胖: 1.55 }
const AGE: Record<string, number> = { 少年: 0.8, 青年: 1, 中年: 1, 老年: 0.94 }
const SPRING = { type: 'spring', stiffness: 260, damping: 22 } as const

// A "still" figure is plain rects with no springs: the option tiles draw dozens of them, and they must not animate or cost a frame.
const Still = createContext(false)
type Box = { x: number; y: number; w: number; h: number; fill: string }
function R({ x, y, w, h, fill }: Box) {
  const still = useContext(Still)
  if (still) return <rect x={x} y={y} width={Math.max(w, 0)} height={Math.max(h, 0)} fill={fill} />
  return <motion.rect initial={false} animate={{ x, y, width: Math.max(w, 0), height: Math.max(h, 0), fill }} transition={SPRING} />
}
/** A piece that pops in when it is swapped in (it is keyed by its style). */
function Pop({ children }: { children: ReactNode }) {
  if (useContext(Still)) return <g>{children}</g>
  return (
    <motion.g initial={{ opacity: 0, scale: 0.7 }} animate={{ opacity: 1, scale: 1 }} transition={{ duration: 0.2 }} style={{ transformBox: 'fill-box', transformOrigin: 'center' }}>
      {children}
    </motion.g>
  )
}

const shade = (hex: string, k: number) => {
  const n = parseInt(hex.slice(1), 16)
  const c = (s: number) => Math.max(0, Math.min(255, Math.round(((n >> s) & 255) * k)))
  return `#${[16, 8, 0].map(s => c(s).toString(16).padStart(2, '0')).join('')}`
}

export const FULL_BOX = '36 22 168 266'
/** `viewBox` crops the stage (the option tiles show just the head, say); `still` drops every animation; `ruler` marks every head's height beside the figure. */
export function LookFigure({ look, still = false, viewBox = '0 0 240 300', ruler = false }: { look: Look; still?: boolean; viewBox?: string; ruler?: boolean }) {
  const skin = SKIN[look.skin] ?? SKIN['中等']
  const hair = HAIR[look.hair_color] ?? HAIR['棕']
  const tone = TONE[look.tone] ?? TONE['米白']
  const ratio = parseFloat(look.ratio ?? '4') || 4
  const bw = BUILD[look.build] ?? 1
  const F = 238 * (AGE[look.age] ?? 1)               // figure height
  const GROUND = 276
  const H = F / ratio                                  // head height
  const hw = H * 0.92
  const body = F - H
  const T = body * 0.46                                // torso
  const L = body - T                                   // legs
  const tw = Math.max(hw * 0.85 * bw * (look.sex === '女' ? 0.88 : 1), 18)
  const cx = 120
  const top = GROUND - F
  const torsoY = top + H
  const legY = torsoY + T
  const aw = Math.max(tw * 0.2, 7)
  const handY = torsoY + T * 0.92
  const handX = cx + tw / 2 + aw / 2
  const outfit = look.outfit ?? '布袍'
  const carry = look.carry ?? '空手'
  const hs = look.hair_style ?? '短发'
  const dark = shade(tone, 0.72)
  const arm = outfit === '轻甲' ? shade(tone, 0.8) : tone

  return (
    <Still.Provider value={still}>
    <svg viewBox={viewBox} className="size-full" shapeRendering="crispEdges" role="img" aria-label="外观预览">
      <ellipse cx={cx} cy={GROUND + 6} rx={70} ry={8} fill="#000" opacity={0.28} />
      {ruler && (
        <g stroke="currentColor" strokeWidth={2} opacity={0.4} shapeRendering="geometricPrecision" fill="none">
          <line x1={52} y1={top} x2={52} y2={GROUND} />
          {Array.from({ length: Math.floor(ratio + 1e-6) + 1 }, (_, k) => <line key={k} x1={52} y1={top + k * H} x2={62} y2={top + k * H} />)}
          <line x1={52} y1={GROUND} x2={62} y2={GROUND} />
        </g>
      )}
      {/* behind the body */}
      {outfit === '旅行斗篷' && <Pop key="cape"><R x={cx - tw * 0.8} y={torsoY} w={tw * 1.6} h={T + L * 0.7} fill={dark} /></Pop>}
      {carry === '背包' && <Pop key="pack"><R x={cx - tw / 2 - 16} y={torsoY + 4} w={22} h={T * 0.8} fill="#8a5a2b" /></Pop>}
      {hs === '长发' && <Pop key="long"><R x={cx - hw / 2 - 4} y={top + H * 0.2} w={hw + 8} h={H + T * 0.55} fill={hair} /></Pop>}
      {hs === '马尾' && <Pop key="tail"><R x={cx + hw / 2 - 2} y={top + H * 0.25} w={10} h={H * 0.9 + T * 0.4} fill={hair} /></Pop>}
      {hs === '辫子' && (
        <Pop key="braid">
          {[0, 1, 2, 3, 4].map(i => <R key={i} x={cx + hw / 2 - 2 + (i % 2) * 4} y={top + H * 0.35 + i * (H * 0.28)} w={9} h={H * 0.3} fill={hair} />)}
        </Pop>
      )}
      {/* legs, torso, arms */}
      <R x={cx - tw * 0.36} y={legY} w={tw * 0.32} h={L} fill="#3a3947" />
      <R x={cx + tw * 0.04} y={legY} w={tw * 0.32} h={L} fill="#3a3947" />
      {outfit === '布袍' && <Pop key="robe"><R x={cx - tw * 0.58} y={legY} w={tw * 1.16} h={L * 0.78} fill={tone} /></Pop>}
      <R x={cx - tw / 2} y={torsoY} w={tw} h={T} fill={tone} />
      <R x={cx - tw / 2 - aw} y={torsoY} w={aw} h={T * 0.92} fill={arm} />
      <R x={cx + tw / 2} y={torsoY} w={aw} h={T * 0.92} fill={arm} />
      <R x={cx - tw / 2 - aw} y={handY - aw * 0.2} w={aw} h={aw} fill={skin} />
      <R x={cx + tw / 2} y={handY - aw * 0.2} w={aw} h={aw} fill={skin} />
      {outfit === '轻甲' && (
        <Pop key="plate">
          <R x={cx - tw * 0.38} y={torsoY + T * 0.08} w={tw * 0.76} h={T * 0.55} fill="#aeb4c2" />
          <R x={cx - tw / 2 - aw - 2} y={torsoY - 3} w={aw + 6} h={10} fill="#8d94a6" />
          <R x={cx + tw / 2 - 4} y={torsoY - 3} w={aw + 6} h={10} fill="#8d94a6" />
        </Pop>
      )}
      {outfit === '工匠围裙' && <Pop key="apron"><R x={cx - tw * 0.3} y={torsoY + T * 0.25} w={tw * 0.6} h={T * 0.75 + L * 0.35} fill="#8a5a2b" /></Pop>}
      {outfit === '猎人皮甲' && (
        <Pop key="vest">
          <R x={cx - tw / 2} y={torsoY} w={tw} h={T * 0.8} fill="#6b4a2a" />
          <R x={cx - 2} y={torsoY} w={4} h={T * 0.8} fill="#3d2a16" />
        </Pop>
      )}
      {outfit === '旅行斗篷' && <Pop key="hood"><R x={cx - tw / 2 - 4} y={torsoY - 4} w={tw + 8} h={9} fill={dark} /></Pop>}
      {/* head */}
      <R x={cx - hw / 2} y={top} w={hw} h={H} fill={skin} />
      <R x={cx - hw * 0.26} y={top + H * 0.46} w={Math.max(hw * 0.1, 3)} h={Math.max(H * 0.1, 3)} fill="#1a1a1f" />
      <R x={cx + hw * 0.16} y={top + H * 0.46} w={Math.max(hw * 0.1, 3)} h={Math.max(H * 0.1, 3)} fill="#1a1a1f" />
      {look.face === '胡子' && <Pop key="beard"><R x={cx - hw / 2} y={top + H * 0.68} w={hw} h={H * 0.32} fill={hair} /></Pop>}
      {look.face === '疤痕' && <Pop key="scar"><R x={cx + hw * 0.1} y={top + H * 0.3} w={3} h={H * 0.45} fill="#a43a3a" /></Pop>}
      {look.face === '眼镜' && (
        <Pop key="glasses">
          <rect x={cx - hw * 0.34} y={top + H * 0.4} width={hw * 0.28} height={H * 0.22} fill="none" stroke="#222" strokeWidth={2} />
          <rect x={cx + hw * 0.06} y={top + H * 0.4} width={hw * 0.28} height={H * 0.22} fill="none" stroke="#222" strokeWidth={2} />
        </Pop>
      )}
      {/* hair on top */}
      {hs !== '光头' && <R x={cx - hw / 2 - 2} y={top - 3} w={hw + 4} h={H * 0.3} fill={hair} />}
      {hs === '卷发' && <Pop key="curl">{[0, 1, 2, 3].map(i => <R key={i} x={cx - hw / 2 - 3 + i * (hw / 3.2)} y={top - 9} w={hw / 3} h={11} fill={hair} />)}</Pop>}
      {/* sex and age show on the face and hair, so every option of them looks different from its neighbours (青年 is the plain one) */}
      {look.sex === '女' && <Pop key="lips"><R x={cx - hw * 0.1} y={top + H * 0.72} w={hw * 0.2} h={Math.max(H * 0.06, 2)} fill="#c0576b" /></Pop>}
      {look.sex === '女' && hs !== '光头' && <Pop key="locks"><R x={cx - hw / 2 - 2} y={top} w={hw * 0.14} h={H * 0.66} fill={hair} /><R x={cx + hw / 2 - hw * 0.14 + 2} y={top} w={hw * 0.14} h={H * 0.66} fill={hair} /></Pop>}
      {look.sex !== '女' && <Pop key="brow"><R x={cx - hw * 0.3} y={top + H * 0.37} w={hw * 0.24} h={2.5} fill={shade(hair, 0.6)} /><R x={cx + hw * 0.06} y={top + H * 0.37} w={hw * 0.24} h={2.5} fill={shade(hair, 0.6)} /></Pop>}
      {look.age === '少年' && <Pop key="blush"><R x={cx - hw * 0.36} y={top + H * 0.62} w={hw * 0.16} h={H * 0.08} fill="#e58f8f" /><R x={cx + hw * 0.2} y={top + H * 0.62} w={hw * 0.16} h={H * 0.08} fill="#e58f8f" /></Pop>}
      {look.age === '中年' && hs !== '光头' && <Pop key="temples"><R x={cx - hw / 2 - 2} y={top + H * 0.12} w={hw * 0.1} h={H * 0.24} fill="#b9b9c4" /><R x={cx + hw / 2 - hw * 0.1 + 2} y={top + H * 0.12} w={hw * 0.1} h={H * 0.24} fill="#b9b9c4" /></Pop>}
      {look.age === '中年' && <Pop key="bags"><R x={cx - hw * 0.3} y={top + H * 0.56} w={hw * 0.2} h={2} fill={shade(skin, 0.82)} /><R x={cx + hw * 0.1} y={top + H * 0.56} w={hw * 0.2} h={2} fill={shade(skin, 0.82)} /></Pop>}
      {look.age === '老年' && hs !== '光头' && <Pop key="grey"><R x={cx - hw / 2 - 2} y={top - 3} w={hw + 4} h={H * 0.3} fill="#d6d6de" /></Pop>}
      {look.age === '老年' && <Pop key="wrinkle"><R x={cx - hw * 0.3} y={top + H * 0.28} w={hw * 0.6} h={2} fill={shade(skin, 0.8)} /><R x={cx - hw * 0.26} y={top + H * 0.58} w={hw * 0.18} h={2} fill={shade(skin, 0.8)} /><R x={cx + hw * 0.08} y={top + H * 0.58} w={hw * 0.18} h={2} fill={shade(skin, 0.8)} /></Pop>}
      {/* in the hand */}
      {carry === '长剑' && <Pop key="sword"><R x={handX - 2} y={handY - 78} w={5} h={80} fill="#cfd5e0" /><R x={handX - 8} y={handY - 4} w={17} h={4} fill="#8a5a2b" /></Pop>}
      {carry === '法杖' && <Pop key="staff"><R x={handX - 2} y={handY - 92} w={4} h={124} fill="#7a5230" /><R x={handX - 7} y={handY - 102} w={14} h={14} fill="#52d6ff" /></Pop>}
      {carry === '提灯' && <Pop key="lamp"><R x={handX - 8} y={handY + 4} w={16} h={20} fill="#f4c542" /><circle cx={handX} cy={handY + 14} r={26} fill="#f4c542" opacity={0.18} /></Pop>}
      {carry === '书' && <Pop key="book"><R x={handX - 10} y={handY - 8} w={22} h={28} fill="#7a2b3a" /></Pop>}
      {carry === '锤' && <Pop key="hammer"><R x={handX - 2} y={handY - 56} w={5} h={70} fill="#7a5230" /><R x={handX - 12} y={handY - 66} w={25} h={14} fill="#8d94a6" /></Pop>}
      {carry === '匕首' && <Pop key="dagger"><R x={handX - 2} y={handY - 26} w={4} h={28} fill="#cfd5e0" /><R x={handX - 5} y={handY + 1} w={10} h={3} fill="#8a5a2b" /></Pop>}
      {carry === '弓' && (
        <Pop key="bow">
          <path d={`M${handX + 6},${handY - 52} Q${handX - 22},${handY} ${handX + 6},${handY + 52}`} fill="none" stroke="#8a5a2b" strokeWidth={4} />
          <line x1={handX + 6} y1={handY - 52} x2={handX + 6} y2={handY + 52} stroke="#ddd" strokeWidth={1} />
        </Pop>
      )}
    </svg>
    </Still.Provider>
  )
}
