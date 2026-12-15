import { ActivityIcon, ChevronRightIcon, ListOrderedIcon, RefreshCwIcon, UsersIcon } from 'lucide-react'
import { useState } from 'react'
import { FlowVideoAccountDialog } from '@/components/flow-video-account'
import { Muted, row, stack } from '@/components/layout'
import { ScrollHint } from '@/components/scroll-hint'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuGroup, DropdownMenuItem, DropdownMenuLabel,
  DropdownMenuSeparator, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem } from '@/components/ui/sidebar'
import { cn } from '@/lib/utils'
import { useFlowRefresh, useStatus } from '@/queries'

const WEEKLY_WARNING_PCT = 85
const left = (used: number | null | undefined) => used == null ? '—' : `${Math.round(Math.max(0, 100 - used) * 10) / 10}%`

export function NavStatus() {
  const { data: s, isError, refetch, isFetching } = useStatus()
  const refresh = useFlowRefresh()
  const [accountOpen, setAccountOpen] = useState(false)
  const { flow, flow_video_account: account } = s ?? {}
  const weekly = s?.quota?.weekly_pct
  const capped = weekly != null && s != null && weekly >= s.weekly_limit_pct
  const low = weekly != null && weekly >= WEEKLY_WARNING_PCT
  const simulated = s?.generation === 'fake'
  const disabled = s?.generation === 'disabled'
  const running = s?.running ?? 0
  const waiting = s?.queue ?? 0
  const busy = running + waiting > 0
  const summary = isError ? '更新失败' : !s ? '连接中' : simulated ? '模拟生图' : disabled ? '生图已关闭'
    : capped ? 'Codex 已达上限' : low ? `Codex 周余 ${left(weekly)}` : '查看用量'

  return <>
    <SidebarMenu>
      <SidebarMenuItem>
        <div className={cn(row('sm', { align: 'center' }), 'px-2 py-1 text-sm')} data-testid="gen-queue">
          <ListOrderedIcon className={cn('size-4', busy && 'text-primary')} />
          <span>生成队列</span>
          <span className={cn('ml-auto text-xs tabular-nums', busy ? 'text-primary' : 'text-muted-foreground')}>
            {isError || !s ? '—' : busy ? `${running} 进行中 · ${waiting} 排队` : '空闲'}
          </span>
        </div>
      </SidebarMenuItem>
      <SidebarMenuItem>
        <DropdownMenu>
          <DropdownMenuTrigger render={<SidebarMenuButton />}>
            <ActivityIcon /><span>服务</span>
            <span data-testid={simulated || disabled ? 'generation-mode' : undefined}
              className={cn('ml-auto text-xs', isError || disabled || capped ? 'text-destructive'
                : low || simulated ? 'text-warn' : 'text-muted-foreground')}>
              {summary}
            </span>
            <ChevronRightIcon className="text-muted-foreground" />
          </DropdownMenuTrigger>
          <DropdownMenuContent side="right" align="end" className="w-72 overflow-hidden">
            <ScrollHint innerClassName="max-h-[min(75vh,calc(var(--available-height)-0.5rem))]">
              {isError && <DropdownMenuItem disabled={isFetching} onClick={() => void refetch()}>
                <RefreshCwIcon />重新读取服务状态
              </DropdownMenuItem>}
              <DropdownMenuGroup>
                <DropdownMenuLabel>生成服务</DropdownMenuLabel>
                <div className={cn(stack('xs'), 'px-2 pb-2 tabular-nums')}>
                  {isError && s && <Muted>以下为上次读取的数据</Muted>}
                  {s?.workers && <Muted>最多同时处理 {s.workers} 个普通生成任务</Muted>}
                  {simulated && <Muted>离线模拟，不消耗 Codex 额度，不代表实际画质。</Muted>}
                  {disabled && <Muted>真实生图已关闭</Muted>}
                  <div className="text-sm font-medium">Codex 剩余额度</div>
                  <Muted>5 小时 {left(s?.quota?.five_hour_pct)} · 本周 {left(weekly)}</Muted>
                  {s && <Muted className={capped ? 'text-destructive' : undefined}>
                    {capped ? '周用量已达上限，暂停 Codex 生图' : '每周用量上限'} {s.weekly_limit_pct}%
                  </Muted>}
                </div>
              </DropdownMenuGroup>
              {flow && <>
                <DropdownMenuSeparator />
                <DropdownMenuGroup>
                  <DropdownMenuLabel>Flow · {flow.balance == null ? '余额未读取' : `剩余 ${flow.balance} 点`}</DropdownMenuLabel>
                  <div className="px-2 pb-1 tabular-nums">
                    <Muted>今日消耗 {flow.spent.day} 点 · 7 天 {flow.spent.week} 点</Muted>
                    <Muted>累计 {flow.spent.total} 点 · {flow.jobs} 段视频</Muted>
                    {flow.last_cost != null && <Muted>上一段消耗 {flow.last_cost} 点</Muted>}
                    {flow.at && <Muted>更新于 {new Date(flow.at).toLocaleString()}</Muted>}
                  </div>
                  {account ? <DropdownMenuItem data-testid="flow-points" onClick={() => setAccountOpen(true)}>
                    <UsersIcon />切换视频账号
                  </DropdownMenuItem> : <DropdownMenuItem data-testid="flow-points" disabled={refresh.isPending}
                    closeOnClick={false} onClick={() => refresh.mutate()}>
                    <RefreshCwIcon className={refresh.isPending ? 'animate-spin' : undefined} />刷新点数
                  </DropdownMenuItem>}
                </DropdownMenuGroup>
              </>}
            </ScrollHint>
          </DropdownMenuContent>
        </DropdownMenu>
      </SidebarMenuItem>
    </SidebarMenu>
    {account && accountOpen && <FlowVideoAccountDialog settings={account} onClose={() => setAccountOpen(false)} />}
  </>
}
