import { row } from '@/components/layout'
import { Button } from '@/components/ui/button'

const counts = [1, 2, 3] as const
export type TileCount = typeof counts[number]

export function TexturePreviewMode({ value, onChange }: {
  value: TileCount
  onChange: (count: TileCount) => void
}) {
  return <div role="group" aria-label="预览平铺次数" className={row('xs')}>
    {counts.map(count => <Button key={count} size="sm" variant={value === count ? 'secondary' : 'ghost'}
      aria-pressed={value === count} onClick={() => onChange(count)}>
      {count === 1 ? '单张' : `${count}×${count}`}
    </Button>)}
  </div>
}
