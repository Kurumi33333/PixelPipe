// Built-in image preview: a design sheet opens in a dialog on the page instead of a new browser tab.
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'

export type Zoom = { src: string; title: string }

export function ImageZoom({ zoom, onClose }: { zoom: Zoom | null; onClose: () => void }) {
  return (
    <Dialog open={!!zoom} onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent className="max-w-5xl sm:max-w-5xl">
        <DialogHeader><DialogTitle>{zoom?.title}</DialogTitle></DialogHeader>
        {zoom && <img src={zoom.src} alt={zoom.title} className="pixel max-h-[80vh] w-full rounded-md bg-stage object-contain" />}
      </DialogContent>
    </Dialog>
  )
}
