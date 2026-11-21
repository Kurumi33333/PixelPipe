// Ctrl/Cmd+K command palette: jump to characters, cells and projects, run common actions.
import { useNavigate } from '@tanstack/react-router'
import { BoxesIcon, ListChecksIcon, MonitorIcon, MoonIcon, PlusIcon, RefreshCwIcon, SunIcon, UploadIcon, UserRoundIcon } from 'lucide-react'
import { useEffect } from 'react'
import {
  Command, CommandDialog, CommandEmpty, CommandGroup, CommandInput, CommandItem, CommandList, CommandSeparator, CommandShortcut,
} from '@/components/ui/command'
import { useCharacters, useProjectMutations, useProjects } from '@/queries'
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

  return (
    <CommandDialog open={open} onOpenChange={onOpenChange} title="命令面板" description="搜索角色、资产格、项目或操作">
      <Command>
        <CommandInput placeholder="搜索角色、资产格、项目或操作…" />
        <CommandList>
          <CommandEmpty>没有匹配的结果</CommandEmpty>
          {pid && chars.length > 0 && (
            <CommandGroup heading="角色">
              {chars.map(c => (
                <CommandItem key={c.id} value={`character ${c.id} ${c.name} ${c.variant_name ?? ''}`} onSelect={run(() => navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: c.id } }))}>
                  <UserRoundIcon />{c.name}{(c.variant_count ?? 1) > 1 && ` · ${c.variant_name ?? '默认'}`}<CommandShortcut>{c.progress.approved}/{c.progress.total}</CommandShortcut>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {pid && (
            <CommandGroup heading="操作">
              <CommandItem value="roster add asset 资产设定集 新建资产" onSelect={run(() => navigate({ to: '/p/$pid/roster', params: { pid } }))}><ListChecksIcon />资产设定集（新资产从这里加）</CommandItem>
              <CommandItem value="sync characters 同步角色" onSelect={run(() => syncCharacters.mutate())}><RefreshCwIcon />同步角色</CommandItem>
              <CommandItem value="export pack 导出资产包 下载 zip" onSelect={run(() => navigate({ to: '/p/$pid/export', params: { pid } }))}><UploadIcon />导出资产包</CommandItem>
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
