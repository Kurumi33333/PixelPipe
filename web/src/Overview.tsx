import { CheckIcon, MinusIcon, UploadIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Field, FieldDescription, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { Page, PageBody, PageHead } from '@/components/page'
import { useProject, useProjectMutations } from './queries'

const DEFAULT_UNITY = 'D:\\Code_project\\PixelPipe\\spikes\\04-unity\\UnityTest\\Assets\\PixelPipe'

/** Project landing page: art spec summary and Unity export. */
export function Overview({ pid }: { pid: string }) {
  const { data: cfg } = useProject(pid)
  const { exportUnity } = useProjectMutations(pid)
  const key = `pp.unityDir.${pid}`
  const [dir, setDir] = useState(() => {
    try { return localStorage.getItem(key) || DEFAULT_UNITY } catch { return DEFAULT_UNITY }
  })
  const doExport = () => {
    try { localStorage.setItem(key, dir) } catch { /* private mode */ }
    exportUnity.mutate(dir)
  }

  if (!cfg) return <PageBody><Skeleton className="h-64 w-full max-w-3xl" /></PageBody>
  const rows: [string, string][] = [
    ['风格词', cfg.art.style_tags],
    ['格子 / PPU', `${cfg.art.tile_px}px / ${cfg.art.ppu}`],
    ['调色板', `${cfg.art.palette_colors} 色`],
    ['背景色 / 默认布局', `${cfg.generation.chroma_key} / ${cfg.generation.sheet_layout.join('×')}`],
    ...Object.entries(cfg.classes).map(([k, c]): [string, string] => [
      k,
      [c.cell && `帧格 ${c.cell.join('×')}`, c.native_height_px && `身高 ${c.native_height_px.join('–')}px`, c.pivot].filter(Boolean).join(' · '),
    ]),
  ]

  return (
    <Page>
      <PageHead>
        <div>
          <h1 className="text-xl font-semibold">{cfg.name}</h1>
          <p className="text-sm text-muted-foreground">从左侧选择角色，或新建一个角色开始。</p>
        </div>
      </PageHead>
      <PageBody className="flex flex-col gap-5 [&>*]:max-w-3xl">
        <Card>
          <CardHeader>
            <CardTitle>美术规格</CardTitle>
            <CardDescription>来自 projects/{pid}/project.json</CardDescription>
          </CardHeader>
          <CardContent>
            <dl className="grid grid-cols-[10rem_1fr] gap-x-4 gap-y-1.5 text-xs">
              {rows.map(([k, v]) => (
                <div key={k} className="contents">
                  <dt className="text-muted-foreground">{k}</dt>
                  <dd>{v || '—'}</dd>
                </div>
              ))}
            </dl>
          </CardContent>
        </Card>

        <Card id="export" className="scroll-mt-6">
          <CardHeader>
            <CardTitle>导出到 Unity</CardTitle>
            <CardDescription>把已采用的资产写成 PNG + .pixelpipe.json，由 com.pixelpipe.importer 自动切片并生成动画</CardDescription>
          </CardHeader>
          <CardContent className="flex flex-col gap-3">
            <Field>
              <FieldLabel htmlFor="unity-dir">Unity 项目里的 Assets 目录</FieldLabel>
              <div className="flex gap-2">
                <Input id="unity-dir" value={dir} onChange={e => setDir(e.target.value)} onKeyDown={e => { if (e.key === 'Enter' && dir && !exportUnity.isPending) doExport() }} />
                <Button onClick={doExport} disabled={!dir || exportUnity.isPending}>
                  <UploadIcon data-icon="inline-start" />导出
                </Button>
              </div>
              <FieldDescription>每个角色一个子目录，已有的同名片段会被覆盖。路径会记在这台浏览器里。</FieldDescription>
            </Field>
            {exportUnity.data && (
              <ul className="flex flex-col gap-1 text-xs">
                {exportUnity.data.written.length === 0 && <li className="text-muted-foreground">还没有已采用的资产。</li>}
                {exportUnity.data.written.map(w => (
                  <li key={w} className="flex items-center gap-1.5 text-pass"><CheckIcon className="size-3.5" />{w}</li>
                ))}
                {exportUnity.data.skipped.map(s => (
                  <li key={s} className="flex items-center gap-1.5 text-muted-foreground"><MinusIcon className="size-3.5" />跳过（不是工作台格式）：{s}</li>
                ))}
              </ul>
            )}
          </CardContent>
        </Card>
      </PageBody>
    </Page>
  )
}
