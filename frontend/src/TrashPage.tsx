// Recycle bin (handbook §576): everything the user deleted sits here until it is restored or erased for good. The backend's
// one deletion entry (`trash.py`) fills it; this page is the only place where "really deleted" happens.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { RotateCcwIcon, Trash2Icon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { useConfirm } from '@/components/confirm'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'
import { EmptyState, ErrorState, InlineState, LoadingState } from '@/components/states'
import { notify } from '@/lib/notify'
import { api } from './api'

const KIND: Record<string, string> = {
  character: '角色', character_work: '角色的生成结果', candidate: '候选', sheet: '设计稿',
  effect: '特效', effect_render: '特效库', atlas: '素材库', texture: '贴图',
}

const size = (b: number) => (b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`)
const when = (iso: string) => iso.slice(0, 16).replace('T', ' ')

export function TrashPage({ pid }: { pid: string }) {
  const qc = useQueryClient()
  const ask = useConfirm()
  const key = ['project', pid, 'trash']
  const { data, isError, error, refetch, isFetching } = useQuery({ queryKey: key, queryFn: () => api.trash(pid) })
  // Anything restored or erased changes what the other pages list.
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', pid] })
  const restore = useMutation({
    mutationFn: (id: string) => api.restoreTrash(pid, id),
    onSuccess: r => { refresh(); notify.ok('已恢复', r.label) },
    onError: e => notify.fail('恢复失败', e),
  })
  const purge = useMutation({
    mutationFn: (id: string) => api.purgeTrash(pid, id),
    onSuccess: r => { refresh(); notify.ok('已彻底删除', size(r.bytes)) },
    onError: e => notify.fail('删除失败', e),
  })
  const empty = useMutation({
    mutationFn: () => api.emptyTrash(pid),
    onSuccess: r => { refresh(); notify.ok('回收站已清空', `${r.purged} 项，释放 ${size(r.bytes)}`) },
    onError: e => notify.fail('清空失败', e),
  })
  const purgeLegacy = useMutation({
    mutationFn: (path: string) => api.purgeLegacyBackup(pid, path),
    onSuccess: r => { refresh(); notify.ok('已删除旧备份', size(r.bytes)) },
    onError: e => notify.fail('删除失败', e),
  })

  const purgeAllLegacy = useMutation({
    mutationFn: () => api.purgeAllLegacyBackups(pid),
    onSuccess: r => { refresh(); notify.ok('旧备份已全部删除', `${r.purged} 个，释放 ${size(r.bytes)}`) },
    onError: e => notify.fail('删除失败', e),
  })

  if (isError) return <div className="flex h-full min-h-0"><ErrorState error={error} onRetry={() => refetch()} retrying={isFetching} /></div>
  if (!data) return <LoadingState className="h-full" />
  if (!data.items.length && !data.legacy.length) {
    return <Page width="full" className="h-full min-h-0">
      <PageTitle>回收站</PageTitle>
      <EmptyState title="回收站是空的" icon={<Trash2Icon className="size-8 text-muted-foreground" />} />
    </Page>
  }
  const busy = restore.isPending || purge.isPending || empty.isPending || purgeLegacy.isPending || purgeAllLegacy.isPending
  const legacyTotal = data.legacy.reduce((n, b) => n + b.bytes, 0)
  const total = data.items.reduce((n, i) => n + i.bytes, 0)

  async function erase(id: string, label: string) {
    if (await ask({ title: `彻底删除「${label}」？`, description: '这一项会从磁盘上消失，不能再恢复。', danger: true, confirmLabel: '彻底删除' })) purge.mutate(id)
  }
  async function eraseAll() {
    if (await ask({ title: '清空回收站？', description: `${data!.items.length} 项（${size(total)}）会从磁盘上消失，不能再恢复。`, danger: true, confirmLabel: '清空' })) empty.mutate()
  }
  async function eraseLegacy(path: string) {
    if (await ask({ title: '删除这个旧备份？', description: `${path}：从磁盘上消失，不能再恢复。`, danger: true, confirmLabel: '删除' })) purgeLegacy.mutate(path)
  }

  async function eraseAllLegacy() {
    if (await ask({ title: '删除全部旧备份？', description: `${data!.legacy.length} 个文件（${size(legacyTotal)}）会从磁盘上消失，不能再恢复。`, danger: true, confirmLabel: '全部删除' })) purgeAllLegacy.mutate()
  }

  return (
    <Page width="full" className="h-full overflow-y-auto">
      <div className={row('md', { align: 'baseline' })}>
        <PageTitle>回收站</PageTitle>
        <Muted className="flex-1">删除的内容先到这里，可以恢复；从这里删除才是真的删掉。恢复会放回原位，原位有同名文件时拒绝，不覆盖新内容。</Muted>
        {data.items.length > 0 && (
          <>
            <Muted className="shrink-0 tabular-nums">{data.items.length} 项 · {size(total)}</Muted>
            <Button size="sm" variant="outline" className="text-fail" disabled={busy} onClick={eraseAll}>清空回收站</Button>
          </>
        )}
      </div>

      {data.items.length === 0
        ? <InlineState>暂无可恢复项目</InlineState>
        : (
          <ul className={stack('sm')}>
            {data.items.map(it => (
              <li key={it.id} className={row('sm', { align: 'center' })}>
                <div className={`${stack('xs')} min-w-0 flex-1`}>
                  <span className="truncate text-sm">{it.label}</span>
                  <Muted className="truncate">
                    {KIND[it.kind] ?? it.kind} · {when(it.deleted_at)} · {it.file_count} 个文件 · {size(it.bytes)}
                  </Muted>
                </div>
                <Button size="sm" variant="outline" disabled={busy} onClick={() => restore.mutate(it.id)}>
                  <RotateCcwIcon data-icon="inline-start" />恢复
                </Button>
                <Button size="icon-sm" variant="ghost" className="text-fail" disabled={busy} aria-label={`彻底删除${it.label}`}
                  title="彻底删除（不能恢复）" onClick={() => erase(it.id, it.label)}>
                  <Trash2Icon />
                </Button>
              </li>
            ))}
          </ul>
        )}

      {data.legacy.length > 0 && (
        <section className={stack('sm')}>
          <div className={row('md', { align: 'baseline' })}>
            <h2 className="text-sm font-medium">旧备份</h2>
            <Muted className="flex-1">回收站出现之前、或清空资料库等流程留下的备份，不能在这里恢复，只能删。</Muted>
            <Muted className="shrink-0 tabular-nums">{data.legacy.length} 个 · {size(legacyTotal)}</Muted>
            <Button size="sm" variant="outline" className="text-fail" disabled={busy} onClick={eraseAllLegacy}>全部删除</Button>
          </div>
          <ul className={stack('sm')}>
            {data.legacy.map(b => (
              <li key={b.path} className={row('sm', { align: 'center' })}>
                <span className="min-w-0 flex-1 truncate text-sm">{b.path}</span>
                <Muted className="shrink-0 tabular-nums">{when(b.modified)} · {size(b.bytes)}</Muted>
                <Button size="icon-sm" variant="ghost" className="text-fail" disabled={busy} aria-label={`删除备份 ${b.path}`}
                  title="删除这个备份（不能恢复）" onClick={() => eraseLegacy(b.path)}>
                  <Trash2Icon />
                </Button>
              </li>
            ))}
          </ul>
        </section>
      )}
    </Page>
  )
}
