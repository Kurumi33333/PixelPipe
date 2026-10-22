// Characters of the project with their asset-matrix progress (replaces the old task list).
import { Link, useParams } from '@tanstack/react-router'
import { PlusIcon, RefreshCwIcon, UserRoundIcon } from 'lucide-react'
import {
  SidebarGroup, SidebarGroupAction, SidebarGroupLabel, SidebarMenu, SidebarMenuBadge, SidebarMenuButton, SidebarMenuItem,
} from '@/components/ui/sidebar'
import { useCharacters, useProjectMutations } from '@/queries'

export function NavCharacters({ pid, onNewCharacter }: { pid: string; onNewCharacter: () => void }) {
  const params = useParams({ strict: false }) as { cid?: string }
  const { data: chars = [] } = useCharacters(pid)
  const { syncCharacters } = useProjectMutations(pid)

  return (
    <SidebarGroup>
      <SidebarGroupLabel>角色</SidebarGroupLabel>
      <SidebarGroupAction title="从 characters/*.json 同步角色" onClick={() => syncCharacters.mutate()}>
        <RefreshCwIcon /><span className="sr-only">同步角色</span>
      </SidebarGroupAction>
      <SidebarMenu>
        {chars.map(c => {
          const p = c.progress
          return (
            <SidebarMenuItem key={c.id}>
              <SidebarMenuButton tooltip={`${c.name} · ${p.approved}/${p.total}`} isActive={params.cid === c.id}
                render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: c.id }} />}>
                <UserRoundIcon />
                <span className="truncate">{c.name}</span>
              </SidebarMenuButton>
              {p.total > 0 && <SidebarMenuBadge className="tabular-nums">{p.approved}/{p.total}</SidebarMenuBadge>}
            </SidebarMenuItem>
          )
        })}
        <SidebarMenuItem>
          <SidebarMenuButton tooltip="新建角色" onClick={onNewCharacter} className="text-muted-foreground">
            <PlusIcon /><span>新建角色</span>
          </SidebarMenuButton>
        </SidebarMenuItem>
      </SidebarMenu>
    </SidebarGroup>
  )
}
