// Adapted from the shadcn sidebar-07 TeamSwitcher: teams -> PixelPipe projects.
import { useMatchRoute, useNavigate } from '@tanstack/react-router'
import { ChevronsUpDownIcon, PlusIcon, BoxesIcon, DownloadIcon, Trash2Icon } from 'lucide-react'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuGroup, DropdownMenuItem, DropdownMenuLabel,
  DropdownMenuSeparator, DropdownMenuShortcut, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem, useSidebar } from '@/components/ui/sidebar'
import { useProjects } from '@/queries'

export function ProjectSwitcher({ pid, onNewProject }: { pid: string; onNewProject: () => void }) {
  const { isMobile } = useSidebar()
  const navigate = useNavigate()
  const match = useMatchRoute()
  const section = pid && (match({ to: '/p/$pid/export', params: { pid } }) ? '导出资产包'
    : match({ to: '/p/$pid/trash', params: { pid } }) ? '回收站' : null)
  const { data: projects = [] } = useProjects()
  const active = projects.find(p => p.id === pid)

  return (
    <SidebarMenu>
      <SidebarMenuItem>
        <DropdownMenu>
          <DropdownMenuTrigger
            title="切换项目、导出资产包或打开回收站"
            render={<SidebarMenuButton size="lg" className="data-open:button-surface data-open:bg-sidebar-accent data-open:text-sidebar-accent-foreground" />}
          >
            <img src="/pixelpipe-icon.svg" alt="" width={32} height={32} className="size-8 shrink-0" />
            <div className="grid flex-1 text-left text-sm leading-tight">
              <span className="truncate font-medium">{active?.name ?? '选择项目'}</span>
              <span className="truncate text-xs text-muted-foreground">{section || `PixelPipe · ${pid || '—'}`}</span>
            </div>
            <ChevronsUpDownIcon className="ml-auto" />
          </DropdownMenuTrigger>
          <DropdownMenuContent className="w-64" align="start" side={isMobile ? 'bottom' : 'right'} sideOffset={4}>
            {pid && <>
              <DropdownMenuGroup>
                <DropdownMenuLabel>当前项目</DropdownMenuLabel>
                <DropdownMenuItem onClick={() => navigate({ to: '/p/$pid/export', params: { pid } })}>
                  <DownloadIcon />导出资产包
                </DropdownMenuItem>
                <DropdownMenuItem onClick={() => navigate({ to: '/p/$pid/trash', params: { pid } })}>
                  <Trash2Icon />回收站
                </DropdownMenuItem>
              </DropdownMenuGroup>
              <DropdownMenuSeparator />
            </>}
            <DropdownMenuGroup>
              <DropdownMenuLabel className="text-xs text-muted-foreground">项目</DropdownMenuLabel>
              {projects.map((p, i) => (
                <DropdownMenuItem key={p.id} className="gap-2 p-2" onClick={() => navigate({ to: '/p/$pid', params: { pid: p.id } })}>
                  <div className="flex size-6 items-center justify-center rounded-md border"><BoxesIcon className="size-3.5" /></div>
                  <span className="truncate">{p.name}</span>
                  {i < 9 && <DropdownMenuShortcut>{p.id === pid ? '当前' : ''}</DropdownMenuShortcut>}
                </DropdownMenuItem>
              ))}
            </DropdownMenuGroup>
            <DropdownMenuSeparator />
            <DropdownMenuGroup>
              <DropdownMenuItem className="gap-2 p-2" onClick={onNewProject}>
                <div className="flex size-6 items-center justify-center rounded-md border bg-transparent"><PlusIcon className="size-4" /></div>
                <div className="font-medium text-muted-foreground">新建项目</div>
              </DropdownMenuItem>
            </DropdownMenuGroup>
          </DropdownMenuContent>
        </DropdownMenu>
      </SidebarMenuItem>
    </SidebarMenu>
  )
}
