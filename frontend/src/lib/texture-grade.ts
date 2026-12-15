/** Matches the backend's float32 levels/contrast and Pillow 13 byte rounding. */
export interface TextureGrade {
  blackLevel: number; whiteLevel: number; contrast: number; saturation: number; hue: number
}

const f32 = Math.fround
const clip = (value: number) => Math.max(0, Math.min(255, value))
const roundEven = (value: number) => {
  const lo = Math.floor(value), fraction = value - lo
  return fraction === 0.5 ? lo + (lo % 2 !== 0 ? 1 : 0) : Math.round(value)
}

function gradeColor(red: number, green: number, blue: number, settings: TextureGrade): number[] {
  const span = f32(Math.max(0.05, settings.whiteLevel - settings.blackLevel))
  const level = (channel: number) => {
    let value = Math.max(0, Math.min(1, f32(f32(f32(channel / 255) - f32(settings.blackLevel)) / span)))
    if (Math.abs(settings.contrast - 1) > 0.001) value = Math.max(0, Math.min(1, f32(f32(f32(value - 0.5) * f32(settings.contrast)) + 0.5)))
    return Math.floor(f32(f32(value * 255) + 0.5))
  }
  let r = level(red), g = level(green), b = level(blue)
  if (Math.abs(settings.saturation - 1) > 0.001) {
    const gray = (19595 * r + 38470 * g + 7471 * b + 32768) >> 16
    const blend = (channel: number) => clip(Math.trunc(f32(gray + f32(f32(settings.saturation) * (channel - gray)))))
    r = blend(r); g = blend(g); b = blend(b)
  }
  if (Math.abs(settings.hue) > 0.5) {
    const max = Math.max(r, g, b), min = Math.min(r, g, b), delta = max - min
    let h = 0, s = 0
    if (delta) {
      s = Math.trunc(f32(delta / max) * 255)
      const rc = f32((max - r) / delta), gc = f32((max - g) / delta), bc = f32((max - b) / delta)
      const hue = r === max ? f32(bc - gc) : g === max ? f32(2 + rc - bc) : f32(4 + gc - rc)
      h = Math.trunc(f32((hue / 6 + 1) % 1) * 255)
    }
    h = ((h + roundEven(settings.hue * 255 / 360)) % 256 + 256) % 256
    if (!s) return [max, max, max]
    const sector = Math.floor(h * 6 / 255), fraction = f32(h * 6 / 255 - sector), saturation = f32(s / 255)
    const p = Math.round(max * (1 - saturation))
    const q = Math.round(max * (1 - f32(saturation * fraction)))
    const t = Math.round(max * (1 - saturation * (1 - fraction)))
    return [[max, t, p], [q, max, p], [p, max, t], [p, q, max], [t, p, max], [max, p, q]][sector % 6]
  }
  return [r, g, b]
}

/** Cache the pixel grid once; each preview changes its palette, never its geometry. */
export function prepareTextureGrade(rgba: Uint8ClampedArray) {
  const palette: number[][] = [], indices = new Uint32Array(rgba.length / 4), colors = new Map<number, number>()
  for (let i = 0; i < rgba.length; i += 4) {
    const key = ((rgba[i] << 24) | (rgba[i + 1] << 16) | (rgba[i + 2] << 8) | rgba[i + 3]) >>> 0
    let index = colors.get(key)
    if (index === undefined) {
      index = palette.length
      colors.set(key, index)
      palette.push([rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]])
    }
    indices[i / 4] = index
  }
  const output = new Uint8ClampedArray(rgba.length)
  return (settings: TextureGrade): Uint8ClampedArray => {
    const mapped = palette.map(([r, g, b, a]) => [...gradeColor(r, g, b, settings), a])
    for (let i = 0; i < indices.length; i++) {
      const color = mapped[indices[i]], at = i * 4
      output[at] = color[0]; output[at + 1] = color[1]; output[at + 2] = color[2]; output[at + 3] = color[3]
    }
    return output
  }
}
