// Export page (§435): the approved clips of the whole project, or of one character, as a zip the Unity importer reads.
// Nothing is written to a folder any more: each download is a plain link to the pack endpoint.
import { DownloadIcon, PackageOpenIcon } from 'lucide-react'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import type { ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { api } from './api'
import { useCharacters, usePackClips } from './queries'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'

export function ExportPage({ pid }: { pid: string }) {
  const { data: chars, isError, error, refetch, isFetching } = useCharacters(pid)
  const ids = chars?.map(c => c.id) ?? []
  const { ready, counts } = usePackClips(pid, ids)
  if (!chars && isError) return <ErrorState className="h-full" error={error} onRetry={() => refetch()} retrying={isFetching} />
  if (!chars) return <LoadingState className="h-full" label="正在读取角色…" />
  const total = ids.reduce((n, id) => n + (counts[id] ?? 0), 0)
  if (ready && total === 0) {
    return <Page width="full" className="h-full min-h-0">
      <PageTitle>导出资产包</PageTitle>
      <EmptyState title="暂无可导出动作" hint="采用动作后即可下载资产包。"
        icon={<PackageOpenIcon className="size-8 text-muted-foreground" />} />
    </Page>
  }

  return (
    <Page width="medium" className="h-full overflow-y-auto">
      <PageTitle>导出资产包</PageTitle>
      <Card>
        <CardHeader>
          <CardTitle>整个项目的资产包</CardTitle>
          <CardDescription>
            一个 zip：每个角色一个目录，里面是已采用片段的 &lt;片段&gt;.png 和 &lt;片段&gt;.pixelpipe.json；根目录的 pack.json 列出每个角色有哪些片段、身高从哪来，README.txt 讲怎么放进 Unity。
          </CardDescription>
        </CardHeader>
        <CardContent className={stack('sm')}>
          <div>
            <DownloadButton href={api.packUrl(pid)} disabled={!ready}>
              <DownloadIcon data-icon="inline-start" />下载整个资产包
            </DownloadButton>
          </div>
          <Muted>
            {!ready
              ? '正在统计已采用的片段…'
              : `共 ${total} 个片段。解压到 Unity 工程的 Assets 下，com.pixelpipe.importer 会按每个 .pixelpipe.json 切片并生成动画。`}
          </Muted>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>按角色下载</CardTitle>
          <CardDescription>每个角色单独一个 zip，目录结构和整包里的一样。四面只是动作的参考图，不在包里。</CardDescription>
        </CardHeader>
        <CardContent>
          <ul className={stack('sm')}>
            {chars.map(c => {
              const n = counts[c.id] ?? 0
              return (
                <li key={c.id} className={row('sm', { align: 'center' })}>
                  <span className="min-w-0 flex-1 truncate text-sm">{c.name}</span>
                  <Muted className="shrink-0 tabular-nums">{n > 0 ? `${n} 个片段` : '暂无已采用'}</Muted>
                  <DownloadButton href={api.packUrl(pid, c.id)} disabled={!ready || n === 0} size="sm">
                    下载此角色
                  </DownloadButton>
                </li>
              )
            })}
          </ul>
        </CardContent>
      </Card>
    </Page>
  )
}

/** A download link wearing the Button look; a disabled button when nothing would be in the zip. */
function DownloadButton({ href, disabled, size, children }: { href: string; disabled: boolean; size?: 'sm'; children: ReactNode }) {
  if (disabled) return <Button disabled size={size}>{children}</Button>
  return <Button render={<a href={href} download />} nativeButton={false} size={size}>{children}</Button>
}
