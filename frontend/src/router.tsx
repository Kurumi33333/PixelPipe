// Code-based TanStack Router: every project / spec / open editor has its own URL.
//   /                        -> first project
//   /p/$pid                  -> redirects to the asset roster
//   /p/$pid/effects          -> effect library (pixelfx)
//   /p/$pid/atlas            -> sprite atlas (search + collect CC0 16x16 sprites)
//   /p/$pid/export           -> export asset pack (zip)
//   /p/$pid/trash            -> recycle bin: restore or really delete what was deleted (§576)
//   /p/$pid/world           -> world-building document (design level 2)
//   /p/$pid/roster           -> asset roster (design level 3)
//   /p/$pid/c/$cid           -> character: bible, identity anchor, fill, asset matrix
import { createRootRoute, createRoute, createRouter, Navigate, Outlet } from '@tanstack/react-router'
import { AtlasPage } from './AtlasPage'
import { AppShell } from './AppShell'
import { CharacterPage } from './CharacterPage'
import { EffectsPage } from './EffectsPage'
import { ExportPage } from './ExportPage'
import { GridRoomPage } from './GridRoomPage'
import { RosterPage } from './RosterPage'
import { ToolsPage } from './ToolsPage'
import { TrashPage } from './TrashPage'
import { WorldPage } from './WorldPage'
import { useProjects } from './queries'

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
  component: function ProjectHome() {
    const { pid } = projectRoute.useParams()
    return <Navigate to="/p/$pid/roster" params={{ pid }} replace />   // no overview page: the flow starts at the asset roster
  },
})

const characterRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'c/$cid',
  validateSearch: (s: Record<string, unknown>): { spec?: number; sheet?: number } => ({
    spec: typeof s.spec === 'number' ? s.spec : undefined,
    sheet: typeof s.sheet === 'number' ? s.sheet : undefined,
  }),
  component: function CharacterRoute() {
    const { pid, cid } = characterRoute.useParams()
    return <CharacterPage key={`${pid}-${cid}`} pid={pid} cid={cid} />
  },
})

const worldRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'world',
  validateSearch: (s: Record<string, unknown>): { doc?: string } => ({ doc: typeof s.doc === 'string' ? s.doc : undefined }),
  component: function WorldRoute() {
    const { pid } = worldRoute.useParams()
    const { doc } = worldRoute.useSearch()
    return <WorldPage key={pid} pid={pid} doc={doc} />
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

const effectsRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'effects',
  component: function EffectsRoute() {
    const { pid } = effectsRoute.useParams()
    return <EffectsPage key={pid} pid={pid} />
  },
})

const atlasRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'atlas',
  component: function AtlasRoute() {
    const { pid } = atlasRoute.useParams()
    return <AtlasPage key={pid} pid={pid} />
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

const trashRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'trash',
  component: function TrashRoute() {
    const { pid } = trashRoute.useParams()
    return <TrashPage key={pid} pid={pid} />
  },
})

const toolsRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'tools',
  validateSearch: (s: Record<string, unknown>): { texture?: string; panel?: 'normal' | 'generate'; draft?: number } => ({
    texture: typeof s.texture === 'string' ? s.texture : undefined,
    panel: s.panel === 'normal' || s.panel === 'generate' ? s.panel : undefined,
    draft: typeof s.draft === 'number' ? s.draft : undefined,
  }),
  component: function ToolsRoute() {
    const { pid } = toolsRoute.useParams()
    return <ToolsPage key={pid} pid={pid} />
  },
})

const gridroomRoute = createRoute({
  getParentRoute: () => projectRoute,
  path: 'gridroom',
  component: function GridroomRoute() {
    const { pid } = gridroomRoute.useParams()
    return <GridRoomPage key={pid} pid={pid} />
  },
})

const routeTree = rootRoute.addChildren([indexRoute, projectRoute.addChildren([overviewRoute, worldRoute, rosterRoute, characterRoute, effectsRoute, atlasRoute, toolsRoute, gridroomRoute, exportRoute, trashRoute])])

export const router = createRouter({ routeTree, defaultPreload: 'intent' })

declare module '@tanstack/react-router' {
  interface Register { router: typeof router }
}
