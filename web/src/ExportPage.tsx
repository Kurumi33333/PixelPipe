import { CheckIcon, MinusIcon, UploadIcon } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Field, FieldDescription, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { useProjectMutations } from './queries'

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
    <div className="flex max-w-3xl flex-col gap-6">
      <h1 className="text-xl font-semibold">导出到 Unity</h1>
      <Card>
        <CardHeader>
          <CardTitle>Unity 项目</CardTitle>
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
            <ul className="flex max-h-96 flex-col gap-1 overflow-y-auto text-xs">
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
    </div>
  )
}
