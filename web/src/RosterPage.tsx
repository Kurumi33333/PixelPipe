import { Link } from '@tanstack/react-router'
import { CheckIcon, ChevronDownIcon, DicesIcon, ImagesIcon, Trash2Icon, WandSparklesIcon, XIcon } from 'lucide-react'
import { useState } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardAction, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'
import { api, type RosterEntry } from './api'
import { useCharacterMutations, useRoster, useRosterMutations, useTemplates } from './queries'

const STAGE: Record<RosterEntry['stage'], { label: string; cls?: string }> = {
  new: { label: '未建' },
  draft: { label: '设定草稿' },
  confirmed: { label: '待出设计稿' },
  designed: { label: '设计稿已定', cls: 'bg-pass/15 text-pass' },
}

type Filter = 'all' | 'new' | 'review' | 'designed'
const FILTERS: [Filter, string][] = [['all', '全部'], ['new', '未建'], ['review', '待定稿'], ['designed', '已定稿']]
const inFilter = (e: RosterEntry, f: Filter) =>
  f === 'all' || (f === 'new' ? e.stage === 'new' : f === 'designed' ? e.stage === 'designed' : e.stage !== 'new' && e.stage !== 'designed')

/** Design level 3 (handbook §25): the persistent asset roster, shown as a grid of design-sheet previews. Every card can be
 *  approved, rejected or redrawn on its own; unbuilt entries are built into characters one by one or in a batch. */
export function RosterPage({ pid }: { pid: string }) {
  const { data: roster = [] } = useRoster(pid)
  const { data: templates = {} } = useTemplates(pid)
  const m = useRosterMutations(pid)
  const [text, setText] = useState('')
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [confirm, setConfirm] = useState(true)
  const [filter, setFilter] = useState<Filter>('all')
  const [zoom, setZoom] = useState<{ title: string; src: string } | null>(null)

  const unbuilt = roster.filter(e => e.stage === 'new')
  const sel = unbuilt.filter(e => picked.has(e.id)).map(e => e.id)
  const shown = roster.filter(e => inFilter(e, filter))
  const toggle = (id: string, on: boolean) => setPicked(p => { const n = new Set(p); if (on) n.add(id); else n.delete(id); return n })

  async function importDoc() {
    await m.importDoc.mutateAsync(text)
    setText('')
  }

  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
      <Collapsible>
        <Card>
          <CardHeader>
            <CardTitle>资产设定集 <span className="text-sm font-normal text-muted-foreground">{roster.length} 项 · 未建 {unbuilt.length}</span></CardTitle>
            <CardDescription>每张卡是一个资产的设计稿预览。不合适的可以淘汰或单独重抽，满意的点「定稿」，动作都以它为参考。</CardDescription>
            <CardAction className="flex items-center gap-2">
              <CollapsibleTrigger render={<Button variant="outline" />}>
                <WandSparklesIcon data-icon="inline-start" />追加设定文档<ChevronDownIcon data-icon="inline-end" />
              </CollapsibleTrigger>
              <Button variant="outline" onClick={() => m.sheets.mutate(2)} disabled={m.sheets.isPending}
                title="为所有「设定已确认」且还没有设计稿的角色各抽 2 张设计稿">
                <ImagesIcon data-icon="inline-start" />批量抽设计稿
              </Button>
            </CardAction>
          </CardHeader>
          <CollapsibleContent>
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
          </CollapsibleContent>
        </Card>
      </Collapsible>

      <div className="flex flex-wrap items-center gap-1.5" role="tablist" aria-label="筛选">
        {FILTERS.map(([k, label]) => (
          <Button key={k} size="sm" variant={filter === k ? 'secondary' : 'ghost'} onClick={() => setFilter(k)}>
            {label} <span className="tabular-nums text-muted-foreground">{roster.filter(e => inFilter(e, k)).length}</span>
          </Button>
        ))}
      </div>

      {roster.length === 0 && <p className="py-8 text-center text-sm text-muted-foreground">还没有条目。点右上「追加设定文档」，让 Agent 拆分。</p>}
      <ul className="grid grid-cols-[repeat(auto-fill,minmax(280px,1fr))] gap-3" data-testid="roster-list">
        {shown.map(e => (
          <Entry key={e.id} pid={pid} e={e} templates={templates} on={picked.has(e.id)} onPick={v => toggle(e.id, v)} m={m}
            onZoom={(src, title) => setZoom({ src, title })} />
        ))}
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

      <Dialog open={!!zoom} onOpenChange={o => { if (!o) setZoom(null) }}>
        <DialogContent className="max-w-5xl sm:max-w-5xl">
          <DialogHeader><DialogTitle>{zoom?.title}</DialogTitle></DialogHeader>
          {zoom && <img src={zoom.src} alt={zoom.title} className="pixel max-h-[80vh] w-full rounded-md bg-stage object-contain" />}
        </DialogContent>
      </Dialog>
    </div>
  )
}

