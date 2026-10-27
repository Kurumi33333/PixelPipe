// Ctrl/Cmd+K command palette: jump to characters, cells and projects, run common actions.
import { useNavigate } from '@tanstack/react-router'
import { BoxesIcon, FilmIcon, InboxIcon, LayoutDashboardIcon, ListChecksIcon, MonitorIcon, MoonIcon, PlusIcon, RefreshCwIcon, RulerIcon, SunIcon, UploadIcon, UserRoundIcon } from 'lucide-react'
import { useEffect } from 'react'
import {
  Command, CommandDialog, CommandEmpty, CommandGroup, CommandInput, CommandItem, CommandList, CommandSeparator, CommandShortcut,
} from '@/components/ui/command'
import { DIR_LABEL } from '@/api'
import { useCharacters, useProjectMutations, useProjects, useSpecs } from '@/queries'
import { useTheme } from '@/theme'

export function CommandMenu({ pid, open, onOpenChange, onNewProject }: {
  pid: string
  open: boolean
  onOpenChange: (o: boolean) => void
  onNewProject: () => void
}) {
  const navigate = useNavigate()
  const { setTheme } = useTheme()
  const { data: projects = [] } = useProjects()
  const { data: specs = [] } = useSpecs(pid)
  const { data: chars = [] } = useCharacters(pid)
  const { syncCharacters } = useProjectMutations(pid)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key.toLowerCase() === 'k' && (e.metaKey || e.ctrlKey)) { e.preventDefault(); onOpenChange(!open) }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open, onOpenChange])

  const run = (fn: () => void) => () => { onOpenChange(false); fn() }
  const charName = (id: string) => chars.find(c => c.id === id)?.name ?? id

  return (
    <CommandDialog open={open} onOpenChange={onOpenChange} title="命令面板" description="搜索角色、资产格、项目或操作">
      <Command>
        <CommandInput placeholder="搜索角色、资产格、项目或操作…" />
        <CommandList>
          <CommandEmpty>没有匹配的结果</CommandEmpty>
          {pid && chars.length > 0 && (
            <CommandGroup heading="角色">
              {chars.map(c => (
                <CommandItem key={c.id} value={`character ${c.id} ${c.name}`} onSelect={run(() => navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: c.id } }))}>
                  <UserRoundIcon />{c.name}<CommandShortcut>{c.progress.approved}/{c.progress.total}</CommandShortcut>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {pid && specs.some(s => s.clip !== 'view' && s.clip !== 'gview') && (
            <CommandGroup heading="资产格">
              {specs.filter(s => s.clip !== 'view' && s.clip !== 'gview').map(s => (   // the stills are worked on in their own steps, not on the cell page
                <CommandItem key={s.id} value={`task ${s.id} ${charName(s.character_id)} ${s.clip} ${DIR_LABEL[s.direction] ?? s.direction}`}
                  onSelect={run(() => navigate({ to: '/p/$pid/spec/$sid', params: { pid, sid: String(s.id) } }))}>
                  <FilmIcon />{charName(s.character_id)} · {s.clip} · {DIR_LABEL[s.direction] ?? s.direction}
                  {s.status === 'approved' && <CommandShortcut>已采用</CommandShortcut>}
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {pid && (
            <CommandGroup heading="操作">
              <CommandItem value="roster add asset 资产设定集 新建资产" onSelect={run(() => navigate({ to: '/p/$pid/roster', params: { pid } }))}><ListChecksIcon />资产设定集（新资产从这里加）</CommandItem>
              <CommandItem value="review inbox 审核收件箱" onSelect={run(() => navigate({ to: '/p/$pid/review', params: { pid } }))}><InboxIcon />审核收件箱</CommandItem>
              <CommandItem value="sync characters 同步角色" onSelect={run(() => syncCharacters.mutate())}><RefreshCwIcon />同步角色</CommandItem>
              <CommandItem value="overview 概览 资产概览" onSelect={run(() => navigate({ to: '/p/$pid', params: { pid } }))}><LayoutDashboardIcon />资产概览</CommandItem>
              <CommandItem value="format spec 制作规格 尺寸" onSelect={run(() => navigate({ to: '/p/$pid/format', params: { pid } }))}><RulerIcon />制作规格</CommandItem>
              <CommandItem value="export unity 导出" onSelect={run(() => navigate({ to: '/p/$pid/export', params: { pid } }))}><UploadIcon />导出到 Unity</CommandItem>
            </CommandGroup>
          )}
          <CommandSeparator />
          <CommandGroup heading="项目">
            {projects.map(p => (
              <CommandItem key={p.id} value={`project ${p.id} ${p.name}`} onSelect={run(() => navigate({ to: '/p/$pid', params: { pid: p.id } }))}>
                <BoxesIcon />{p.name}{p.id === pid && <CommandShortcut>当前</CommandShortcut>}
              </CommandItem>
            ))}
            <CommandItem value="new project 新建项目" onSelect={run(onNewProject)}><PlusIcon />新建项目</CommandItem>
          </CommandGroup>
          <CommandSeparator />
          <CommandGroup heading="主题">
            <CommandItem value="theme light 亮色" onSelect={run(() => setTheme('light'))}><SunIcon />亮色</CommandItem>
            <CommandItem value="theme dark 暗色" onSelect={run(() => setTheme('dark'))}><MoonIcon />暗色</CommandItem>
            <CommandItem value="theme system 跟随系统" onSelect={run(() => setTheme('system'))}><MonitorIcon />跟随系统</CommandItem>
          </CommandGroup>
        </CommandList>
      </Command>
    </CommandDialog>
  )
}
