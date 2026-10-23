// Sidebar footer (replaces sidebar-07 NavUser): generation queue and Codex quota.
import { FlaskConicalIcon, GaugeIcon, ListOrderedIcon } from 'lucide-react'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem } from '@/components/ui/sidebar'
import { useStatus } from '@/queries'

// The API reports used %; the sidebar shows what is left.
const left = (used: number | null | undefined) => (used == null ? '—' : `${Math.round(Math.max(0, 100 - used) * 10) / 10}%`)

export function NavStatus() {
  const { data: s } = useStatus()
  return (
    <SidebarMenu>
      {s?.generation && s.generation !== 'codex' && (
        <SidebarMenuItem>
          <SidebarMenuButton
            tooltip={s.generation === 'fake' ? '抽卡使用离线模拟图，不连 Codex、不耗额度；质量和命中率不代表真实生图' : '真实生图已关闭'}
            className="cursor-default"
            data-testid="generation-mode"
          >
            <FlaskConicalIcon />
            <span>{s.generation === 'fake' ? '模拟生图' : '生图已关闭'}</span>
          </SidebarMenuButton>
        </SidebarMenuItem>
      )}
      <SidebarMenuItem>
        <SidebarMenuButton tooltip={`生图队列 ${s?.queue ?? '—'}`} className="cursor-default">
          <ListOrderedIcon />
          <span>生图队列</span>
          <span className="ml-auto text-xs text-muted-foreground tabular-nums">{s?.queue ?? '—'}</span>
        </SidebarMenuButton>
      </SidebarMenuItem>
      <SidebarMenuItem>
        <SidebarMenuButton tooltip={`剩余额度 5 小时 ${left(s?.quota?.five_hour_pct)} · 每周 ${left(s?.quota?.weekly_pct)}`} className="cursor-default">
          <GaugeIcon />
          <span>剩余额度</span>
          <span className="ml-auto text-xs text-muted-foreground tabular-nums">5h {left(s?.quota?.five_hour_pct)} · 周 {left(s?.quota?.weekly_pct)}</span>
        </SidebarMenuButton>
      </SidebarMenuItem>
    </SidebarMenu>
  )
}
