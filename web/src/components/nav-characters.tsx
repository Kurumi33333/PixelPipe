// Project assets on shelves (人物 / 生物 / 建筑 / 植物 / 场景道具 / 贴花), each with its asset-matrix progress.
import { Link, useParams } from '@tanstack/react-router'
import { BirdIcon, BoxIcon, ChevronRightIcon, HouseIcon, PlusIcon, RefreshCwIcon, StickerIcon, TreePineIcon, UserRoundIcon, type LucideIcon } from 'lucide-react'
import { useMemo } from 'react'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import {
  SidebarGroup, SidebarGroupLabel, SidebarMenu, SidebarMenuBadge, SidebarMenuButton, SidebarMenuItem,
} from '@/components/ui/sidebar'
import { CATEGORY_LABEL, type AssetCategory, type CharacterSummary } from '@/api'
import { useCharacters, useProjectMutations } from '@/queries'

const ICON: Record<AssetCategory, LucideIcon> = {
  character: UserRoundIcon, creature: BirdIcon, building: HouseIcon, plant: TreePineIcon, prop: BoxIcon, decal: StickerIcon,
}

/** Assets grouped by category in display order; empty shelves are left out. */
export function useShelves(chars: CharacterSummary[]) {
  return useMemo(() => (Object.keys(CATEGORY_LABEL) as AssetCategory[])
    .map(k => [k, chars.filter(c => (c.category ?? 'prop') === k)] as const)
    .filter(([, list]) => list.length > 0), [chars])
}

export function NavCharacters({ pid, onNewCharacter }: { pid: string; onNewCharacter: () => void }) {
  const params = useParams({ strict: false }) as { cid?: string }
  const { data: chars = [] } = useCharacters(pid)
  const { syncCharacters } = useProjectMutations(pid)
  const shelves = useShelves(chars)

  return (
    <>
      {shelves.map(([cat, list]) => {
        const done = list.filter(c => c.progress.total > 0 && c.progress.approved === c.progress.total).length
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
                <span className="ml-auto tabular-nums">{done}/{list.length}</span>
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
                </SidebarMenu>
              </CollapsibleContent>
            </SidebarGroup>
          </Collapsible>
        )
      })}
      <SidebarGroup className="pt-0">
        <SidebarMenu>
          <SidebarMenuItem>
            <SidebarMenuButton tooltip="新建资产" onClick={onNewCharacter} className="text-muted-foreground">
              <PlusIcon /><span>新建资产</span>
            </SidebarMenuButton>
          </SidebarMenuItem>
          <SidebarMenuItem>
            <SidebarMenuButton tooltip="从 characters/*.json 同步资产" onClick={() => syncCharacters.mutate()} className="text-muted-foreground">
              <RefreshCwIcon /><span>同步资产</span>
            </SidebarMenuButton>
          </SidebarMenuItem>
        </SidebarMenu>
      </SidebarGroup>
    </>
  )
}