function Entry({ pid, e, templates, on, onPick, m, onZoom }: {
  pid: string; e: RosterEntry; templates: Record<string, { label: string }>; on: boolean; onPick: (v: boolean) => void
  m: ReturnType<typeof useRosterMutations>; onZoom: (src: string, title: string) => void
}) {
  const built = e.stage !== 'new'
  const st = STAGE[e.stage]
  const [name, setName] = useState(e.name)
  return (
    <li className="flex flex-col gap-2 rounded-lg border bg-card p-2" data-testid="roster-entry" data-stage={e.stage}>
      {built ? <SheetPreview pid={pid} e={e} onZoom={onZoom} /> : (
        <div className="grid aspect-[3/2] place-items-center rounded-md bg-muted text-xs text-muted-foreground">还没建成资产，没有设计稿</div>
      )}
      <div className="flex items-center gap-2">
        {!built && <Checkbox checked={on} onCheckedChange={v => onPick(!!v)} aria-label={`选择 ${e.name}`} />}
        {built
          ? <Link to="/p/$pid/c/$cid" params={{ pid, cid: e.character_id! }} className="flex-1 truncate text-sm font-medium hover:underline">{e.name}</Link>
          : <Input value={name} onChange={ev => setName(ev.target.value)} aria-label="名称" className="h-8 flex-1"
              onBlur={() => name.trim() && name !== e.name && m.patch.mutate({ id: e.id, fields: { name: name.trim() } })} />}
        <Badge variant="secondary" className={st.cls}>{st.label}</Badge>
        {!built && (
          <Button size="icon" variant="ghost" aria-label={`删除 ${e.name}`} onClick={() => m.remove.mutate(e.id)}><Trash2Icon /></Button>
        )}
      </div>
      <div className="flex items-center gap-2">
        {built
          ? <Badge variant="outline">{templates[e.template]?.label ?? e.template}</Badge>
          : <select value={e.template} aria-label="资产模板" className="h-7 rounded-md border bg-background px-2 text-xs"
              onChange={ev => m.patch.mutate({ id: e.id, fields: { template: ev.target.value } })}>
              {Object.entries(templates).map(([k, t]) => <option key={k} value={k}>{t.label}</option>)}
            </select>}
        <p className="line-clamp-1 flex-1 text-xs text-muted-foreground" title={e.idea}>{e.idea}</p>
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

/** The design sheet of a built character: big preview, the other draws as thumbnails, approve / reject / redraw on this card only. */
function SheetPreview({ pid, e, onZoom }: { pid: string; e: RosterEntry; onZoom: (src: string, title: string) => void }) {
  const cid = e.character_id!
  const cm = useCharacterMutations(pid, cid)
  const [pickedId, setPickedId] = useState<number | null>(null)
  const done = e.sheets.filter(s => s.status === 'done')
  const busy = e.sheets.filter(s => s.status === 'queued' || s.status === 'running').length
  const current = done.find(s => s.id === pickedId) ?? done.find(s => s.id === e.sheet_id) ?? done[done.length - 1]
  const approved = !!current && current.id === e.sheet_id
  return (
    <div className="flex flex-col gap-1.5">
      <div className={cn('relative aspect-[3/2] overflow-hidden rounded-md bg-stage', approved && 'ring-2 ring-pass/60')}>
        {current
          ? <button type="button" className="absolute inset-0 block cursor-zoom-in" onClick={() => onZoom(api.sheetImage(pid, current.id), `${e.name} · 设计稿 #${current.id}`)} aria-label={`放大 ${e.name} 设计稿`}>
              <img src={api.sheetImage(pid, current.id)} alt={`${e.name} 设计稿 #${current.id}`} loading="lazy" className="pixel absolute inset-0 size-full object-contain" />
            </button>
          : <div className="grid size-full place-items-center text-xs text-white/60">{busy ? <Spinner className="text-white/70" /> : '还没有设计稿'}</div>}
        {approved && <Badge className="absolute left-1.5 top-1.5 bg-pass text-background">已定稿</Badge>}
        {busy > 0 && current && <span className="absolute right-1.5 top-1.5 flex items-center gap-1 rounded bg-black/60 px-1.5 py-0.5 text-[11px] text-white"><Spinner className="size-3" />生成中 {busy}</span>}
      </div>
      <div className="flex items-center gap-1.5">
        {done.length > 1 && (
          <div className="flex gap-1">
            {done.map(s => (
              <button key={s.id} type="button" onClick={() => setPickedId(s.id)} aria-label={`看设计稿 #${s.id}`}
                className={cn('h-9 w-14 overflow-hidden rounded border bg-stage', s.id === current?.id && 'ring-2 ring-primary', s.id === e.sheet_id && 'border-pass')}>
                <img src={api.sheetImage(pid, s.id)} alt="" loading="lazy" className="pixel size-full object-contain" />
              </button>
            ))}
          </div>
        )}
        <div className="ml-auto flex items-center gap-1">
          {current && !approved && (
            <Button size="sm" onClick={() => cm.approveSheet.mutate(current.id)} disabled={cm.approveSheet.isPending}><CheckIcon data-icon="inline-start" />定稿</Button>
          )}
          {current && (
            <Button size="sm" variant="ghost" className="text-fail" onClick={() => { cm.rejectSheet.mutate(current.id); setPickedId(null) }}
              title="淘汰这张设计稿（已定稿的也会被撤销）"><XIcon data-icon="inline-start" />淘汰</Button>
          )}
          <Button size="sm" variant="outline" onClick={() => cm.drawSheets.mutate(2)} disabled={cm.drawSheets.isPending || e.stage === 'draft'}
            title={e.stage === 'draft' ? '先去角色页确认文字设定' : '再抽 2 张设计稿，旧的保留'}>
            <DicesIcon data-icon="inline-start" />重抽
          </Button>
        </div>
      </div>
    </div>
  )
}
