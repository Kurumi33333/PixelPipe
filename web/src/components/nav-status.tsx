// Sidebar footer (replaces sidebar-07 NavUser): generation queue and Codex quota.
import { GaugeIcon, ListOrderedIcon } from 'lucide-react'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem } from '@/components/ui/sidebar'
import { useStatus } from '@/queries'

const pct = (v: number | null | undefined) => (v == null ? '—' : `${v}%`)

export function NavStatus() {
  const { data: s } = useStatus()
  return (
    <SidebarMenu>
      <SidebarMenuItem>
        <SidebarMenuButton tooltip={`生图队列 ${s?.queue ?? '—'}`} className="cursor-default">
          <ListOrderedIcon />
          <span>生图队列</span>
          <span className="ml-auto text-xs text-muted-foreground tabular-nums">{s?.queue ?? '—'}</span>
        </SidebarMenuButton>
      </SidebarMenuItem>
      <SidebarMenuItem>
        <SidebarMenuButton tooltip={`额度 5 小时 ${pct(s?.quota?.five_hour_pct)} · 每周 ${pct(s?.quota?.weekly_pct)}`} className="cursor-default">
          <GaugeIcon />
          <span>额度</span>
          <span className="ml-auto text-xs text-muted-foreground tabular-nums">5h {pct(s?.quota?.five_hour_pct)} · 周 {pct(s?.quota?.weekly_pct)}</span>
        </SidebarMenuButton>
      </SidebarMenuItem>
    </SidebarMenu>
  )
}
