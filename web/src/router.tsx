// Code-based TanStack Router: every project / spec / open editor has its own URL.
//   /                        -> first project
//   /p/$pid                  -> project overview (characters, art spec)
//   /p/$pid/export           -> export to Unity
//   /p/$pid/workflow         -> pipeline overview graph (流程总览)
//   /p/$pid/world           -> world-building document (design level 2)
//   /p/$pid/roster           -> asset roster (design level 3)
//   /p/$pid/c/$cid           -> character: bible, identity anchor, fill, asset matrix
//   /p/$pid/c/$cid/pixel/$candId -> pixel retouch of one still
//   /p/$pid/review           -> review inbox across characters
//   /p/$pid/spec/$sid?edit=7 -> spec page, optionally with the order editor of candidate 7
import { createRootRoute, createRoute, createRouter, Navigate, Outlet } from '@tanstack/react-router'
import { AppShell } from './AppShell'
import { CharacterPage } from './CharacterPage'
import { ExportPage } from './ExportPage'
import { FormatPage } from './FormatSpec'
import { Overview } from './Overview'
import { PixelEditPage } from './PixelEditPage'
import { RosterPage } from './RosterPage'
import { WorldPage } from './WorldPage'
import { WorkflowPage } from './WorkflowPage'
import { useProjects } from './queries'
import { ReviewPage } from './ReviewPage'
import { SpecView } from './SpecView'

const LS_PROJECT = 'pixelpipe.project'
export function rememberProject(pid: string) { try { localStorage.setItem(LS_PROJECT, pid) } catch { /* private mode */ } }
function lastProject() { try { return localStorage.getItem(LS_PROJECT) } catch { return null } }

const rootRoute = createRootRoute({ component: () => <Outlet /> })

function Home() {
  const { data } = useProjects()
  if (!data) return null
  const pid = data.find(p => p.id === lastProject())?.id ?? data[0]?.id
  return pid ? <Navigate to="/p/$pid" params={{ pid }} replace /> : <AppShell pid="" />
}

const indexRoute = createRoute({ getParentRoute: () => rootRoute, path: '/', component: Home })

export const projectRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/p/$pid',
  component: function ProjectLayout() {
    const { pid } = projectRoute.useParams()
    rememberProject(pid)
    return <AppShell pid={pid}><Outlet /></AppShell>
  },
})

const overviewRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: '/',
  component: function OverviewPage() {
    const { pid } = projectRoute.useParams()
    return <Overview pid={pid} />
  },
})

const characterRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'c/$cid',
  component: function CharacterRoute() {
    const { pid, cid } = characterRoute.useParams()
    return <CharacterPage key={`${pid}-${cid}`} pid={pid} cid={cid} />
  },
})

const pixelRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'c/$cid/pixel/$candId',
  component: function PixelRoute() {
    const { pid, candId } = pixelRoute.useParams()
    return <PixelEditPage key={`${pid}-${candId}`} pid={pid} candId={Number(candId)} />
  },
})

const workflowRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'workflow',
  component: function WorkflowRoute() {
    const { pid } = workflowRoute.useParams()
    return <WorkflowPage key={pid} pid={pid} />
  },
})

const worldRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'world',
  component: function WorldRoute() {
    const { pid } = worldRoute.useParams()
    return <WorldPage key={pid} pid={pid} />
  },
})

const rosterRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'roster',
  component: function RosterRoute() {
    const { pid } = rosterRoute.useParams()
    return <RosterPage key={pid} pid={pid} />
  },
})

const reviewRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'review',
  component: function ReviewRoute() {
    const { pid } = reviewRoute.useParams()
    return <ReviewPage pid={pid} />
  },
})

const formatRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'format',
  component: function FormatRoute() {
    const { pid } = formatRoute.useParams()
    return <FormatPage key={pid} pid={pid} />
  },
})

const exportRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'export',
  component: function ExportRoute() {
    const { pid } = exportRoute.useParams()
    return <ExportPage key={pid} pid={pid} />
  },
})

export const specRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'spec/$sid',
  validateSearch: (s: Record<string, unknown>): { edit?: number } => ({
    edit: s.edit != null && !Number.isNaN(Number(s.edit)) ? Number(s.edit) : undefined,
  }),
  component: function SpecPage() {
    const { pid, sid } = specRoute.useParams()
    return <SpecView key={`${pid}-${sid}`} pid={pid} sid={Number(sid)} />
  },
})

const routeTree = rootRoute.addChildren([indexRoute, projectRoute.addChildren([overviewRoute, workflowRoute, worldRoute, rosterRoute, characterRoute, pixelRoute, reviewRoute, formatRoute, exportRoute, specRoute])])

export const router = createRouter({ routeTree, defaultPreload: 'intent' })

declare module '@tanstack/react-router' {
  interface Register { router: typeof router }
}
