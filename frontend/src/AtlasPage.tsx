// Sprite atlas (handbook §493): search the public CC0 dataset of 1.4M native 16x16 sprites, pick the ones you want, collect them into the
// project, download them. Nothing is downloaded up front: the captions are indexed once, sprites are fetched as they are looked at, and every
// fetch goes through the backend's queue (a few at a time), which this page shows.
import { useEffect, useMemo, useRef, useState } from 'react'
import { useInfiniteQuery, useQuery, useQueryClient } from '@tanstack/react-query'
import { CheckIcon, DownloadIcon, SearchIcon, Trash2Icon } from 'lucide-react'
import { ContentState, EmptyState, ErrorState, LoadingState } from '@/components/states'
import { useConfirm } from '@/components/confirm'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Press } from '@/components/press'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'
import { Ring } from '@/components/tile'
import { VirtualGrid } from '@/components/virtual-grid'
import { notify } from '@/lib/notify'
import { cn } from '@/lib/utils'
import { api, type AtlasHit, type AtlasItem } from './api'

const PAGE = 105
// dense, caption-less wall like the source site: many small sprites at a glance, the caption shows on hover
const GRID = 'grid grid-cols-[repeat(auto-fill,minmax(4.75rem,1fr))] gap-1.5'
const GRID_MINE = 'grid grid-cols-[repeat(auto-fill,minmax(6.5rem,1fr))] gap-3'
const SUGGEST = ['sword', 'potion', 'barrel', 'chest', 'key', 'mushroom', 'torch', 'bread']

/** One sprite, big and unsmoothed on the stage colour. */
function Sprite({ src, alt, pad = 'p-2' }: { src: string; alt: string; pad?: string }) {
  const [state, setState] = useState<'wait' | 'ok' | 'bad'>('wait')
  const [tries, setTries] = useState(0)
  const timer = useRef(0)
  useEffect(() => () => window.clearTimeout(timer.current), [])
  // the server answers "not yet" while it is still fetching a sprite; ask again (1 s at first, slowing to 4 s, ~1 min in all) before giving up, so no slow download holds the browser's connections
  const failed = () => { if (tries < 24) { timer.current = window.setTimeout(() => setTries(t => t + 1), Math.min(4000, 1000 + tries * 250)) } else setState('bad') }
  return (
    <>
      {state === 'wait' && <span className="absolute inset-0 bg-muted/60" aria-hidden />}
      {state === 'bad' && <span className="absolute inset-0 grid place-items-center text-xs text-muted-foreground">取图失败</span>}
      <img key={tries} src={tries ? `${src}${src.includes('?') ? '&' : '?'}retry=${tries}` : src} alt={alt} loading="lazy" decoding="async" draggable={false} onLoad={() => setState('ok')} onError={failed}
        className={cn('pixel absolute inset-0 size-full object-contain', pad, state === 'ok' ? 'opacity-100' : 'opacity-0')} />
    </>
  )
}

