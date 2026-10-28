// The videos Flow made for one motion cell: the source the pixel frames were cut from, to compare against the candidates.
import { PlayIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Muted, stack } from '@/components/layout'
import { api, type Generation } from '@/api'

export function VideoPreview({ pid, gens, title }: { pid: string; gens: Generation[]; title: string }) {
  const [open, setOpen] = useState(false)
  const videos = gens.filter(g => g.engine === 'video' && g.has_video).sort((a, b) => b.id - a.id)
  return (
    <>
      <Button size="sm" variant="outline" disabled={!videos.length} onClick={() => setOpen(true)} aria-label="预览生成的视频" title={videos.length ? '预览这一格生成过的视频' : '这一格还没有生成过视频'}>
        <PlayIcon data-icon="inline-start" />{videos.length}
      </Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="max-h-[88vh] overflow-y-auto sm:max-w-4xl">
          <DialogHeader><DialogTitle>{title} · 生成的视频</DialogTitle></DialogHeader>
          <div className="grid gap-4 sm:grid-cols-2">
            {videos.map(g => (
              <div key={g.id} className={stack('xs')}>
                <video src={api.generationVideo(pid, g.id)} controls loop muted playsInline preload="metadata" className="aspect-video w-full rounded-md bg-black" />
                <Muted size="sm">生成 #{g.id}</Muted>
              </div>
            ))}
          </div>
        </DialogContent>
      </Dialog>
    </>
  )
}
