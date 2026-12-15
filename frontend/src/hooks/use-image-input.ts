import { useCallback, useEffect, useRef, useState, type DragEvent } from 'react'
import { notify } from '@/lib/notify'

export function readImageDataUrl(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => resolve(String(reader.result || ''))
    reader.onerror = () => reject(reader.error ?? new Error('读取图片失败'))
    reader.readAsDataURL(blob)
  })
}

type ImageInput = File | URL
const IMAGE_EXTENSION = /\.(png|jpe?g|gif|webp|avif|bmp|svg|ico|tiff?)$/i

function imageFile(files: File[]) {
  return files.find(file => file.type.startsWith('image/') || (!file.type && IMAGE_EXTENSION.test(file.name)))
}

function transferredImage(transfer: DataTransfer): ImageInput | undefined {
  const file = imageFile(Array.from(transfer.files))
    ?? imageFile(Array.from(transfer.items).flatMap(item => item.kind === 'file' ? [item.getAsFile()].filter((f): f is File => f !== null) : []))
  if (file) return file
  const html = transfer.getData('text/html')
  const src = html ? new DOMParser().parseFromString(html, 'text/html').querySelector('img')?.getAttribute('src') : null
  const uri = transfer.getData('text/uri-list').split(/\r?\n/).find(line => line.trim() && !line.startsWith('#'))
  try {
    const url = new URL(src || uri || '')
    if (['https:', 'http:', 'blob:'].includes(url.protocol) || (url.protocol === 'data:' && url.href.startsWith('data:image/'))) return url
  } catch { /* The transfer contains no image URL. */ }
}

async function readInput(input: ImageInput): Promise<{ data: string; name: string }> {
  const blob: Blob = input instanceof File ? input : await fetch(input.href).then(response => {
    if (!response.ok) throw new Error('无法读取来源图片')
    return response.blob()
  })
  if (blob.type && !blob.type.startsWith('image/')) throw new Error('请选择或复制图片')
  const data = await readImageDataUrl(blob)
  // Decode first: an invalid/unsupported image must not replace the current source.
  await new Promise<void>((resolve, reject) => {
    const image = new Image()
    image.onload = () => resolve()
    image.onerror = () => reject(new Error('图片无法解码，请使用 PNG、JPG 或 WebP 等图片格式'))
    image.src = data
  })
  const filename = input instanceof File ? input.name : /^https?:$/.test(input.protocol) ? input.pathname.split('/').pop() || '' : ''
  return { data, name: filename.replace(/\.[^.]+$/, '').slice(0, 64) || 'clipboard_image' }
}

/** One image intake for the file picker, clipboard and cross-application drag/drop. */
export function useImageInput(onImage: (image: { data: string; name: string }) => void | Promise<void>) {
  const [dragging, setDragging] = useState(false)
  const [loading, setLoading] = useState(false)
  const depth = useRef(0)
  const request = useRef(0)
  const receive = useCallback(async (input: ImageInput) => {
    const id = ++request.current
    setLoading(true)
    try {
      const image = await readInput(input)
      if (id === request.current) await onImage(image)
    } catch (error) {
      if (id === request.current) notify.fail(input instanceof URL ? '无法读取网页图片，请复制图片后用 Ctrl+V 粘贴' : '读取图片失败', error)
    } finally {
      if (id === request.current) setLoading(false)
    }
  }, [onImage])

  useEffect(() => {
    const paste = (event: ClipboardEvent) => {
      if (!event.clipboardData || event.defaultPrevented) return
      if (event.target instanceof Element && event.target.closest('[role="dialog"], [role="alertdialog"]')) return
      const image = transferredImage(event.clipboardData)
      // Keep normal text/URL paste in form fields unchanged.
      if (!image || (image instanceof URL && event.target instanceof Element && event.target.closest('input, textarea, [contenteditable="true"]'))) return
      event.preventDefault()
      void receive(image)
    }
    window.addEventListener('paste', paste)
    return () => window.removeEventListener('paste', paste)
  }, [receive])

  useEffect(() => () => { request.current += 1 }, [])
  const canDrop = (event: DragEvent) => Array.from(event.dataTransfer.types).some(type => ['Files', 'text/html', 'text/uri-list'].includes(type))
  return {
    dragging, loading,
    onFiles: (files: File[]) => {
      const file = imageFile(files)
      if (file) void receive(file)
      else if (files.length) notify.warn('请选择图片文件')
    },
    dropHandlers: {
      onDragEnter: (event: DragEvent) => {
        if (!canDrop(event)) return
        event.preventDefault()
        depth.current += 1
        setDragging(true)
      },
      onDragOver: (event: DragEvent) => {
        if (!canDrop(event)) return
        event.preventDefault()
        event.dataTransfer.dropEffect = 'copy'
      },
      onDragLeave: () => {
        depth.current = Math.max(0, depth.current - 1)
        if (!depth.current) setDragging(false)
      },
      onDrop: (event: DragEvent) => {
        if (!canDrop(event)) return
        event.preventDefault()
        depth.current = 0
        setDragging(false)
        const image = transferredImage(event.dataTransfer)
        if (image) void receive(image)
        else notify.warn('没有读取到图片，请拖入图片文件或复制图片后粘贴')
      },
    },
  }
}
