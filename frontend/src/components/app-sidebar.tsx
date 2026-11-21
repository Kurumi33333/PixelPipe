// shadcn sidebar wired to PixelPipe data.
import { Link, useMatchRoute } from '@tanstack/react-router'
import { GridIcon, ListChecksIcon, SparklesIcon, Trash2Icon, UploadIcon } from 'lucide-react'
import type * as React from 'react'
import { NavWorld } from '@/components/nav-world'
import { NavCharacters } from '@/components/nav-characters'
import { NavStatus } from '@/components/nav-status'
import { ProjectSwitcher } from '@/components/project-switcher'
import {
  Sidebar, SidebarContent, SidebarFooter, SidebarGroup, SidebarHeader, SidebarMenu, SidebarMenuBadge,
  SidebarMenuButton, SidebarMenuItem,
} from '@/components/ui/sidebar'
import { useRoster } from '@/queries'

export function AppSidebar({ pid, onNewProject, ...props }: React.ComponentProps<typeof Sidebar> & {
  pid: string
  onNewProject: () => void
}) {
  const match = useMatchRoute()
  const { data: roster = [] } = useRoster(pid)
  const unbuilt = roster.filter(e => e.stage === 'new').length
  return (
    <Sidebar collapsible="offcanvas" {...props}>
      <SidebarHeader>
        <ProjectSwitcher pid={pid} onNewProject={onNewProject} />
      </SidebarHeader>
      <SidebarContent>
        {pid && (
          <SidebarGroup>
            <SidebarMenu>
              <NavWorld pid={pid} />
              <SidebarMenuItem>
                <SidebarMenuButton tooltip={`资产设定集 ${roster.length}`} isActive={!!match({ to: '/p/$pid/roster', params: { pid } })}
                  render={<Link to="/p/$pid/roster" params={{ pid }} />}>
                  <ListChecksIcon /><span>资产设定集</span>
                </SidebarMenuButton>
                {unbuilt > 0 && <SidebarMenuBadge className="tabular-nums">{unbuilt}</SidebarMenuBadge>}
              </SidebarMenuItem>
            </SidebarMenu>
          </SidebarGroup>
        )}
        {pid && <NavCharacters pid={pid} />}
        {pid && (
          <SidebarGroup className="mt-auto">
            <SidebarMenu>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="特效库：浏览、换色、入库" isActive={!!match({ to: '/p/$pid/effects', params: { pid } })}
                  render={<Link to="/p/$pid/effects" params={{ pid }} />}>
                  <SparklesIcon /><span>特效库</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="素材库：搜索并收藏 CC0 像素小图" isActive={!!match({ to: '/p/$pid/atlas', params: { pid } })}
                  render={<Link to="/p/$pid/atlas" params={{ pid }} />}>
                  <GridIcon /><span>素材库</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>

                <SidebarMenuButton tooltip="导出资产包：下载 zip" isActive={!!match({ to: '/p/$pid/export', params: { pid } })}

                  render={<Link to="/p/$pid/export" params={{ pid }} />}>

                  <UploadIcon /><span>导出资产包</span>

                </SidebarMenuButton>

              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="回收站：恢复或彻底删除已删内容" isActive={!!match({ to: '/p/$pid/trash', params: { pid } })}
                  render={<Link to="/p/$pid/trash" params={{ pid }} />}>
                  <Trash2Icon /><span>回收站</span>
                </SidebarMenuButton>
              </SidebarMenuItem>

            </SidebarMenu>
          </SidebarGroup>
        )}
      </SidebarContent>
      <SidebarFooter>
        <NavStatus />
      </SidebarFooter>
    </Sidebar>
  )
}
