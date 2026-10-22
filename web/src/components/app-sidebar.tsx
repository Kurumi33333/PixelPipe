// shadcn sidebar-07 shell ("collapses to icons"), wired to PixelPipe data.
import { Link, useMatchRoute } from '@tanstack/react-router'
import { InboxIcon, LayoutDashboardIcon, UploadIcon } from 'lucide-react'
import type * as React from 'react'
import { NavCharacters } from '@/components/nav-characters'
import { NavStatus } from '@/components/nav-status'
import { ProjectSwitcher } from '@/components/project-switcher'
import {
  Sidebar, SidebarContent, SidebarFooter, SidebarGroup, SidebarGroupLabel, SidebarHeader, SidebarMenu, SidebarMenuBadge,
  SidebarMenuButton, SidebarMenuItem, SidebarRail,
} from '@/components/ui/sidebar'
import { useReview } from '@/queries'

export function AppSidebar({ pid, onNewProject, onNewCharacter, ...props }: React.ComponentProps<typeof Sidebar> & {
  pid: string
  onNewProject: () => void
  onNewCharacter: () => void
}) {
  const match = useMatchRoute()
  const { data: review = [] } = useReview(pid)
  return (
    <Sidebar collapsible="icon" {...props}>
      <SidebarHeader>
        <ProjectSwitcher pid={pid} onNewProject={onNewProject} />
      </SidebarHeader>
      <SidebarContent>
        {pid && (
          <SidebarGroup>
            <SidebarGroupLabel>项目</SidebarGroupLabel>
            <SidebarMenu>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="概览" isActive={!!match({ to: '/p/$pid', params: { pid } })}
                  render={<Link to="/p/$pid" params={{ pid }} />}>
                  <LayoutDashboardIcon /><span>概览</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip={`审核收件箱 ${review.length}`} isActive={!!match({ to: '/p/$pid/review', params: { pid } })}
                  render={<Link to="/p/$pid/review" params={{ pid }} />}>
                  <InboxIcon /><span>审核收件箱</span>
                </SidebarMenuButton>
                {review.length > 0 && <SidebarMenuBadge className="tabular-nums">{review.length}</SidebarMenuBadge>}
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="导出到 Unity" render={<Link to="/p/$pid" params={{ pid }} hash="export" />}>
                  <UploadIcon /><span>导出到 Unity</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
            </SidebarMenu>
          </SidebarGroup>
        )}
        {pid && <NavCharacters pid={pid} onNewCharacter={onNewCharacter} />}
      </SidebarContent>
      <SidebarFooter>
        <NavStatus />
      </SidebarFooter>
      <SidebarRail />
    </Sidebar>
  )
}
