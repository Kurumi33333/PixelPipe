// Project assets on shelves (人物 / 生物 / 建筑 / 植物 / 场景道具 / 贴花与天空), each with its asset-matrix progress.
// The shelves are the roster's categories: built assets plus the entries reserved there and not built yet. Nothing is created
// here - a new asset gets its place in the 资产设定集 first and is built from there.
import { Link, useParams } from '@tanstack/react-router'
import { BirdIcon, BoxIcon, ChevronRightIcon, CircleDashedIcon, HouseIcon, ListChecksIcon, StickerIcon, TreePineIcon, UserRoundIcon, type LucideIcon } from 'lucide-react'
import { useMemo } from 'react'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import {
  SidebarGroup, SidebarGroupLabel, SidebarMenu, SidebarMenuBadge, SidebarMenuButton, SidebarMenuItem,
} from '@/components/ui/sidebar'
import { CATEGORY_LABEL, type AssetCategory, type CharacterSummary } from '@/api'
import { useCharacters, useRoster } from '@/queries'

const ICON: Record<AssetCategory, LucideIcon> = {
  character: UserRoundIcon, creature: BirdIcon, building: HouseIcon, plant: TreePineIcon, prop: BoxIcon, decal: StickerIcon,
}

/** Assets grouped by category in display order; empty shelves are left out. */
export function useShelves(chars: CharacterSummary[]) {
  return useMemo(() => (Object.keys(CATEGORY_LABEL) as AssetCategory[])
    .map(k => [k, chars.filter(c => (c.category ?? 'prop') === k)] as const)
    .filter(([, list]) => list.length > 0), [chars])
}

export function NavCharacters({ pid }: { pid: string }) {
  const params = useParams({ strict: false }) as { cid?: string }
  const { data: chars = [] } = useCharacters(pid)
  const { data: roster = [] } = useRoster(pid)
  const unbuilt = roster.filter(e => e.stage === 'new')
  const reserved = (cat: AssetCategory) => unbuilt.filter(e => e.category === cat).length
  const shelves = useMemo(() => (Object.keys(CATEGORY_LABEL) as AssetCategory[])
    .map(k => [k, chars.filter(c => (c.category ?? 'prop') === k)] as const)
    .filter(([k, list]) => list.length > 0 || unbuilt.some(e => e.category === k)), [chars, unbuilt])

  return (
    <>
      {shelves.map(([cat, list]) => {
        const done = list.filter(c => c.progress.total > 0 && c.progress.approved === c.progress.total).length
        const waiting = reserved(cat)
        const Icon = ICON[cat]
        // characters start open; other shelves open when they hold the current page
        const open = cat === 'character' || list.some(c => c.id === params.cid)
        return (
          <Collapsible key={cat} defaultOpen={open}>
            <SidebarGroup className="py-0">
              <SidebarGroupLabel render={<CollapsibleTrigger />} data-testid="asset-shelf"
                className="group/shelf gap-1.5 hover:bg-sidebar-accent hover:text-sidebar-accent-foreground">
                <ChevronRightIcon className="transition-transform group-data-[panel-open]/shelf:rotate-90" />
                {CATEGORY_LABEL[cat]}
                <span className="ml-auto tabular-nums" title={`${done} 个已完成 / 共 ${list.length + waiting} 个（含 ${waiting} 个待建）`}>{done}/{list.length + waiting}</span>
              </SidebarGroupLabel>
              <CollapsibleContent>
                <SidebarMenu>
                  {list.map(c => {
                    const p = c.progress
                    return (
                      <SidebarMenuItem key={c.id}>
                        <SidebarMenuButton tooltip={`${c.name} · ${p.approved}/${p.total}`} isActive={params.cid === c.id}
                          render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: c.id }} />}>
                          <Icon />
                          <span className="truncate">{c.name}</span>
                        </SidebarMenuButton>
                        {p.total > 0 && <SidebarMenuBadge className="tabular-nums">{p.approved}/{p.total}</SidebarMenuBadge>}
                      </SidebarMenuItem>
                    )
                  })}
                  {waiting > 0 && (
                    <SidebarMenuItem>
                      <SidebarMenuButton tooltip={`${waiting} 个在设定集里预留、还没建成`} className="text-muted-foreground"
                        render={<Link to="/p/$pid/roster" params={{ pid }} />}>
                        <CircleDashedIcon /><span>{waiting} 个待建</span>
                      </SidebarMenuButton>
                    </SidebarMenuItem>
                  )}
                </SidebarMenu>
              </CollapsibleContent>
            </SidebarGroup>
          </Collapsible>
        )
      })}
      <SidebarGroup className="pt-0">
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton tooltip="新资产先在资产设定集里预留，再从那里创建" className="text-muted-foreground"
              render={<Link to="/p/$pid/roster" params={{ pid }} />} data-testid="sidebar-roster-link">
              <ListChecksIcon /><span>在设定集里加资产</span>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarGroup>
    </>
  )
}
