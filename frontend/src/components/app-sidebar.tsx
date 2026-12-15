// shadcn sidebar wired to PixelPipe data.
import { Link, useMatchRoute } from '@tanstack/react-router'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { LibraryIcon, GridIcon, ListChecksIcon, SparklesIcon, WrenchIcon } from 'lucide-react'
import * as React from 'react'
import { ScrollHint } from '@/components/scroll-hint'
import { NavWorld } from '@/components/nav-world'
import { NavCharacters } from '@/components/nav-characters'
import { NavStatus } from '@/components/nav-status'
import { ProjectSwitcher } from '@/components/project-switcher'
import {
  Sidebar, SidebarContent, SidebarFooter, SidebarGroup, SidebarHeader, SidebarMenu, SidebarMenuBadge,
  SidebarMenuButton, SidebarMenuChevron, SidebarMenuItem, SidebarMenuSub, SidebarMenuSubButton, SidebarMenuSubItem, SidebarMenuSubLabel,
} from '@/components/ui/sidebar'
import { useRoster } from '@/queries'

const libraries = [
  { to: '/p/$pid/effects', label: '特效库', icon: SparklesIcon, hint: '浏览、换色、入库' },
  { to: '/p/$pid/atlas', label: '素材库', icon: GridIcon, hint: '搜索并收藏 CC0 像素小图' },
] as const

export function AppSidebar({ pid, onNewProject, ...props }: React.ComponentProps<typeof Sidebar> & {
  pid: string
  onNewProject: () => void
}) {
  const match = useMatchRoute()
  const { data: roster = [] } = useRoster(pid)
  const library = libraries.some(({ to }) => match({ to, params: { pid } }))
  const [expanded, setExpanded] = React.useState(library)
  const unbuilt = roster.filter(e => e.stage === 'new').length
  return (
    <Sidebar collapsible="offcanvas" {...props}>
      <SidebarHeader>
        <ProjectSwitcher pid={pid} onNewProject={onNewProject} />
      </SidebarHeader>
      <SidebarContent className="overflow-hidden">
        <ScrollHint className="flex-1">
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
        </ScrollHint>
      </SidebarContent>
      {pid && (
        <SidebarGroup className="shrink-0 border-t border-sidebar-border">
          <SidebarMenu>
            <SidebarMenuItem>
              <SidebarMenuButton tooltip="实用工具：贴图生成与验收、128px 像素化、法线生成与导出" isActive={!!match({ to: '/p/$pid/tools', params: { pid } })}
                render={<Link to="/p/$pid/tools" params={{ pid }} />}>
                <WrenchIcon /><span>实用工具</span>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <SidebarMenuItem>
              <SidebarMenuButton tooltip="关卡网格：绘制地形高度、地表与建筑布局" isActive={!!match({ to: '/p/$pid/gridroom', params: { pid } })}
                render={<Link to="/p/$pid/gridroom" params={{ pid }} />}>
                <GridIcon /><span>关卡网格</span>
              </SidebarMenuButton>
            </SidebarMenuItem>
            <Collapsible render={<SidebarMenuItem />} open={expanded} onOpenChange={setExpanded}>
              <CollapsibleTrigger render={<SidebarMenuButton isActive={library && !expanded} tooltip="特效、模型与像素素材" />}>
                <LibraryIcon /><SidebarMenuSubLabel>资源库</SidebarMenuSubLabel>
                <SidebarMenuChevron />
              </CollapsibleTrigger>
              <CollapsibleContent>
                <SidebarMenuSub>
                  {libraries.map(({ to, label, icon: Icon, hint }) => (
                    <SidebarMenuSubItem key={to}>
                      <SidebarMenuSubButton title={hint} isActive={!!match({ to, params: { pid } })}
                        render={<Link to={to} params={{ pid }} />}>
                        <Icon /><SidebarMenuSubLabel>{label}</SidebarMenuSubLabel>
                      </SidebarMenuSubButton>
                    </SidebarMenuSubItem>
                  ))}
                </SidebarMenuSub>
              </CollapsibleContent>
            </Collapsible>
          </SidebarMenu>
        </SidebarGroup>
      )}
      <SidebarFooter className="shrink-0 border-t border-sidebar-border">
        <NavStatus />
      </SidebarFooter>
    </Sidebar>
  )
}
