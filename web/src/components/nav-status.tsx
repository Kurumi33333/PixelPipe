// Sidebar footer (replaces sidebar-07 NavUser): generation queue, Codex quota, Nano Banana usage and Flow points.
import { BananaIcon, CoinsIcon, FlaskConicalIcon, GaugeIcon, ListOrderedIcon, RefreshCwIcon } from 'lucide-react'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem } from '@/components/ui/sidebar'
import { useFlowRefresh, useStatus } from '@/queries'

// The API reports used %; the sidebar shows what is left.
const left = (used: number | null | undefined) => (used == null ? '—' : `${Math.round(Math.max(0, 100 - used) * 10) / 10}%`)

export function NavStatus() {
  const { data: s } = useStatus()
  const refresh = useFlowRefresh()
  const flow = s?.flow
  const weekly = s?.quota?.weekly_pct
  const running = s?.running ?? 0
  const waiting = s?.queue ?? 0
  const busy = running + waiting > 0
  const capped = weekly != null && s != null && weekly >= s.weekly_limit_pct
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
        <SidebarMenuButton
          tooltip={s ? `生图队列：${running} 张正在画${s.workers ? `（最多同时 ${s.workers} 张）` : ''}，${waiting} 张排队等候` : '生图队列'}
          className="cursor-default"
          data-testid="gen-queue"
        >
          <ListOrderedIcon className={busy ? 'text-primary' : undefined} />
          <span>生图队列</span>
          <span className="ml-auto text-xs tabular-nums text-muted-foreground">
            {!s ? '—' : !busy ? '空闲' : (
              <>
                <span className="text-primary">{running} 画图中</span>
                {waiting > 0 && ` · ${waiting} 排队`}
              </>
            )}
          </span>
        </SidebarMenuButton>
      </SidebarMenuItem>
      <SidebarMenuItem>
        <SidebarMenuButton
          tooltip={`剩余额度 5 小时 ${left(s?.quota?.five_hour_pct)} · 每周 ${left(weekly)}${capped ? `（已达上限 ${s.weekly_limit_pct}%，暂停生图）` : ''}`}
          className="cursor-default"
        >
          <GaugeIcon className={capped ? 'text-destructive' : undefined} />
          <span>{capped ? '额度已满' : 'Codex 剩余'}</span>
          <span className="ml-auto text-xs text-muted-foreground tabular-nums">5h {left(s?.quota?.five_hour_pct)} · 周 {left(weekly)}</span>
        </SidebarMenuButton>
      </SidebarMenuItem>
      {s?.nanobanana && (
        <SidebarMenuItem>
          <SidebarMenuButton
            tooltip={s.nanobanana.available
              ? `Nano Banana（Antigravity 订阅）本工具已用：5 小时 ${s.nanobanana.five_hour.images} 张 / ${s.nanobanana.five_hour.calls} 次，7 天 ${s.nanobanana.weekly.images} 张；平均 ${s.nanobanana.avg_s ?? '—'} 秒一张。官方剩余额度在 Antigravity 的 /usage 里看`
              : '没找到 agy（Antigravity CLI），Nano Banana 不可用'}
            className="cursor-default"
            data-testid="nanobanana-usage"
          >
            <BananaIcon />
            <span>Nano Banana 已用</span>
            <span className="ml-auto text-xs text-muted-foreground tabular-nums">
              {s.nanobanana.available ? `5h ${s.nanobanana.five_hour.images} · 周 ${s.nanobanana.weekly.images}` : '不可用'}
            </span>
          </SidebarMenuButton>
        </SidebarMenuItem>
      )}
      {flow && (
        <SidebarMenuItem>
          <SidebarMenuButton
            tooltip={`Google Flow 点数：${flow.balance ?? '还没读过'}${flow.at ? `（${new Date(flow.at).toLocaleString()} 读取）` : ''}。本工具已花：今天 ${flow.spent.day}、7 天 ${flow.spent.week}、累计 ${flow.spent.total}（${flow.jobs} 段视频）${flow.last_cost ? `；上一段花 ${flow.last_cost}` : ''}。点一下重新读取`}
            onClick={() => refresh.mutate()}
            disabled={refresh.isPending}
            data-testid="flow-points"
          >
            {refresh.isPending ? <RefreshCwIcon className="animate-spin" /> : <CoinsIcon />}
            <span>Flow 点数</span>
            <span className="ml-auto text-xs text-muted-foreground tabular-nums">
              {flow.balance ?? '—'}{flow.spent.day > 0 && ` · 今日 −${flow.spent.day}`}
            </span>
          </SidebarMenuButton>
        </SidebarMenuItem>
      )}
    </SidebarMenu>
  )
}
