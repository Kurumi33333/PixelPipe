import { Link } from '@tanstack/react-router'
import { ChevronDownIcon, ImagesIcon, Trash2Icon, WandSparklesIcon } from 'lucide-react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import type { RosterEntry } from './api'
import { useRoster, useRosterMutations, useTemplates } from './queries'

const STAGE: Record<RosterEntry['stage'], { label: string; cls?: string }> = {
  new: { label: '未建' },
  draft: { label: '设定草稿' },
  confirmed: { label: '设定已确认', cls: 'bg-pass/15 text-pass' },
  designed: { label: '设计稿已定', cls: 'bg-pass/15 text-pass' },
}

/** Design level 3 (handbook §25): the persistent asset roster. Paste / append a setting document, the Agent splits it
 *  into entries, each entry is built into an asset (design level 4) one by one or in a batch. */
export function RosterPage({ pid }: { pid: string }) {
  const { data: roster = [] } = useRoster(pid)
  const { data: templates = {} } = useTemplates(pid)
  const m = useRosterMutations(pid)
  const [text, setText] = useState('')
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [confirm, setConfirm] = useState(true)

  const unbuilt = roster.filter(e => e.stage === 'new')
  const sel = unbuilt.filter(e => picked.has(e.id)).map(e => e.id)
  const toggle = (id: string, on: boolean) => setPicked(p => { const n = new Set(p); if (on) n.add(id); else n.delete(id); return n })

  async function importDoc() {
    await m.importDoc.mutateAsync(text)
    setText('')
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
      <Card>
        <CardHeader>
          <CardTitle>资产设定集</CardTitle>
          <CardDescription>
            世界观下的资产清单。粘贴一份整体设定（可以分多次追加），Agent 会参照世界观逐个拆成条目；条目再逐个或批量建成资产，进入各自的设计稿。
          </CardDescription>
        </CardHeader>
        <CardContent className="flex flex-col gap-2">
          <Textarea aria-label="整体设定集" rows={5} value={text} onChange={e => setText(e.target.value)}
            placeholder={'每个角色 / 生物一段，写名字和外貌、服装、性格都行。\n不是资产的内容（地点、势力、剧情）会被跳过。一次最多拆 12 个。'} />
          <div className="flex items-center justify-between gap-2">
            <p className="text-xs text-muted-foreground">{m.importDoc.isPending ? 'Agent 正在逐个整理，条目多时可能要几分钟。' : '已有的条目不会被覆盖，重复的 id 自动加后缀。'}</p>
            <Button onClick={importDoc} disabled={!text.trim() || m.importDoc.isPending}>
              {m.importDoc.isPending ? <Spinner data-icon="inline-start" /> : <WandSparklesIcon data-icon="inline-start" />}让 Agent 拆分并追加
            </Button>
          </div>
        </CardContent>
      </Card>

      <Card className="min-h-0">
        <CardHeader>
          <CardTitle>条目 <span className="text-sm font-normal text-muted-foreground">{roster.length} 项 · 未建 {unbuilt.length}</span></CardTitle>
          <CardAction className="flex items-center gap-2">
            <Button variant="outline" onClick={() => m.sheets.mutate(2)} disabled={m.sheets.isPending}
              title="为所有「设定已确认」且还没有设计稿的角色各抽 2 张设计稿">
              <ImagesIcon data-icon="inline-start" />批量抽设计稿
            </Button>
          </CardAction>
        </CardHeader>
        <CardContent className="flex flex-col gap-2">
          {roster.length === 0 && <p className="py-8 text-center text-sm text-muted-foreground">还没有条目。粘贴设定文档，让 Agent 拆分。</p>}
          <ul className="flex flex-col gap-2" data-testid="roster-list">
            {roster.map(e => <Entry key={e.id} pid={pid} e={e} templates={templates} on={picked.has(e.id)} onPick={v => toggle(e.id, v)} m={m} />)}
          </ul>
          {unbuilt.length > 0 && (
            <div className="sticky bottom-0 flex items-center justify-between gap-3 rounded-lg border bg-background p-2.5">
              <label className="flex items-center gap-2 text-sm">
                <Checkbox checked={confirm} onCheckedChange={v => setConfirm(!!v)} />直接确认设定
              </label>
              <div className="flex gap-2">
                <Button variant="ghost" onClick={() => setPicked(new Set(unbuilt.map(e => e.id)))}>全选未建</Button>
                <Button onClick={async () => { await m.build.mutateAsync({ ids: sel, confirm }); setPicked(new Set()) }} disabled={!sel.length || m.build.isPending}>
                  {m.build.isPending && <Spinner data-icon="inline-start" />}创建 {sel.length} 个资产
                </Button>
              </div>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  )
}

function Entry({ pid, e, templates, on, onPick, m }: {
  pid: string; e: RosterEntry; templates: Record<string, { label: string }>; on: boolean; onPick: (v: boolean) => void
  m: ReturnType<typeof useRosterMutations>
}) {
  const built = e.stage !== 'new'
  const st = STAGE[e.stage]
  const [name, setName] = useState(e.name)
  return (
    <li className="flex flex-col gap-2 rounded-lg border p-2.5" data-testid="roster-entry" data-stage={e.stage}>
      <div className="flex items-center gap-2">
        {!built && <Checkbox checked={on} onCheckedChange={v => onPick(!!v)} aria-label={`选择 ${e.name}`} />}
        {built
          ? <Link to="/p/$pid/c/$cid" params={{ pid, cid: e.character_id! }} className="flex-1 truncate text-sm font-medium hover:underline">{e.name}</Link>
          : <Input value={name} onChange={ev => setName(ev.target.value)} aria-label="名称" className="h-8 flex-1"
              onBlur={() => name.trim() && name !== e.name && m.patch.mutate({ id: e.id, fields: { name: name.trim() } })} />}
        {built
          ? <Badge variant="outline">{templates[e.template]?.label ?? e.template}</Badge>
          : <select value={e.template} aria-label="资产模板" className="h-8 rounded-md border bg-background px-2 text-sm"
              onChange={ev => m.patch.mutate({ id: e.id, fields: { template: ev.target.value } })}>
              {Object.entries(templates).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}
            </select>}
        <Badge variant="secondary" className={st.cls}>{st.label}</Badge>
        {!built && (
          <Button size="icon" variant="ghost" aria-label={`删除 ${e.name}`} onClick={() => m.remove.mutate(e.id)}><Trash2Icon /></Button>
        )}
      </div>
      <p className="line-clamp-2 text-xs text-muted-foreground" title={e.idea}>{e.idea}</p>
      <div className="flex flex-wrap items-center gap-1.5">
        <Badge variant="outline">{e.id}</Badge>
        {e.spec.proportions && <Badge variant="secondary" className="max-w-full truncate">{e.spec.proportions}</Badge>}
        <span className="flex gap-0.5" aria-hidden>
          {(e.spec.palette ?? []).slice(0, 10).map(c => <span key={c.hex + c.name} title={`${c.name} ${c.hex}`} className="size-3.5 rounded-sm border" style={{ background: c.hex }} />)}
        </span>
      </div>
      {e.source && (
        <Collapsible>
          <CollapsibleTrigger className="flex items-center gap-1 text-xs text-muted-foreground hover:text-foreground">
            <ChevronDownIcon className="size-3" />设定原文
          </CollapsibleTrigger>
          <CollapsibleContent><p className="mt-1 whitespace-pre-wrap rounded-md bg-muted p-2 text-xs">{e.source}</p></CollapsibleContent>
        </Collapsible>
      )}
    </li>
  )
}
