// App shell: shadcn sidebar-07 (collapsible to icons) + inset page with a header
// (sidebar trigger, breadcrumb, command palette button, theme toggle).
import { Link, useMatchRoute, useNavigate, useParams, useRouterState } from '@tanstack/react-router'
import { SearchIcon } from 'lucide-react'
import { Fragment, useState, type ReactNode } from 'react'
import { AppSidebar } from '@/components/app-sidebar'
import { CommandMenu } from '@/components/command-menu'
import { NextStep } from '@/components/next-step'
import { NewProjectDialog } from '@/components/new-project-dialog'
import { ThemeToggle } from '@/components/theme-toggle'
import {
  Breadcrumb, BreadcrumbItem, BreadcrumbLink, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator,
} from '@/components/ui/breadcrumb'
import { Button } from '@/components/ui/button'
import { Kbd } from '@/components/ui/kbd'
import { ScrollArea } from '@/components/ui/scroll-area'
import { Separator } from '@/components/ui/separator'
import { SidebarInset, SidebarProvider, SidebarTrigger } from '@/components/ui/sidebar'
import { DIR_LABEL } from './api'
import { useCharacter, useCharacters, useProjects, useSpecs } from './queries'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

export function AppShell({ pid, children }: { pid: string; children?: ReactNode }) {
  const navigate = useNavigate()
  const [cmdOpen, setCmdOpen] = useState(false)
  const [newProject, setNewProject] = useState(false)
  // Pages that lay themselves out to exactly one screen (and scroll inside their own panels) vs pages that scroll as a whole.
  const fit = useRouterState({ select: st => /\/c\/[^/]+\/?$|\/review\/?$|\/prompts\/?$/.test(st.location.pathname) })

  return (
    // The window never scrolls: pages either fit one screen (`fit`) or scroll inside an overlay ScrollArea.
    <SidebarProvider className="h-svh overflow-hidden">
      <AppSidebar pid={pid} onNewProject={() => setNewProject(true)} />
      <SidebarInset className="min-h-0 min-w-0 overflow-hidden">
        <header className={cn(row('sm', { align: 'center' }), 'sticky top-0 z-10 h-14 shrink-0 border-b bg-background/80 px-4 backdrop-blur')}>
          <SidebarTrigger className="-ml-1" />
          <Separator orientation="vertical" className="mr-2 data-vertical:h-4 data-vertical:self-auto" />
          <Crumbs pid={pid} />
          <div className={cn(row('xs', { align: 'center' }), 'ml-auto')}>
            <Button variant="outline" size="sm" className="w-56 justify-start text-muted-foreground" onClick={() => setCmdOpen(true)}>
              <SearchIcon data-icon="inline-start" />搜索或执行…
              <Kbd className="ml-auto">Ctrl K</Kbd>
            </Button>
            <ThemeToggle />
          </div>
        </header>
        {pid && <NextStep pid={pid} />}
        {fit
          ? <div className="min-h-0 flex-1 p-6">{children}</div>
          : <ScrollArea className="min-h-0 flex-1"><div className="p-6">{children}</div></ScrollArea>}
      </SidebarInset>

      <CommandMenu pid={pid} open={cmdOpen} onOpenChange={setCmdOpen} onNewProject={() => setNewProject(true)} />
      <NewProjectDialog open={newProject} onOpenChange={setNewProject}
        onCreated={id => { setNewProject(false); navigate({ to: '/p/$pid', params: { pid: id } }) }} />
    </SidebarProvider>
  )
}

function Crumbs({ pid }: { pid: string }) {
  const params = useParams({ strict: false }) as { sid?: string; cid?: string }
  const match = useMatchRoute()
  const { data: projects = [] } = useProjects()
  const { data: specs = [] } = useSpecs(pid)
  const { data: chars = [] } = useCharacters(pid)
  const project = projects.find(p => p.id === pid)
  const spec = specs.find(s => String(s.id) === params.sid)
  const cid = spec?.character_id ?? params.cid
  const ch = cid ? chars.find(c => c.id === cid) : undefined
  const { data: detail } = useCharacter(pid, spec?.character_id ?? '')

  const items: { label: string; link?: 'project' | 'character' }[] = [{ label: project?.name ?? pid, link: 'project' }]
  if (cid) items.push({ label: ch?.name ?? cid, link: 'character' })
  if (spec) items.push({ label: `${detail?.clip_labels[spec.clip] ?? spec.clip} · ${DIR_LABEL[spec.direction] ?? spec.direction}` })
  if (match({ to: '/p/$pid/workflow', params: { pid } })) items.push({ label: '流程总览' })
  if (match({ to: '/p/$pid/review', params: { pid } })) items.push({ label: '审核收件箱' })
  if (match({ to: '/p/$pid/prompts', params: { pid } })) items.push({ label: '提示词手册' })

  if (!pid) return null
  return (
    <Breadcrumb className="min-w-0">
      <BreadcrumbList className="flex-nowrap">
        {items.map((it, i) => (
          <Fragment key={i}>
            {i > 0 && <BreadcrumbSeparator className="hidden md:block" />}
            <BreadcrumbItem className={i < items.length - 1 ? 'hidden min-w-0 md:inline-flex [&>*]:truncate' : 'min-w-0 [&>*]:truncate'}>
              {i === items.length - 1
                ? <BreadcrumbPage>{it.label}</BreadcrumbPage>
                : it.link === 'character' && cid
                  ? <BreadcrumbLink render={<Link to="/p/$pid/c/$cid" params={{ pid, cid }} />}>{it.label}</BreadcrumbLink>
                  : <BreadcrumbLink render={<Link to="/p/$pid" params={{ pid }} />}>{it.label}</BreadcrumbLink>}
            </BreadcrumbItem>
          </Fragment>
        ))}
      </BreadcrumbList>
    </Breadcrumb>
  )
}
