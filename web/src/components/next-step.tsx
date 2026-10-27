// The one "what next" strip under every page header. It reads the same workflow the overview page draws, so the three
// progress views (overview, roster steps, character steps) point at one answer.
import { useNavigate, useRouterState } from '@tanstack/react-router'
import { ArrowRightIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { useRoster } from '@/queries'
import { useWorkflow } from '@/workflow'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

export function NextStep({ pid }: { pid: string }) {
  const navigate = useNavigate()
  const { data: wf } = useWorkflow(pid)
  const { data: roster = [] } = useRoster(pid)
  const onCharacter = useRouterState({ select: st => /\/c\/[^/]+\/?$/.test(st.location.pathname) })
  // reference and pipeline pages are not where the next step gets done (the pipeline page states it itself): the strip stays on the
  // asset pages
  const quiet = useRouterState({ select: st => /\/(workflow|world|format|export|review|spec)(\/|$)/.test(st.location.pathname) })
  if (!wf || quiet) return null
  const node = wf.nodes.find(n => n.state === 'active')
  if (!node) return null
  // a character page carries its own step bar for exactly these steps: do not say the same thing twice
  if (onCharacter && ['sheets', 'views', 'gviews', 'cells'].includes(node.id)) return null

  // The steps that happen on a character's page open the first character that still needs that step.
  const built = roster.filter(e => e.character_id)
  const cid = node.id === 'sheets' ? built.find(e => !e.sheet_id)?.character_id
    : node.id === 'views' || node.id === 'gviews' || node.id === 'cells' ? built.find(e => e.sheet_id)?.character_id
    : undefined
  const go = () => {
    if (cid) navigate({ to: '/p/$pid/c/$cid', params: { pid, cid } })
    else if (node.page === '') navigate({ to: '/p/$pid', params: { pid } })
    else navigate({ to: `/p/${pid}/${node.page}` as '/' })
  }

  return (
    <div className={cn(row('sm', { align: 'center' }), 'shrink-0 border-b bg-muted/40 px-4 py-2 text-sm')} data-testid="next-step">
      <span className="shrink-0 text-muted-foreground">下一步</span>
      <span className="shrink-0 font-medium">{node.label}</span>
      <span className="min-w-0 flex-1 truncate text-muted-foreground">{node.hint}</span>
      <Button size="sm" variant="outline" onClick={go}>去处理<ArrowRightIcon data-icon="inline-end" /></Button>
    </div>
  )
}