export function AtlasPage({ pid }: { pid: string }) {
  const qc = useQueryClient()
  const ask = useConfirm()
  const [text, setText] = useState('')
  const [q, setQ] = useState('')
  const [view, setView] = useState<'search' | 'mine'>('search')
  const [picked, setPicked] = useState<Map<number, AtlasHit>>(new Map())
  const [busy, setBusy] = useState(false)
  const [tag, setTag] = useState('')

  const status = useQuery({ queryKey: ['atlas-status'], queryFn: api.atlasStatus, refetchInterval: s => {
    const d = s.state.data   // fast only while something is being fetched; an idle page asks rarely
    return d?.index.state !== 'ready' ? 1500 : d.queue.active + d.queue.waiting > 0 ? 1000 : 5000
  } })
  const index = status.data?.index
  useEffect(() => {
    if (index?.state === 'none') void api.atlasIndex().then(() => qc.invalidateQueries({ queryKey: ['atlas-status'] }))
  }, [index?.state, qc])
  const ready = index?.state === 'ready'

  const mine = useQuery({ queryKey: ['atlas-mine', pid], queryFn: () => api.atlasItems(pid) })
  const items = useMemo(() => mine.data?.items ?? [], [mine.data])
  const tags = useMemo(() => { const m = new Map<string, number>(); for (const i of items) if (i.tag) m.set(i.tag, (m.get(i.tag) ?? 0) + 1); return [...m] }, [items])
  const have = useMemo(() => new Set(items.map(i => i.idx)), [items])

  const hits = useInfiniteQuery({
    queryKey: ['atlas-search', q], enabled: !!q && ready, staleTime: Infinity, retry: false,
    queryFn: ({ pageParam }) => api.atlasSearch(q, pageParam, PAGE), initialPageParam: 0,
    getNextPageParam: (last, all) => { const n = all.reduce((a, p) => a + p.items.length, 0); return last.items.length && n < last.total ? n : undefined },
  })
  const shown = useMemo(() => hits.data?.pages.flatMap(p => p.items) ?? [], [hits.data])
  useEffect(() => { void qc.invalidateQueries({ queryKey: ['atlas-status'] }) }, [hits.dataUpdatedAt, qc])   // a new page of hits starts fetches: show the queue at once
  const mineShown = useMemo(() => items.filter(i => !tag || i.tag === tag), [items, tag])
  const total = hits.data?.pages[0]?.total ?? 0

  const go = (word: string) => { const w = word.trim(); if (!w) return; setText(w); setQ(w); setView('search'); setPicked(new Map()) }
  const toggle = (h: AtlasHit) => setPicked(m => { const n = new Map(m); if (n.has(h.idx)) n.delete(h.idx); else n.set(h.idx, h); return n })
  const collect = async () => {
    setBusy(true)
    try {
      const r = await api.atlasCollect(pid, [...picked.values()].map(h => ({ ...h, tag: q })))
      await qc.invalidateQueries({ queryKey: ['atlas-mine', pid] })
      notify.ok(`已收进项目 ${r.items.length} 张`)
      setPicked(new Map())
    } catch (e) { notify.fail('没收成', e) } finally { setBusy(false) }
  }
  const remove = async (it: AtlasItem) => {
    if (!(await ask({ title: `把「${it.caption}」从项目里删掉？`, description: '只删项目里这一份，素材库里还能再搜到。', danger: true }))) return
    try { await api.atlasRemove(pid, it.slug); await qc.invalidateQueries({ queryKey: ['atlas-mine', pid] }) } catch (e) { notify.fail('没删掉', e) }
  }

  const queue = status.data?.queue
  const fetching = (queue?.active ?? 0) + (queue?.waiting ?? 0)

  return (
    <Page width="full" data-testid="atlas-page">
      <div className={row('md', { align: 'center', wrap: true })}>
        <PageTitle>素材库</PageTitle>
        <Muted>CC0 公共领域 · 16×16 原生像素 · 140 万张，按需取图，不下载整库</Muted>
        {fetching > 0 && <Muted className={cn(row('xs', { align: 'center' }), 'ml-auto tabular-nums')}><Spinner className="size-3" />取图队列：{queue?.active} 进行 · {queue?.waiting} 排队</Muted>}
      </div>

      {!ready
        ? index?.state === 'failed'
          ? <ErrorState title="索引没建好" error={index.error} onRetry={() => void api.atlasIndex().then(() => qc.invalidateQueries({ queryKey: ['atlas-status'] }))} />
          : <ContentState role="status" icon={<Spinner className="size-8 text-muted-foreground" />}
              title={`正在建立搜索索引 ${index?.done ?? 0}/${index?.total ?? 15}`} />
        : (
          <>
            <div className={row('xs', { align: 'center', wrap: true })}>
              <Input className="w-72" placeholder="用英文搜：sword、red potion、wooden barrel…" value={text} aria-label="搜索素材"
                onChange={e => setText(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') go(text) }} />
              <Button onClick={() => go(text)} disabled={!text.trim()}><SearchIcon data-icon="inline-start" />搜索</Button>
              <span className="ml-auto" />
              <Button size="sm" variant={view === 'search' ? 'default' : 'outline'} onClick={() => setView('search')}>搜索结果</Button>
              <Button size="sm" variant={view === 'mine' ? 'default' : 'outline'} onClick={() => setView('mine')}>已收进项目 {items.length}</Button>
            </div>

            {view === 'search'
              ? !q
                ? <EmptyState title="输入英文关键词搜索" icon={<SearchIcon className="size-8 text-muted-foreground" />}
                    action={<div className={cn(row('xs', { wrap: true }), 'justify-center')}>{SUGGEST.map(w => <Button key={w} size="sm" variant="outline" onClick={() => go(w)}>{w}</Button>)}</div>} />
                : hits.isError ? <ErrorState title="搜索失败" error={hits.error} onRetry={() => void hits.refetch()} retrying={hits.isFetching} />
                : hits.isPending ? <LoadingState label="正在搜索…" className="h-48" />
                : shown.length === 0 ? <EmptyState title={`没有「${q}」`} hint="换个英文词，或更短的词" />
                : (
                  <div className={stack('lg')}>
                    <Muted className={cn(row('xs', { align: 'center' }), 'tabular-nums')}>共 {total.toLocaleString()} 张，已显示 {shown.length}。点图选中，可以多选；鼠标停在图上看描述。{fetching > 0 && <><Spinner className="size-3" />正在取图，还剩 {fetching} 张</>}</Muted>
                    <VirtualGrid className={GRID} data-testid="atlas-grid" items={shown} itemKey={h => h.idx}>
                      {h => {
                        const mineAlready = have.has(h.idx), on = picked.has(h.idx)
                        return (
                          <Press onClick={() => !mineAlready && toggle(h)} title={`${h.caption}${mineAlready ? '（已在项目里）' : ''}`} data-testid="atlas-tile" data-idx={h.idx}
                            className="group block w-full min-w-0">
                            <div className={cn('relative aspect-square overflow-hidden rounded-md bg-stage transition-opacity', mineAlready && 'opacity-60')}>
                              <Sprite src={api.atlasImg(h.idx)} alt={h.caption} />
                              {(on || mineAlready) && <Ring className={mineAlready ? 'ring-pass' : 'ring-white'} />}
                              {(on || mineAlready) && <span className="absolute right-1 top-1 z-30 rounded-full bg-black/60 p-0.5 text-white"><CheckIcon className="size-3" /></span>}
                            </div>
                          </Press>
                        )
                      }}
                    </VirtualGrid>
                    {hits.hasNextPage && (
                      <div className="flex justify-center">
                        <Button variant="outline" disabled={hits.isFetchingNextPage} onClick={() => void hits.fetchNextPage()}>
                          {hits.isFetchingNextPage && <Spinner data-icon="inline-start" />}再来 {PAGE} 张
                        </Button>
                      </div>
                    )}
                  </div>
                )
              : items.length === 0
                ? <EmptyState title="还没有收进项目的小图" hint="在搜索结果里点图选中，再点「收进项目」" />
                : (
                  <div className={stack('lg')}>
                    <div className={row('xs', { align: 'center', wrap: true })}>
                      <Muted className="flex-1">收进项目的都是 CC0，来源和描述记在 manifest 里。下载时可按整数倍放大，仍是干净的像素。</Muted>
                      <Button size="sm" variant="outline" render={<a href={api.atlasPackUrl(pid, 1)} download />} nativeButton={false}><DownloadIcon data-icon="inline-start" />全部 原尺寸</Button>
                      <Button size="sm" variant="outline" render={<a href={api.atlasPackUrl(pid, 8)} download />} nativeButton={false}><DownloadIcon data-icon="inline-start" />全部 ×8</Button>
                    </div>
                    {tags.length > 1 && (
                      <div className={row('xs', { wrap: true })} data-testid="atlas-tags">
                        <Button size="sm" variant={tag ? 'outline' : 'default'} onClick={() => setTag('')}>全部 {items.length}</Button>
                        {tags.map(([t, n]) => <Button key={t} size="sm" variant={tag === t ? 'default' : 'outline'} onClick={() => setTag(t)}>{t} {n}</Button>)}
                      </div>
                    )}
                    <VirtualGrid className={GRID_MINE} data-testid="atlas-mine" items={mineShown} itemKey={it => it.slug}>
                      {it => (
                        <div className={cn(stack('xs'), 'min-w-0')} data-testid="atlas-item">
                          <div className="relative aspect-square overflow-hidden rounded-md bg-stage">
                            <Sprite src={api.atlasSpriteUrl(pid, it.slug, 1)} alt={it.caption} pad="p-3" />
                            <div className={cn(row('xs'), 'absolute bottom-1 right-1 z-10 rounded-md bg-black/70 text-white [&_button]:text-white [&_button:hover]:bg-white/15')}>
                              <Button size="icon-sm" variant="ghost" aria-label={`下载 ${it.caption}（×8）`} title="下载 ×8" render={<a href={api.atlasSpriteUrl(pid, it.slug, 8)} download={`${it.slug}.png`} />} nativeButton={false}><DownloadIcon /></Button>
                              <Button size="icon-sm" variant="ghost" aria-label={`删除 ${it.caption}`} title="从项目里删掉" onClick={() => void remove(it)}><Trash2Icon /></Button>
                            </div>
                          </div>
                          <span className="truncate px-0.5 text-xs" title={it.caption}>{it.caption}</span>
                        </div>
                      )}
                    </VirtualGrid>
                  </div>
                )}

            {view === 'search' && picked.size > 0 && (
              <div className="sticky bottom-0 z-10 flex justify-center">
                <div className={cn(row('sm', { align: 'center' }), 'rounded-xl border bg-background/95 p-2 shadow-sm')} data-testid="atlas-bar">
                  <span className="px-2 text-sm tabular-nums">已选 {picked.size} 张</span>
                  <Button size="sm" variant="ghost" onClick={() => setPicked(new Map())}>清除选择</Button>
                  <Button disabled={busy} onClick={() => void collect()}>{busy && <Spinner data-icon="inline-start" />}收进项目</Button>
                </div>
              </div>
            )}
          </>
        )}
    </Page>
  )
}
