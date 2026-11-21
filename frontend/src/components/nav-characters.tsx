// Project assets on shelves (人物 / 生物 / 建筑 / 植物 / 场景道具 / 贴花与天空), each with its asset-matrix progress.
// Each row carries the four step
// dots (设计稿 / 四面 / 动作 / 试玩) and a corner mark while a document change waits for review; archived characters
// fold away at the bottom and can be restored.
import { Link, useParams } from '@tanstack/react-router'
import {
  ArchiveRestoreIcon, BirdIcon, BoxIcon, CircleDashedIcon, HouseIcon, StickerIcon, TreePineIcon, UserRoundIcon, type LucideIcon,
} from 'lucide-react'
import { useMemo, useState, type ReactNode } from 'react'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import {
  SidebarGroup, SidebarMenu, SidebarMenuAction, SidebarMenuButton, SidebarMenuChevron, SidebarMenuItem,
  SidebarMenuSub, SidebarMenuSubButton, SidebarMenuSubItem, SidebarMenuSubLabel,
} from '@/components/ui/sidebar'
import { Spinner } from '@/components/ui/spinner'
import { Press } from '@/components/press'
import { cn } from '@/lib/utils'
import { CATEGORY_LABEL, type AssetCategory, type CharacterSummary, type Progress, type StepState } from '@/api'
import { useRoster } from '@/queries'
import { row } from '@/components/layout'
import {
  CHARACTER_STEPS, STEP_STATE_LABEL, useCharacterArchive, useCharacterSteps, useNavCharacters, usePendingProposals,
  type CharacterSteps,
} from '@/rosterHooks'

const ICON: Record<AssetCategory, LucideIcon> = {
  character: UserRoundIcon, creature: BirdIcon, building: HouseIcon, plant: TreePineIcon, prop: BoxIcon, decal: StickerIcon,
}

export interface CharacterFamilySummary {
  id: string
  name: string
  root: CharacterSummary
  thumbnail: CharacterSummary
  variants: CharacterSummary[]
  progress: Progress
  category?: AssetCategory
}

export function groupCharacterFamilies(chars: CharacterSummary[]): CharacterFamilySummary[] {
  const groups = new Map<string, CharacterSummary[]>()
  for (const ch of chars) {
    const id = ch.family_id || ch.id
    groups.set(id, [...(groups.get(id) ?? []), ch])
  }
  return [...groups].map(([id, variants]) => {
    const root = variants.find(v => v.id === id) ?? variants[0]
    return {
      id, name: root.name, root, thumbnail: variants.find(v => v.thumb_candidate_id || v.sheet_id) ?? root, variants, category: root.category,
      progress: variants.reduce((sum, v) => ({
        approved: sum.approved + v.progress.approved,
        total: sum.total + v.progress.total,
        review: sum.review + v.progress.review,
        drawing: sum.drawing + v.progress.drawing,
      }), { approved: 0, total: 0, review: 0, drawing: 0 }),
    }
  })
}

/** Assets grouped by category in display order; empty shelves are left out. */
export function useShelves(chars: CharacterSummary[]) {
  const families = useMemo(() => groupCharacterFamilies(chars), [chars])
  return useMemo(() => (Object.keys(CATEGORY_LABEL) as AssetCategory[])
    .map(k => [k, families.filter(c => (c.category ?? 'prop') === k)] as const)
    .filter(([, list]) => list.length > 0), [families])
}

/** One family's four dots: a step is done only when every variant is done, and in progress as soon as one has started. */
function mergeSteps(variants: CharacterSummary[], steps: Map<string, CharacterSteps>): CharacterSteps | undefined {
  const rows = variants.map(v => steps.get(v.id)).filter((s): s is CharacterSteps => !!s)
  if (!rows.length) return undefined
  const out = {} as CharacterSteps
  for (const { key } of CHARACTER_STEPS) {
    const states = rows.map(r => r[key])
    out[key] = states.includes('drawing') ? 'drawing'
      : states.includes('failed') ? 'failed'
        : states.every(s => s === 'done') ? 'done' : states.some(s => s !== 'todo') ? 'doing' : 'todo'
  }
  return out
}

const DOT: Record<StepState, string> = {
  done: 'bg-pass',
  doing: 'bg-muted-foreground/40',
  drawing: 'bg-warn motion-safe:animate-pulse',
  failed: 'bg-fail',
  todo: 'inset-ring-1 inset-ring-muted-foreground/50',
}

