// The engine chip of a video candidate: a click plays the Flow video its pixel frames were cut from, to compare against the loop.
import { PlayIcon } from 'lucide-react'
import { useState } from 'react'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { api } from '@/api'

export function VideoChip({ pid, gid, title }: { pid: string; gid: number; title: string }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <button type="button" onClick={() => setOpen(true)} aria-label="播放源视频" title="播放这一张的源视频" data-testid="engine-badge"
        className="mr-1 inline-flex h-5 items-center rounded-full border border-white/40 px-1.5 text-[10px] text-white hover:bg-white/15">
        <PlayIcon className="mr-0.5 size-2.5" />视频
      </button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="sm:max-w-3xl">
          <DialogHeader><DialogTitle>{title} · 源视频（生成 #{gid}）</DialogTitle></DialogHeader>
          {open && <video src={api.generationVideo(pid, gid)} controls autoPlay loop muted playsInline className="aspect-video w-full rounded-md bg-black" />}
        </DialogContent>
      </Dialog>
    </>
  )
}
