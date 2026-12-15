// Ctrl/Cmd+K command palette: jump to characters, cells and projects, run common actions.
import { useNavigate } from '@tanstack/react-router'
import { BoxesIcon, FileImageIcon, FilmIcon, LayersIcon, ListChecksIcon, SparklesIcon, Trash2Icon, WrenchIcon, MonitorIcon, MoonIcon, PlusIcon, RefreshCwIcon, SunIcon, UploadIcon, UserRoundIcon } from 'lucide-react'
import { useEffect, useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api } from '@/api'
import { matchCommand, searchableAssets, type SearchItem } from '@/lib/command-search'
import {
  Command, CommandDialog, CommandEmpty, CommandGroup, CommandInput, CommandItem, CommandList, CommandSeparator, CommandShortcut,
} from '@/components/ui/command'
import { qk, useCharacters, useProjectMutations, useProjects } from '@/queries'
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
  const characters = useCharacters(pid)
  const chars = characters.data ?? []
  const [search, setSearch] = useState('')
  const textures = useQuery({ queryKey: qk.textures(pid), queryFn: () => api.toolsTextures(pid), enabled: open && !!pid })
  const drafts = useQuery({ queryKey: qk.textureDrafts(pid), queryFn: () => api.textureDrafts(pid), enabled: open && !!pid })
  const entries = useMemo(() => open && pid
    ? searchableAssets(characters.data ?? [], textures.data?.items ?? [], drafts.data?.items ?? []) : [],
  [open, pid, characters.data, textures.data, drafts.data])
  const matches = search.trim() ? entries.filter(item => matchCommand(item.value, search)) : []
  const directName = search.trim().toLowerCase()
  const assets = matches.filter(({ target }) => {
    if (target.type !== 'character') return true
    const ch = chars.find(c => c.id === target.cid)
    return ![ch?.name, ch?.id, ch?.family_id].some(key => key?.toLowerCase() === directName)
  })
  const incomplete = [characters, textures, drafts].some(query => query.isError)
  const loading = [characters, textures, drafts].some(query => query.isLoading)
  const jump = (target: SearchItem['target']) => {
    if (target.type === 'character') {
      return navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: target.cid }, search: { spec: target.spec, sheet: target.sheet } })
    }
    return navigate({ to: '/p/$pid/tools', params: { pid }, search: target.draft
      ? { panel: 'generate', draft: target.draft } : { texture: target.texture } })
  }
  const { syncCharacters } = useProjectMutations(pid)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!e.repeat && !e.isComposing && e.key.toLowerCase() === 'k' && (e.metaKey || e.ctrlKey)) { e.preventDefault(); setSearch(''); onOpenChange(!open) }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open, onOpenChange])

  const run = (fn: () => void) => () => { setSearch(''); onOpenChange(false); fn() }

  return (
    <CommandDialog open={open} onOpenChange={next => { setSearch(''); onOpenChange(next) }} title="命令面板" description="按名称、编号或状态查找项目资产和操作">
      <Command filter={matchCommand}>
        <CommandInput value={search} onValueChange={setSearch} placeholder="搜索角色、动作、贴图或操作，试试「待审」…" />
        <CommandList>
          <CommandEmpty>{loading ? '正在查找资产…' : incomplete ? '部分数据读取失败，请重新打开搜索' : '没有匹配的结果'}</CommandEmpty>
          {pid && !search.trim() && (
            <CommandGroup heading="快速筛选">
              {['待审', '失败'].map(word => (
                <CommandItem key={word} value={word} onSelect={() => setSearch(word)}>
                  <ListChecksIcon />{word}<CommandShortcut>{loading || incomplete ? '—' : `${entries.filter(item => matchCommand(item.value, word)).length} 项`}</CommandShortcut>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {pid && chars.length > 0 && (
            <CommandGroup heading="角色">
              {chars.map(c => (
                <CommandItem key={c.id} value={`角色 character ${c.id} ${c.name} ${c.family_id ?? ''} ${c.variant_name ?? ''}`} onSelect={run(() => navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: c.id } }))}>
                  <UserRoundIcon />{c.name}{(c.variant_count ?? 1) > 1 && ` · ${c.variant_name ?? '默认'}`}<CommandShortcut>{c.progress.approved}/{c.progress.total}</CommandShortcut>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {assets.length > 0 && (
            <CommandGroup heading={`项目资产 · ${assets.length}`}>
              {assets.map(({ target, value, title, hint }) => (
                <CommandItem key={value} value={value} onSelect={run(() => jump(target))}>
                  {target.type === 'tools' ? <FileImageIcon /> : <FilmIcon />}
                  <span className="truncate">{title}</span>
                  {target.type === 'character' && /右侧|右面|东|镜像/.test(search) && title.endsWith('左侧') && '（右侧镜像来源）'}
                  <CommandShortcut>{hint}</CommandShortcut>
                </CommandItem>
              ))}
            </CommandGroup>
          )}
          {pid && (
            <CommandGroup heading="操作">
              <CommandItem value="roster add asset 资产设定集 新建资产" onSelect={run(() => navigate({ to: '/p/$pid/roster', params: { pid } }))}><ListChecksIcon />资产设定集（新资产从这里加）</CommandItem>
              <CommandItem value="texture generate 生成贴图 贴图生成 地表 生图" onSelect={run(() => navigate({ to: '/p/$pid/tools', params: { pid }, search: { panel: 'generate' } }))}><SparklesIcon />生成贴图</CommandItem>
              <CommandItem value="normal 法线 法线贴图" onSelect={run(() => navigate({ to: '/p/$pid/tools', params: { pid }, search: { panel: 'normal' } }))}><LayersIcon />查看法线贴图</CommandItem>
              <CommandItem value="tools 实用工具 贴图调色" onSelect={run(() => navigate({ to: '/p/$pid/tools', params: { pid } }))}><WrenchIcon />实用工具</CommandItem>
              <CommandItem value="trash 回收站 恢复" onSelect={run(() => navigate({ to: '/p/$pid/trash', params: { pid } }))}><Trash2Icon />回收站</CommandItem>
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
