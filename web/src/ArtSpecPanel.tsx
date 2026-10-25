import { Badge } from '@/components/ui/badge'
import { Muted, row, stack } from '@/components/layout'
import type { ArtStyle } from './api'

/** Step 1 of the roster (handbook §58): the overall painting style the art-style agent wrote from the world text. Display only;
 *  its buttons live in the roster's right column. Technical sizes are on the 制作规格 page. */
export function ArtSpecPanel({ style, loading }: { style?: ArtStyle | null; loading?: boolean }) {
  if (loading) return null
  if (!style) return <Muted size="sm" data-testid="art-spec">还没有画风。</Muted>
  return (
    <div className={stack('md')} data-testid="art-spec">
      <p className="text-sm">{style.summary}</p>
      <div className={row('xs', { wrap: true })} aria-label="风格词">
        {style.style_words.map(t => <Badge key={t} variant="secondary">{t}</Badge>)}
      </div>
    </div>
  )
}
