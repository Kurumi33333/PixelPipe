import { Trash2Icon } from 'lucide-react'
import { useConfirm } from '@/components/confirm'
import { Muted, row, stack } from '@/components/layout'
import { ScrollHint } from '@/components/scroll-hint'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import type { EditRoom, GridRoomPlan, Selection, PropSpec, StructureSpec } from '@/lib/grid-room'
import { cn } from '@/lib/utils'

export function GridRoomInspector({ draft, selection, edit, select }: {
  draft: GridRoomPlan
  selection: Selection
  edit: EditRoom
  select: (selection: Selection) => void
}) {
  const ask = useConfirm()
  const nextId = (prefix: string) => {
    const ids = new Set([...draft.structures, ...draft.props, ...draft.portals].map(it => it.id))
    let n = (prefix === 'building' ? draft.structures : draft.props).length + 1
    while (ids.has(`${prefix}_${n}`)) n++
    return `${prefix}_${n}`
  }
  const field = selection?.kind === 'structure' ? 'structures' : selection?.kind === 'portal' ? 'portals' : 'props'
  const item = selection && draft[field][selection.index]
  const patch = (changes: Partial<StructureSpec & PropSpec & { targetRoom: string }>) => {
    edit({ ...draft, [field]: draft[field].map((it, i) => i === selection?.index ? { ...it, ...changes } : it) })
  }
  const remove = async () => {
    if (!item || !await ask({ title: `移除「${item.id}」？`, description: '可在此关卡中撤销。', confirmLabel: '移除', danger: true })) return
    edit({ ...draft, [field]: draft[field].filter((_, i) => i !== selection?.index) })
    select(null)
  }
  return <ScrollHint className="w-56 shrink-0 border-l" innerClassName={cn(stack('md'), 'p-3 text-xs')}>
      <span className="font-semibold">物件属性</span>
      <Muted>建筑 {draft.structures.length} · 道具 {draft.props.length} · 门 {draft.portals.length}</Muted>
      <div className={row('xs')}>
        <Button
          size="xs"
          variant="outline"
          className="h-6 px-1.5"
          onClick={() => {
            const next: StructureSpec = {
              id: nextId('building'),
              prefabKeyword: '01_木梁茅草小屋',
              gx: Math.floor(draft.width / 2) - 1,
              gz: Math.floor(draft.depth / 2) - 1,
              gridW: 3,
              gridD: 3,
              yawDeg: 180,
              scale: 1,
              role: 'mid_house',
              addDoorLight: true,
            }
            const nextPlan = { ...draft, structures: [...draft.structures, next] }
            edit(nextPlan)
            select({ kind: 'structure', index: nextPlan.structures.length - 1 })
          }}
        >
          +建筑
        </Button>
        <Button
          size="xs"
          variant="outline"
          className="h-6 px-1.5"
          onClick={() => {
            const next: PropSpec = {
              id: nextId('prop'),
              prefabKeyword: '13_铁箍木桶',
              gx: Math.floor(draft.width / 2),
              gz: Math.floor(draft.depth / 2),
              yawDeg: 0,
              scale: 1,
              layer: 'mid_prop',
            }
            const nextPlan = { ...draft, props: [...draft.props, next] }
            edit(nextPlan)
            select({ kind: 'prop', index: nextPlan.props.length - 1 })
          }}
        >
          +道具
        </Button>
      </div>
      {item ? <div className={cn(stack('sm'), 'border-t pt-3')}>
        <div className={row('xs', { align: 'center' })}>
          <span className="min-w-0 flex-1 truncate font-semibold" title={item.id}>{item.id}</span>
          {field !== 'portals' && <Button size="icon-xs" variant="ghost" aria-label="移除物件" onClick={remove}>
            <Trash2Icon className="text-destructive" />
          </Button>}
        </div>
        {'targetRoom' in item
          ? <label className={stack('xs')}>传送目标<Input value={item.targetRoom} onChange={e => patch({ targetRoom: e.target.value })} /></label>
          : <>
            <label className={stack('xs')}>ID<Input value={item.id} onChange={e => patch({ id: e.target.value })} /></label>
            <label className={stack('xs')}>预制体关键词<Input value={item.prefabKeyword} onChange={e => patch({ prefabKeyword: e.target.value })} /></label>
          </>}
        <div className="grid grid-cols-2 gap-2">
          {(['gx', 'gz'] as const).map(axis => <label key={axis} className={stack('xs')}>{axis}
            <Input type="number" step={field === 'props' ? 0.5 : 1} value={item[axis]} onChange={e => patch({ [axis]: Number(e.target.value) })} />
          </label>)}
          {'gridW' in item && (['gridW', 'gridD'] as const).map(axis => <label key={axis} className={stack('xs')}>
            {axis === 'gridW' ? '宽 W' : '深 D'}
            <Input type="number" min={1} value={item[axis]} onChange={e => patch({ [axis]: Math.max(1, Number(e.target.value)) })} />
          </label>)}
        </div>
      </div> : <Muted>按 V 选择建筑、道具或传送门，拖动可改变位置。</Muted>}
      <details className="border-t pt-3">
        <summary className="cursor-pointer">原始字段</summary>
        <pre className="mt-2 whitespace-pre-wrap break-all">{JSON.stringify(item ?? draft, null, 2)}</pre>
      </details>
  </ScrollHint>
}
