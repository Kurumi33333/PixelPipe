import { useNavigate } from '@tanstack/react-router'
import { WandSparklesIcon } from 'lucide-react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Field, FieldDescription, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import type { RosterProposal } from '@/api'
import { useRosterImport, useTemplates } from '@/queries'

type Row = RosterProposal & { on: boolean }

/** Paste one big setting document; the Agent splits it into per-character design specs
 *  (description, outfit, accessories, palette …), you tick the ones to create (handbook §24). */
export function RosterImport({ pid, onDone }: { pid: string; onDone: () => void }) {
  const navigate = useNavigate()
  const { data: templates = {} } = useTemplates(pid)
  const { split, create } = useRosterImport(pid)
  const [text, setText] = useState('')
  const [rows, setRows] = useState<Row[] | null>(null)
  const [confirm, setConfirm] = useState(true)

  const patch = (i: number, p: Partial<Row>) => setRows(rs => rs && rs.map((r, j) => (j === i ? { ...r, ...p } : r)))
  const picked = rows?.filter(r => r.on && r.name.trim()) ?? []

  async function run() {
    const props = await split.mutateAsync(text)
    setRows(props.map(p => ({ ...p, on: true })))
  }

  async function createAll() {
    if (!picked.length) return
    const r = await create.mutateAsync({ characters: picked.map(({ on: _on, ...c }) => c), confirm })
    onDone()
    if (r.created.length) navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: r.created[0] } })
  }

  if (!rows) {
    return (
      <div className="flex flex-col gap-3">
        <Field>
          <FieldLabel htmlFor="roster-text">整体设定集</FieldLabel>
          <Textarea id="roster-text" rows={10} value={text} onChange={e => setText(e.target.value)}
            placeholder={'直接粘贴世界观 / 角色表：每个角色一段，写名字和外貌、服装、性格都行。\nAgent 会逐个拆出来，补全比例、服装、饰品、调色板。'} />
          <FieldDescription>不是角色的内容（地点、道具、势力）会被跳过。一次最多拆 12 个。</FieldDescription>
        </Field>
        <div className="flex justify-end">
          <Button onClick={run} disabled={!text.trim() || split.isPending}>
            {split.isPending ? <Spinner data-icon="inline-start" /> : <WandSparklesIcon data-icon="inline-start" />}让 Agent 拆分
          </Button>
        </div>
        {split.isPending && <p className="text-xs text-muted-foreground">Agent 正在逐个整理设定，角色多时可能要几分钟。</p>}
      </div>
    )
  }

  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm text-muted-foreground">拆出 {rows.length} 个角色。取消勾选的不会创建，名称和模板可以先改。</p>
      <ul className="flex max-h-[50vh] flex-col gap-2 overflow-y-auto pr-1" data-testid="roster-rows">
        {rows.map((r, i) => (
          <li key={i} className="flex flex-col gap-2 rounded-lg border p-2.5" data-testid="roster-row">
            <div className="flex items-center gap-2">
              <Checkbox checked={r.on} onCheckedChange={v => patch(i, { on: !!v })} aria-label={`创建 ${r.name}`} />
              <Input value={r.name} onChange={e => patch(i, { name: e.target.value })} aria-label="名称" className="h-8 flex-1" />
              <select value={r.template} onChange={e => patch(i, { template: e.target.value })} aria-label="资产模板"
                className="h-8 rounded-md border bg-background px-2 text-sm">
                {Object.entries(templates).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}
              </select>
            </div>
            <p className="line-clamp-2 text-xs text-muted-foreground" title={r.idea}>{r.idea}</p>
            <div className="flex flex-wrap items-center gap-1.5">
              <Badge variant="outline">{r.id}</Badge>
              {r.proportions && <Badge variant="secondary" className="max-w-full truncate">{r.proportions}</Badge>}
              <span className="flex gap-0.5" aria-hidden>
                {(r.palette ?? []).slice(0, 10).map(c => <span key={c.hex + c.name} title={`${c.name} ${c.hex}`} className="size-3.5 rounded-sm border" style={{ background: c.hex }} />)}
              </span>
            </div>
          </li>
        ))}
      </ul>
      <label className="flex items-center gap-2 text-sm">
        <Checkbox checked={confirm} onCheckedChange={v => setConfirm(!!v)} />
        直接确认设定（之后可在角色页修改，改完再抽设定集）
      </label>
      <div className="flex justify-between gap-2">
        <Button variant="ghost" onClick={() => setRows(null)}>重新拆分</Button>
        <Button onClick={createAll} disabled={!picked.length || create.isPending}>
          {create.isPending && <Spinner data-icon="inline-start" />}创建 {picked.length} 个角色
        </Button>
      </div>
    </div>
  )
}
