// shadcn sidebar-07 shell ("collapses to icons"), wired to PixelPipe data.
import { Link, useMatchRoute } from '@tanstack/react-router'
import { GlobeIcon, InboxIcon, LayoutDashboardIcon, ListChecksIcon, RulerIcon, ScrollTextIcon, UploadIcon, WorkflowIcon } from 'lucide-react'
import type * as React from 'react'
import { NavCharacters } from '@/components/nav-characters'
import { NavStatus } from '@/components/nav-status'
import { ProjectSwitcher } from '@/components/project-switcher'
import {
  Sidebar, SidebarContent, SidebarFooter, SidebarGroup, SidebarGroupLabel, SidebarHeader, SidebarMenu, SidebarMenuBadge,
  SidebarMenuButton, SidebarMenuItem, SidebarRail,
} from '@/components/ui/sidebar'
import { useReview, useRoster } from '@/queries'

export function AppSidebar({ pid, onNewProject, ...props }: React.ComponentProps<typeof Sidebar> & {
  pid: string
  onNewProject: () => void
}) {
  const match = useMatchRoute()
  const { data: review = [] } = useReview(pid)
  const { data: roster = [] } = useRoster(pid)
  const unbuilt = roster.filter(e => e.stage === 'new').length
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
                <SidebarMenuButton tooltip="流程总览" isActive={!!match({ to: '/p/$pid/workflow', params: { pid } })}
                  render={<Link to="/p/$pid/workflow" params={{ pid }} />}>
                  <WorkflowIcon /><span>流程总览</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="资产概览" isActive={!!match({ to: '/p/$pid', params: { pid } })}
                  render={<Link to="/p/$pid" params={{ pid }} />}>
                  <LayoutDashboardIcon /><span>资产概览</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="世界观" isActive={!!match({ to: '/p/$pid/world', params: { pid } })}
                  render={<Link to="/p/$pid/world" params={{ pid }} />}>
                  <GlobeIcon /><span>世界观</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip={`资产设定集 ${roster.length}`} isActive={!!match({ to: '/p/$pid/roster', params: { pid } })}
                  render={<Link to="/p/$pid/roster" params={{ pid }} />}>
                  <ListChecksIcon /><span>资产设定集</span>
                </SidebarMenuButton>
                {unbuilt > 0 && <SidebarMenuBadge className="tabular-nums">{unbuilt}</SidebarMenuBadge>}
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip={`审核收件箱 ${review.length}`} isActive={!!match({ to: '/p/$pid/review', params: { pid } })}
                  render={<Link to="/p/$pid/review" params={{ pid }} />}>
                  <InboxIcon /><span>审核收件箱</span>
                </SidebarMenuButton>
                {review.length > 0 && <SidebarMenuBadge className="tabular-nums">{review.length}</SidebarMenuBadge>}
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="制作规格：尺寸、帧格、动画表" isActive={!!match({ to: '/p/$pid/format', params: { pid } })}
                  render={<Link to="/p/$pid/format" params={{ pid }} />}>
                  <RulerIcon /><span>制作规格</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="提示词手册：每次抽卡发出的提示词和参考图" isActive={!!match({ to: '/p/$pid/prompts', params: { pid } })}
                  render={<Link to="/p/$pid/prompts" params={{ pid }} />}>
                  <ScrollTextIcon /><span>提示词手册</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
              <SidebarMenuItem>
                <SidebarMenuButton tooltip="导出到 Unity" isActive={!!match({ to: '/p/$pid/export', params: { pid } })}
                  render={<Link to="/p/$pid/export" params={{ pid }} />}>
                  <UploadIcon /><span>导出到 Unity</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
            </SidebarMenu>
          </SidebarGroup>
        )}
        {pid && <NavCharacters pid={pid} />}
      </SidebarContent>
      <SidebarFooter>
        <NavStatus />
      </SidebarFooter>
      <SidebarRail />
    </Sidebar>
  )
}