function FamilyIcon({ category }: { category?: AssetCategory }) {
  const C = ICON[category ?? 'prop']
  return <C />
}

/** Four dots + the "documents wait for review" corner mark; hovering a dot says what it is. */
function StepDots({ steps, pending }: { steps?: CharacterSteps; pending: number }) {
  return (
    <span className={cn(row('xs', { align: 'center' }), 'shrink-0')} data-testid="step-dots">
      {CHARACTER_STEPS.map(s => {
        const state = steps?.[s.key] ?? 'todo'
        return <span key={s.key} data-state={state} title={`${s.label}：${STEP_STATE_LABEL[state]}`}
          className={cn('size-2 shrink-0 rounded-full', DOT[state])} />
      })}
      {pending > 0 && (
        <span title={`${pending} 条文档改动待确认`} data-testid="pending-proposals"
          className="size-1.5 shrink-0 rounded-full bg-warn" />
      )}
    </span>
  )
}

/** A family with variants folds the list; each variant is a child.
 *  A family without variants stays a plain row that opens its only character. */
function FamilyRow({ pid, family, steps, pending, stepsOf, pendingOf }: {
  pid: string; family: CharacterFamilySummary; steps?: CharacterSteps; pending: number
  stepsOf: (id: string) => CharacterSteps | undefined; pendingOf: (id: string) => number
}) {
  const params = useParams({ strict: false }) as { cid?: string }
  const p = family.progress
  const inside = family.variants.some(v => v.id === params.cid)
  const [open, setOpen] = useState(inside)
  if (family.variants.length === 1) {
    return (
      <SidebarMenuSubItem>
        <SidebarMenuSubButton isActive={inside} title={`${family.name} · ${p.approved}/${p.total}`}
          render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: family.root.id }} />}>
          <SidebarMenuSubLabel>{family.name}</SidebarMenuSubLabel>
          <StepDots steps={steps} pending={pending} />
        </SidebarMenuSubButton>
      </SidebarMenuSubItem>
    )
  }
  // the root (the default variant) first, then the others in their own order
  const kids = [family.root, ...family.variants.filter(v => v.id !== family.root.id)]
  kids.sort((a, b) => (a.life_stage_order ?? Infinity) - (b.life_stage_order ?? Infinity))
  return (
    <Collapsible open={open} onOpenChange={setOpen} render={<SidebarMenuSubItem />}>
      <CollapsibleTrigger render={<SidebarMenuSubButton render={<Press />} />}
        title={`${family.name} · ${family.variants.length} 个变体 · ${p.approved}/${p.total}`}>
        <SidebarMenuSubLabel>{family.name}</SidebarMenuSubLabel>
        {!open && <StepDots steps={steps} pending={pending} />}
        <SidebarMenuChevron />
      </CollapsibleTrigger>
      <CollapsibleContent>
        <SidebarMenuSub>
          {kids.map(v => (
            <SidebarMenuSubItem key={v.id}>
              <SidebarMenuSubButton isActive={v.id === params.cid}
                title={`${family.name} · ${v.variant_name || '默认'}`}
                render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: v.id }} />}>
                <SidebarMenuSubLabel>{v.variant_name || '默认'}</SidebarMenuSubLabel>
                <StepDots steps={stepsOf(v.id)} pending={pendingOf(v.id)} />
              </SidebarMenuSubButton>
            </SidebarMenuSubItem>
          ))}
        </SidebarMenuSub>
      </CollapsibleContent>
    </Collapsible>
  )
}

function AssetShelf({ category, defaultOpen, count, countTitle, children }: {
  category: AssetCategory; defaultOpen: boolean; count: string; countTitle: string; children: ReactNode
}) {
  const label = CATEGORY_LABEL[category]
  return (
    <Collapsible render={<SidebarMenuItem />} defaultOpen={defaultOpen}>
      <CollapsibleTrigger render={<SidebarMenuButton tooltip={label} />} data-testid="asset-shelf">
        <FamilyIcon category={category} />
        <SidebarMenuSubLabel>{label}</SidebarMenuSubLabel>
        <span className="shrink-0 tabular-nums text-muted-foreground" title={countTitle}>{count}</span>
        <SidebarMenuChevron />
      </CollapsibleTrigger>
      <CollapsibleContent>
        <SidebarMenuSub>{children}</SidebarMenuSub>
      </CollapsibleContent>
    </Collapsible>
  )
}

