import { SparklesIcon } from 'lucide-react'
import { useEffect } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Muted, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'
import { useArtStyle } from './queries'

/** Step 1 of the roster (handbook §58): the overall look of the project, written by the art-style agent from the world text.
 *  Nothing here is preset. Technical sizes (frame cell, heights, sheet layout) are on the 制作规格 page. */
export function ArtSpecPanel({ pid, onReady }: { pid: string; onReady?: (ready: boolean) => void }) {
  const { style, loading, analyze } = useArtStyle(pid)
  useEffect(() => { onReady?.(!!style) }, [style, onReady])
  if (loading) return null
  const button = (
    <div>
      <Button variant={style ? 'outline' : 'default'} onClick={() => analyze.mutate()} disabled={analyze.isPending}>
        <SparklesIcon data-icon="inline-start" />{analyze.isPending ? '正在读世界观…' : style ? '重新分析画风' : '根据世界观分析画风'}
      </Button>
    </div>
  )
  if (!style) {
    return (
      <div className={stack('md')} data-testid="art-spec">
        <Muted>还没有画风。agent 会读上传的世界观文档，写出整体画风、视角、色调和要避开的东西，需要几分钟。</Muted>
        {button}
      </div>
    )
  }
  return (
    <div className={stack('lg')} data-testid="art-spec">
      <p className="text-sm">{style.summary}</p>
      <section className={stack('sm')}>
        <h3 className="text-sm font-medium">整体画风</h3>
        <div className={row('xs', { wrap: true })} aria-label="风格词">
          {style.style_words.map(t => <Badge key={t} variant="secondary">{t}</Badge>)}
        </div>
      </section>
      <section className={stack('xs')}>
        <h3 className="text-sm font-medium">视角</h3>
        <p className="text-sm">{style.view}</p>
      </section>
      <section className={stack('xs')}>
        <h3 className="text-sm font-medium">色调</h3>
        <p className="text-sm">{style.palette}</p>
      </section>
      {style.reserved_colors.length > 0 && (
        <section className={stack('xs')}>
          <h3 className="text-sm font-medium">保留色</h3>
          <ul className={cn(stack('xs'), 'text-sm')}>
            {style.reserved_colors.map(c => <li key={c.name}><b className="font-medium">{c.name}</b>：{c.look}。只用于{c.only_for}。</li>)}
          </ul>
        </section>
      )}
      {style.avoid.length > 0 && (
        <section className={stack('xs')}>
          <h3 className="text-sm font-medium">要避开</h3>
          <ul className={cn(stack('xs'), 'list-disc pl-5 text-sm')}>{style.avoid.map(a => <li key={a}>{a}</li>)}</ul>
        </section>
      )}
      {button}
    </div>
  )
}
