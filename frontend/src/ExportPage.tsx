// Export page (§435): the approved clips of the whole project, or of one character, as a zip the Unity importer reads.
// Nothing is written to a folder any more: each download is a plain link to the pack endpoint.
import { DownloadIcon, PackageOpenIcon } from 'lucide-react'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { DownloadButton } from '@/components/download-button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { api } from './api'
import { useCharacters } from './queries'
import { Muted, Page, PageTitle, row, stack } from '@/components/layout'

export function ExportPage({ pid }: { pid: string }) {
  const { data: chars, isError, error, refetch, isFetching } = useCharacters(pid)
  if (!chars && isError) return <ErrorState className="h-full" error={error} onRetry={() => refetch()} retrying={isFetching} />
  if (!chars) return <LoadingState className="h-full" label="正在读取角色…" />
  const total = chars.reduce((n, c) => n + c.pack_clips, 0)
  if (!total) {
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
          <CardDescription>共 {total} 个动作片段，含镜像方向。四面参考图不参与打包。</CardDescription>
        </CardHeader>
        <CardContent className={stack('sm')}>
          <div>
            <DownloadButton href={api.packUrl(pid)} disabled={!total}>
              <DownloadIcon data-icon="inline-start" />下载整个资产包
            </DownloadButton>
          </div>
          <details className="text-sm text-muted-foreground">
            <summary className="cursor-pointer">文件清单与 Unity 导入说明</summary>
            <p>每个角色独立目录，含动作 PNG 和 .pixelpipe.json。pack.json 列出片段和身高来源，README.txt 提供导入步骤。</p>
            <p>解压到 Unity 工程 Assets 下，com.pixelpipe.importer 会按清单切片并生成动画。</p>
          </details>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>按角色下载</CardTitle>
          <CardDescription>每个角色单独打包，目录结构与整包一致。</CardDescription>
        </CardHeader>
        <CardContent>
          <ul className={stack('sm')}>
            {chars.map(c => {
              const n = c.pack_clips
              return (
                <li key={c.id} className={row('sm', { align: 'center' })}>
                  <span className="min-w-0 flex-1 truncate text-sm">{c.name}{(c.variant_count ?? 1) > 1 && ` · ${c.variant_name}`}</span>
                  <Muted className="shrink-0 tabular-nums">{n > 0 ? `${n} 个片段` : '暂无已采用'}</Muted>
                  <DownloadButton href={api.packUrl(pid, c.id)} disabled={n === 0} size="sm">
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
