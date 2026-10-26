import { cn } from '@/lib/utils'

// A pure progressive blur, no tint: BLUR_N stacked backdrop-blur layers, each a hard-edged band that runs from its own top (whole pixels)
// to the bottom edge. Blur accumulates down the stack, so the total radius grows geometrically toward the edge (0.4px -> ~16px, the iOS
// look) and with this many thin layers (16 showed visible steps, 48 does not) the steps cannot be seen. No gradient masks: a masked layer is composited at partial alpha and
// the truncation in that blend darkens the flat background by 1-2 levels in horizontal bands (looked like black lines on a dark theme).
const BLUR_N = 48
const BLUR_SIGMA = Array.from({ length: BLUR_N }, (_, i) => 0.5 * 1.55 ** ((i * 9) / BLUR_N))
const BLUR_LAYERS = BLUR_SIGMA.map((s, i) => ({
  at: i / BLUR_N,
  blur: `blur(${Math.sqrt(Math.max(1e-4, s * s - (BLUR_SIGMA[i - 1] ?? 0) ** 2)).toFixed(2)}px)`,   // this layer's share of the running total
}))

/** `className` places the box, `height` is its height. The box must coincide with its (clipped) container; see the dialog's clip-path. */
export function EdgeBlur({ className, height = 96 }: { className: string; height?: number }) {
  return (
    <div aria-hidden className={cn('pointer-events-none absolute', className)} style={{ height }}>
      {BLUR_LAYERS.map((l, i) => (
        <div key={i} className="absolute inset-x-0 bottom-0" style={{ top: Math.round(l.at * height), backdropFilter: l.blur, WebkitBackdropFilter: l.blur }} />
      ))}
    </div>
  )
}
