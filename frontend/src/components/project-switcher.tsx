// Adapted from the shadcn sidebar-07 TeamSwitcher: teams -> PixelPipe projects.
import { useNavigate } from '@tanstack/react-router'
import { ChevronsUpDownIcon, PlusIcon, BoxesIcon } from 'lucide-react'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuGroup, DropdownMenuItem, DropdownMenuLabel,
  DropdownMenuSeparator, DropdownMenuShortcut, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem, useSidebar } from '@/components/ui/sidebar'
import { useProjects } from '@/queries'

export function ProjectSwitcher({ pid, onNewProject }: { pid: string; onNewProject: () => void }) {
  const { isMobile } = useSidebar()
  const navigate = useNavigate()
  const { data: projects = [] } = useProjects()
  const active = projects.find(p => p.id === pid)

  return (
    <SidebarMenu>
      <SidebarMenuItem>
        <DropdownMenu>
          <DropdownMenuTrigger
            render={<SidebarMenuButton size="lg" className="data-open:bg-sidebar-accent data-open:text-sidebar-accent-foreground" />}
          >
            <div className="flex aspect-square size-8 items-center justify-center rounded-lg bg-sidebar-primary text-sidebar-primary-foreground">
              <BoxesIcon />
            </div>
            <div className="grid flex-1 text-left text-sm leading-tight">
              <span className="truncate font-medium">{active?.name ?? '选择项目'}</span>
              <span className="truncate text-xs text-muted-foreground">PixelPipe · {pid || '—'}</span>
            </div>
            <ChevronsUpDownIcon className="ml-auto" />
          </DropdownMenuTrigger>
          <DropdownMenuContent className="w-64" align="start" side={isMobile ? 'bottom' : 'right'} sideOffset={4}>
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
