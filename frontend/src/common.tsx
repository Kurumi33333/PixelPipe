// Small shared pieces: verdict badges and a typed Select wrapper for Base UI.
import type { ReactNode } from 'react'
import { Badge } from '@/components/ui/badge'
import { Select, SelectContent, SelectGroup, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { cn } from '@/lib/utils'
import type { Report, Verdict } from './api'
import { gateIssues } from './gates'
import { stack } from '@/components/layout'

const VERDICT_CLS: Record<Verdict, string> = {
  pass: 'bg-pass/15 text-pass',
  warn: 'bg-warn/15 text-warn',
  fail: 'bg-fail/15 text-fail',
  skip: 'bg-muted text-muted-foreground',
}
export const VERDICT_TEXT: Record<Verdict, string> = { pass: '通过', warn: '需看', fail: '不通过', skip: '跳过' }

/** Gate / overall verdict. Status colours are PixelPipe tokens (pass/warn/fail). */
export function VerdictBadge({ v, children, detail }: { v: Verdict; children: ReactNode; detail?: string }) {
  const badge = <Badge variant="secondary" className={cn('font-normal', VERDICT_CLS[v])}>{children}</Badge>
  if (!detail) return badge
  return (
    <Tooltip>
      <TooltipTrigger render={<span />}>{badge}</TooltipTrigger>
      <TooltipContent className="max-w-xs whitespace-pre-wrap font-mono text-[11px]">{detail}</TooltipContent>
    </Tooltip>
  )
}

export function Choice<T extends string>({ value, onChange, items, className, ariaLabel }: {
  value: T | undefined
  onChange: (v: T) => void
  items: { value: T; label: string }[]
  className?: string
  ariaLabel?: string
}) {
  return (
    <Select value={value ?? null} onValueChange={v => v != null && onChange(v as T)} items={items}>
      <SelectTrigger className={cn('w-full', className)} aria-label={ariaLabel}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectGroup>
          {items.map(i => <SelectItem key={i.value} value={i.value}>{i.label}</SelectItem>)}
        </SelectGroup>
      </SelectContent>
    </Select>
  )
}

/** What is wrong with a candidate, one line per gate that did not pass. */
export function GateIssues({ report, className }: { report: Report | null | undefined; className?: string }) {
  const issues = gateIssues(report)
  if (!issues.length) return null
  return (
    <ul className={cn(stack('xs'), 'text-[11px]', className)} data-testid="gate-issues">
      {issues.map(i => (
        <li key={i.key} className={i.verdict === 'fail' ? 'text-fail' : 'text-warn'}>
          <span className="font-medium">{i.label}</span>：{i.text}
        </li>
      ))}
    </ul>
  )
}
