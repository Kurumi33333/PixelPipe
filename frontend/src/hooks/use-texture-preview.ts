import type { TileCount } from '@/components/texture-preview-mode'
import { useCallback, useEffect, useRef, type RefObject } from 'react'
import { prepareTextureGrade, type TextureGrade } from '@/lib/texture-grade'
import { prepareTextureScale } from '@/lib/texture-scale'

interface Preview {
  source: string
  normal: boolean
  grade: TextureGrade
  tiles: TileCount
  applyGrade: boolean
  contentScale: number
}

/** Image loads depend only on asset revisions; slider frames use the cached pixel palette. */
export function useTexturePreview(canvasRef: RefObject<HTMLCanvasElement | null>, options: Preview) {
  const current = useRef(options)
  const loaded = useRef<{
    source: string; image: HTMLImageElement; surface: HTMLCanvasElement
    context: CanvasRenderingContext2D; data: ImageData
    grade: ReturnType<typeof prepareTextureGrade>
    raw: Uint8ClampedArray; scale: ReturnType<typeof prepareTextureScale>
  } | null>(null)
  const frame = useRef(0)
  const paint = useCallback(() => {
    frame.current = 0
    const canvas = canvasRef.current, settings = current.current, cached = loaded.current
    const ctx = canvas?.getContext('2d')
    if (!canvas || !ctx) return
    const rect = canvas.getBoundingClientRect()
    const width = Math.max(320, Math.floor(rect.width || 560)), height = Math.max(320, Math.floor(rect.height || 520))
    if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height }
    ctx.clearRect(0, 0, width, height)
    for (let y = 0; y < height; y += 16) for (let x = 0; x < width; x += 16) {
      ctx.fillStyle = ((x / 16 + y / 16) & 1) === 0 ? 'rgba(128,128,128,0.08)' : 'rgba(128,128,128,0.03)'
      ctx.fillRect(x, y, 16, 16)
    }
    if (!cached || cached.source !== settings.source) {
      ctx.fillStyle = 'rgba(140,140,150,0.85)'; ctx.font = '13px sans-serif'; ctx.textAlign = 'center'
      ctx.fillText(settings.source ? '正在读取图片…' : '上传图片、Ctrl+V 粘贴，或直接拖入图片', width / 2, height / 2)
      return
    }
    let image: CanvasImageSource = cached.image
    if ((!settings.normal && settings.applyGrade) || settings.contentScale !== 1) {
      const pixels = !settings.normal && settings.applyGrade ? cached.grade(settings.grade) : cached.raw
      cached.data.data.set(cached.scale(pixels, settings.contentScale))
      cached.context.putImageData(cached.data, 0, 0)
      image = cached.surface
    }
    const { tiles } = settings
    const tile = Math.floor(Math.max(128, Math.min(width - 56, height - 56)) / tiles)
    const side = tile * tiles
    const x0 = Math.floor((width - side) / 2), y0 = Math.floor((height - side) / 2)
    ctx.imageSmoothingEnabled = false
    for (let y = 0; y < tiles; y++) for (let x = 0; x < tiles; x++) {
      ctx.drawImage(image, x0 + x * tile, y0 + y * tile, tile, tile)
    }
    ctx.strokeStyle = 'rgba(255,255,255,0.18)'; ctx.lineWidth = 1
    ctx.strokeRect(x0 + 0.5, y0 + 0.5, side - 1, side - 1)
  }, [canvasRef])
  const schedule = useCallback(() => { if (!frame.current) frame.current = requestAnimationFrame(paint) }, [paint])
  useEffect(() => { current.current = options; schedule() }, [options, schedule])
  useEffect(() => {
    let cancelled = false
    if (!options.source) { loaded.current = null; schedule(); return }
    const image = new Image()
    image.onload = () => {
      if (cancelled) return
      const surface = document.createElement('canvas')
      surface.width = image.naturalWidth; surface.height = image.naturalHeight
      const context = surface.getContext('2d', { willReadFrequently: true })
      if (!context) return
      context.drawImage(image, 0, 0)
      const data = context.getImageData(0, 0, surface.width, surface.height)
      loaded.current = {
        source: options.source, image, surface, context, data, grade: prepareTextureGrade(data.data),
        raw: new Uint8ClampedArray(data.data), scale: prepareTextureScale(surface.width, surface.height),
      }
      schedule()
    }
    image.src = options.source
    return () => { cancelled = true }
  }, [options.source, schedule])
  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return
    const observer = new ResizeObserver(schedule)
    observer.observe(canvas)
    return () => observer.disconnect()
  }, [canvasRef, options.source, schedule])
  useEffect(() => () => { cancelAnimationFrame(frame.current); frame.current = 0 }, [])
}
