// The effect library's left column as a file tree (handbook §491): a few smart folders on top (全部 / 收藏 / 已入库 / 自制), then one
// folder per category holding its effects. A folder row filters the grid to it and folds/unfolds; an effect row picks that effect.
import { CheckIcon, FolderIcon, FolderOpenIcon, SparkleIcon } from 'lucide-react'
import { useState } from 'react'
import { row, stack } from '@/components/layout'
import { Press } from '@/components/press'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import {
  SidebarMenuChevron, SidebarMenuSub, SidebarMenuSubButton, SidebarMenuSubItem, SidebarMenuSubLabel,
} from '@/components/ui/sidebar'
import { cn } from '@/lib/utils'
import type { FxEffect } from './api'

export interface TreeFolder { id: string; label: string; items: FxEffect[]; count?: number }

interface LeafCtx { items: FxEffect[]; picked?: string; onPick: (fx: FxEffect) => void; open: ReadonlySet<string>; flip: (slug: string) => void; path: ReadonlySet<string> }

/** A folder's effects; an own effect made from another own effect in the same folder hangs under it, so a family reads as a tree.
 *  A family with variants folds: its chevron opens it, and the path down to the picked effect is always open. */
function Leaves({ ctx, parent }: { ctx: LeafCtx; parent: string | undefined }) {
  const { items, picked, onPick, open, flip, path } = ctx
  const slugs = new Set(items.filter(e => e.custom).map(e => e.slug))
  const here = items.filter(e => (parent === undefined ? !(e.parent && slugs.has(e.parent)) : e.parent === parent))
  if (!here.length) return null
  return (
    <SidebarMenuSub>
      {here.map(e => {
        const kids = e.custom && e.slug ? items.filter(x => x.parent === e.slug).length : 0
        const isOpen = !!e.slug && (open.has(e.slug) || path.has(e.slug))
        return (
          <Collapsible key={e.id} open={isOpen && kids > 0} onOpenChange={() => { if (e.slug) flip(e.slug) }} render={<SidebarMenuSubItem />}>
            <div className={cn(row('xs', { align: 'center' }), 'rounded-md text-muted-foreground hover:bg-accent hover:text-foreground', picked === e.id && 'bg-accent text-foreground')}>
              {kids > 0
                ? <CollapsibleTrigger render={<Press className="p-1.5" />}
                    aria-label={`${isOpen ? '收起' : '展开'} ${e.name} 的 ${kids} 个衍生`} title={`${kids} 个衍生`}>
                    <SidebarMenuChevron />
                  </CollapsibleTrigger>
                : null}
              <SidebarMenuSubButton render={<Press />} onClick={() => onPick(e)} title={e.name} data-testid="fx-leaf" className="flex-1 text-inherit">
                <SidebarMenuSubLabel>{e.name}</SidebarMenuSubLabel>
                {kids > 0 && !isOpen && <span className="shrink-0 text-xs tabular-nums">{kids}</span>}
                {e.status === 'adopted' && <CheckIcon className="size-3.5 shrink-0 text-pass" aria-label="已采用" />}
                {e.custom && e.status !== 'adopted' && <SparkleIcon className="size-3.5 shrink-0" aria-label="自制" />}
              </SidebarMenuSubButton>
            </div>
            {kids > 0 && <CollapsibleContent><Leaves ctx={ctx} parent={e.slug} /></CollapsibleContent>}
          </Collapsible>
        )
      })}
    </SidebarMenuSub>
  )
}

export function EffectsTree({ smart, folders, view, picked, onView, onPick }: {
  smart: { id: string; label: string; count: number }[]
  folders: TreeFolder[]
  view: string
  picked?: string
  onView: (id: string) => void
  onPick: (fx: FxEffect) => void
}) {
  const [open, setOpen] = useState<ReadonlySet<string>>(() => new Set())
  const [openFam, setOpenFam] = useState<ReadonlySet<string>>(() => new Set())
  const flip = (slug: string) => setOpenFam(s => { const n = new Set(s); if (n.has(slug)) n.delete(slug); else n.add(slug); return n })
  const toggle = (id: string) => setOpen(s => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n })
  const all = folders.flatMap(f => f.items)
  const path = new Set<string>()   // slugs of everything the picked effect descends from
  for (let e = all.find(x => x.id === picked); e?.parent; e = all.find(x => x.custom && x.slug === e!.parent)) path.add(e.parent)
  return (
    <ul className={stack('xs')} data-testid="fx-tree">
      {smart.map(s => (
        <li key={s.id}>
          <SidebarMenuSubButton render={<Press />} onClick={() => onView(s.id)} data-testid="fx-rail" isActive={view === s.id}>
            <SidebarMenuSubLabel>{s.label}</SidebarMenuSubLabel><span className="shrink-0 text-xs tabular-nums text-muted-foreground">{s.count}</span>
          </SidebarMenuSubButton>
        </li>
      ))}
      <li className="px-2 pt-2 text-xs text-muted-foreground">分类</li>
      {folders.map(f => {
        const isOpen = open.has(f.id)
        return (
          <Collapsible key={f.id} open={isOpen} onOpenChange={() => toggle(f.id)} render={<SidebarMenuSubItem />}>
            <CollapsibleTrigger render={<SidebarMenuSubButton render={<Press />} isActive={view === f.id} />}
              onClick={() => onView(f.id)} data-testid="fx-rail">
              <SidebarMenuChevron className="text-muted-foreground" />
              {isOpen ? <FolderOpenIcon className="size-3.5 shrink-0 text-muted-foreground" /> : <FolderIcon className="size-3.5 shrink-0 text-muted-foreground" />}
              <SidebarMenuSubLabel>{f.label}</SidebarMenuSubLabel><span className="shrink-0 text-xs tabular-nums text-muted-foreground">{f.items.length}</span>
            </CollapsibleTrigger>
            <CollapsibleContent>
              <Leaves ctx={{ items: f.items, picked, onPick, open: openFam, flip, path }} parent={undefined} />
            </CollapsibleContent>
          </Collapsible>
        )
      })}
    </ul>
  )
}
