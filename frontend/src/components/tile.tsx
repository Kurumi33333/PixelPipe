import type { ReactNode } from 'react'
import { SlidersHorizontalIcon, WandSparklesIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuGroup, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { row } from '@/components/layout'
import { cn } from '@/lib/utils'

export const STAGE_TILE = 'relative grid aspect-square w-full place-items-center overflow-hidden rounded-lg bg-stage'

/** A small dark chip floating on a picture's corner, for the tile's actions. */
export const CHIP = 'absolute z-10 flex items-center rounded-md bg-black/60 text-white backdrop-blur-sm [&_button]:text-white [&_button:hover]:bg-white/15'

/** A tile's border. A ring on the tile itself is an inset shadow painted UNDER its children, so a picture that fills the tile hides it.
 *  The tile (overflow-hidden, rounded) only clips; the border is this layer on top of everything, inside the tile's edge. */
export function Ring({ className }: { className: string }) {
  return <span aria-hidden className={cn('pointer-events-none absolute inset-0 z-20 rounded-[inherit] ring-2 ring-inset', className)} />
}

/** A panel fades in from just above its place; nothing around it moves or stretches. */
export function Pop({ children }: { children: ReactNode }) {
  return <div className="min-w-0 animate-in fade-in slide-in-from-top-1 duration-150">{children}</div>
}

/** Keep the character unobstructed and decisions aligned on small tiles. */
export function CandidateBar({ children }: { children: ReactNode }) {
  return <div className={cn(row('xs', { align: 'center', wrap: true }), 'justify-between')}>{children}</div>
}

export function AdjustMenu({ children, redraw, editing, onToggleEdit, disabled, compact }: {
  children: ReactNode; redraw?: ReactNode; editing: boolean; onToggleEdit?: () => void; disabled?: boolean; compact?: boolean
}) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger render={<Button size={compact ? 'icon-sm' : 'sm'} variant={editing ? 'secondary' : 'ghost'} aria-label="调整" data-review-action="edit" title="调整" disabled={disabled} />}>
        <SlidersHorizontalIcon />{!compact && '调整'}
      </DropdownMenuTrigger>
      <DropdownMenuContent align="start" className="w-56">
        <DropdownMenuGroup>
          <DropdownMenuLabel>本地处理 · 不消耗生成额度</DropdownMenuLabel>
          {children}
        </DropdownMenuGroup>
        {(onToggleEdit || redraw) && <>
          <DropdownMenuSeparator />
          <DropdownMenuGroup>
            <DropdownMenuLabel>AI 重画 · 消耗生成额度</DropdownMenuLabel>
            {onToggleEdit && <DropdownMenuItem onClick={onToggleEdit}>
              <WandSparklesIcon />{editing ? '收起局部修改' : '局部修改…'}
            </DropdownMenuItem>}
            {redraw}
          </DropdownMenuGroup>
        </>}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}
