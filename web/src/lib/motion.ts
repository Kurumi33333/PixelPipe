// Read a duration token ("120ms" / "0.2s") from :root so JS timers follow the same tokens as the CSS.
export function cssMs(name: string, fallback: number): number {
  if (typeof document === 'undefined') return fallback
  const v = getComputedStyle(document.documentElement).getPropertyValue(name).trim()
  const n = parseFloat(v)
  if (Number.isNaN(n)) return fallback
  return v.endsWith('ms') ? n : v.endsWith('s') ? n * 1000 : fallback
}
