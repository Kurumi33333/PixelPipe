# PixelPipe frontend (the workbench)

React 19 + TypeScript + Vite. Dev: `npm run dev` (proxies `/api` to the backend on 8000).
Checks: `npm run typecheck`, `npm run lint`, `npm run e2e` (Playwright against an isolated backend with
simulated generation; on a machine with its own Chromium: `PW_CHROMIUM=/path/to/chromium npm run e2e`).

## Stack is fixed: one library per job

Do not add a second library for a job that already has one, and do not swap one in without a reason
written in handbook §4. Anyone (including an AI assistant) adding UI should reuse these:

| Job | Library |
|---|---|
| UI components | shadcn/ui, `base-nova` style on Base UI (`components.json`); add parts with `npx shadcn add <name>` or hand-port into `src/components/ui/` |
| Icons | `lucide-react` |
| Animation | `motion` |
| Resizable split layouts | `react-resizable-panels` via `src/components/ui/resizable.tsx` (persist with `useDefaultLayout`) |
| Drag and drop | `@dnd-kit/*` |
| Server state (everything from `/api`) | TanStack Query (`src/queries.ts`) |
| Routing and URL state | TanStack Router (`src/router.tsx`) |
| Styling | Tailwind v4 + design tokens in `src/index.css`; no custom theme colours |

Not adopted: **Zustand**. Server state lives in TanStack Query and shareable state in the URL; the
little left (selection, open dialogs, one-off toggles) is local `useState`. Add a store only when state
has to be shared across distant components and neither of those fits.

## Layout: only scrollable content moves

The shell (sidebar, top bar) is exactly one viewport tall and never scrolls. Every page is built from
`src/components/page.tsx`:

| Part | Behaviour | Put here |
|---|---|---|
| `PageHead` | fixed | title, status line, primary controls, filters, selection bars |
| `PageBody` | the page's scroll region | lists, walls, forms |
| `PageBody fixed` + `Pane` | split views: each pane scrolls on its own | review card + queue, matrix + step cards |

Rules: actions that apply to the current item (approve / reject / save) stay outside the scroll region
(card footers, dialog footers); a dialog scrolls its body only, never its title or footer bar; never let the
document itself scroll (an e2e test checks this on a short screen). Scroll regions use `overscroll-contain`
so a nested list doesn't drag the page along.
