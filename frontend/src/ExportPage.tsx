import { CheckIcon, MinusIcon, UploadIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Field, FieldDescription, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { useProjectMutations } from './queries'
import { Page, PageTitle, row, stack } from '@/components/layout'
import { cn } from '@/lib/utils'

const DEFAULT_UNITY = 'D:\\Code_project\\PixelPipe\\game\\EchoDemo\\Assets\\Echo\\Characters'

/** Export page: writes the approved assets into a Unity project (PNG + .pixelpipe.json per clip). */
export function ExportPage({ pid }: { pid: string }) {
  const { exportUnity } = useProjectMutations(pid)
  const key = `pp.unityDir.${pid}`
  const [dir, setDir] = useState(() => {
    try { return localStorage.getItem(key) || DEFAULT_UNITY } catch { return DEFAULT_UNITY }
  })
  const doExport = () => {
    try { localStorage.setItem(key, dir) } catch { /* private mode */ }
    exportUnity.mutate(dir)
  }
  return (
    <Page width="narrow">
      <PageTitle>导出到 Unity</PageTitle>
      <Card>
        <CardHeader>
          <CardTitle>Unity 项目</CardTitle>
          <CardDescription>把已采用的资产写成 PNG + .pixelpipe.json，由 com.pixelpipe.importer 自动切片并生成动画</CardDescription>
        </CardHeader>
        <CardContent className={stack('md')}>
          <Field>
            <FieldLabel htmlFor="unity-dir">Unity 项目里的 Assets 目录</FieldLabel>
            <div className={row('sm')}>
              <Input id="unity-dir" value={dir} onChange={e => setDir(e.target.value)} onKeyDown={e => { if (e.key === 'Enter' && dir && !exportUnity.isPending) doExport() }} />
              <Button onClick={doExport} disabled={!dir || exportUnity.isPending}>
                <UploadIcon data-icon="inline-start" />导出
              </Button>
            </div>
            <FieldDescription>每个角色一个子目录，已有的同名片段会被覆盖。路径会记在这台浏览器里。</FieldDescription>
          </Field>
          {exportUnity.data && (
            <ul className={cn(stack('xs'), 'max-h-96 overflow-y-auto text-xs')}>
              {exportUnity.data.written.length === 0 && <li className="text-muted-foreground">还没有已采用的资产。</li>}
              {exportUnity.data.written.map(w => (
                <li key={w} className={cn(row('xs', { align: 'center' }), 'text-pass')}><CheckIcon className="size-3.5" />{w}</li>
              ))}
              {exportUnity.data.skipped.map(s => (
                <li key={s} className={cn(row('xs', { align: 'center' }), 'text-muted-foreground')}><MinusIcon className="size-3.5" />跳过（不是工作台格式）：{s}</li>
              ))}
            </ul>
          )}
        </CardContent>
      </Card>
    </Page>
  )
}