export function NavCharacters({ pid }: { pid: string }) {
  const params = useParams({ strict: false }) as { cid?: string }
  const { data: all = [] } = useNavCharacters(pid)
  const { data: roster = [] } = useRoster(pid)
  const steps = useCharacterSteps(pid, all)
  const pending = usePendingProposals(pid)
  const { restore } = useCharacterArchive(pid)

  const active = useMemo(() => all.filter(c => !c.archived), [all])
  const archived = useMemo(() => all.filter(c => c.archived), [all])
  const families = useMemo(() => groupCharacterFamilies(active), [active])
  const archivedFamilies = useMemo(() => groupCharacterFamilies(archived), [archived])
  const unbuilt = useMemo(() => roster.filter(e => e.stage === 'new'), [roster])
  const reserved = (cat: AssetCategory) => unbuilt.filter(e => e.category === cat).length
  const shelves = useMemo(() => (Object.keys(CATEGORY_LABEL) as AssetCategory[])
    .map(k => [k, families.filter(c => (c.category ?? 'prop') === k)] as const)
    .filter(([k, list]) => list.length > 0 || unbuilt.some(e => e.category === k)), [families, unbuilt])
  const pendingOf = (family: CharacterFamilySummary) => family.variants.reduce((n, v) => n + (pending.get(v.id)?.length ?? 0), 0)

  return (
    <>
      {(shelves.length > 0 || archivedFamilies.length > 0) && <SidebarGroup className="py-0">
        <SidebarMenu>
          {shelves.map(([cat, list]) => {
            const done = list.filter(c => c.progress.total > 0 && c.progress.approved === c.progress.total).length
            const waiting = reserved(cat)
            // characters start open; other shelves open when they hold the current page
            const open = cat === 'character' || list.some(c => c.variants.some(v => v.id === params.cid))
            return (
              <AssetShelf key={cat} category={cat} defaultOpen={open} count={`${done}/${list.length + waiting}`}
                countTitle={`${done} 个已完成 / 共 ${list.length + waiting} 个（含 ${waiting} 个待建）`}>
                  {list.map(c => (
                    <FamilyRow key={c.id} pid={pid} family={c} steps={mergeSteps(c.variants, steps)} pending={pendingOf(c)}
                      stepsOf={id => steps.get(id)} pendingOf={id => pending.get(id)?.length ?? 0} />
                  ))}
                  {waiting > 0 && (
                    <SidebarMenuSubItem>
                      <SidebarMenuSubButton title={`${waiting} 个在设定集里预留、还没建成`} className="text-muted-foreground"
                        render={<Link to="/p/$pid/roster" params={{ pid }} />}>
                        <CircleDashedIcon /><SidebarMenuSubLabel>{waiting} 个待建</SidebarMenuSubLabel>
                      </SidebarMenuSubButton>
                    </SidebarMenuSubItem>
                  )}
              </AssetShelf>
            )
          })}
          {archivedFamilies.length > 0 && (
            <Collapsible render={<SidebarMenuItem />}>
              <CollapsibleTrigger render={<SidebarMenuButton className="text-muted-foreground" />} data-testid="archived-shelf">
                <SidebarMenuSubLabel>已归档</SidebarMenuSubLabel>
                <span className="shrink-0 tabular-nums">{archivedFamilies.length}</span>
                <SidebarMenuChevron />
              </CollapsibleTrigger>
              <CollapsibleContent>
                <SidebarMenuSub>
                  {archivedFamilies.map(c => (
                    <SidebarMenuSubItem key={c.id}>
                      <SidebarMenuSubButton title={`${c.name} · 已归档`} isActive={c.variants.some(v => v.id === params.cid)}
                        className="text-muted-foreground" render={<Link to="/p/$pid/c/$cid" params={{ pid, cid: c.id }} />}>
                        <FamilyIcon category={c.category} /><SidebarMenuSubLabel>{c.name}</SidebarMenuSubLabel>
                      </SidebarMenuSubButton>
                      <SidebarMenuAction showOnHover
                        aria-label={`恢复 ${c.name}`} title={`恢复 ${c.name}`}
                        disabled={restore.isPending} onClick={() => restore.mutate(c.id)}>
                        {restore.isPending && restore.variables === c.id ? <Spinner /> : <ArchiveRestoreIcon />}
                      </SidebarMenuAction>
                    </SidebarMenuSubItem>
                  ))}
                </SidebarMenuSub>
              </CollapsibleContent>
            </Collapsible>
          )}
        </SidebarMenu>
      </SidebarGroup>}
    </>
  )
}
