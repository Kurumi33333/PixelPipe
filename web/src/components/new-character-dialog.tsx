import { useNavigate } from '@tanstack/react-router'
import type * as React from 'react'
import { useEffect, useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Field, FieldDescription, FieldGroup, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { Spinner } from '@/components/ui/spinner'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Textarea } from '@/components/ui/textarea'
import { RosterImport } from '@/components/roster-import'
import { cn } from '@/lib/utils'
import { useCreateCharacter, useTemplates } from '@/queries'

/** New character = pick an asset template + name + one-line idea; the template expands
 *  into the character's asset matrix (handbook §21). */
export function NewCharacterDialog({ pid, open, onOpenChange }: { pid: string; open: boolean; onOpenChange: (o: boolean) => void }) {
  const navigate = useNavigate()
  const { data: templates = {} } = useTemplates(pid)
  const create = useCreateCharacter(pid)
  const ids = Object.keys(templates)
  const [template, setTemplate] = useState<string>()
  const [id, setId] = useState('')
  const [name, setName] = useState('')
  const [idea, setIdea] = useState('')

  useEffect(() => { if (open) { setId(''); setName(''); setIdea(''); setTemplate(undefined) } }, [open])
  const tid = template ?? ids[0]
  const validId = /^[a-z0-9_]+$/.test(id)

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    if (!tid || !validId || !name) return
    const c = await create.mutateAsync({ id, name, template: tid, idea })
    onOpenChange(false)
    navigate({ to: '/p/$pid/c/$cid', params: { pid, cid: c.id } })
  }

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>新建角色</DialogTitle>
          <DialogDescription>选一个资产模板，角色建好后会自动展开成一张资产清单，由 Agent 逐格填满，你只负责审核。也可以直接导入一份整体设定集，让 Agent 逐个拆分。</DialogDescription>
        </DialogHeader>
        <Tabs defaultValue="one">
          <TabsList className="w-full">
            <TabsTrigger value="one">单个创建</TabsTrigger>
            <TabsTrigger value="roster">导入整体设定集</TabsTrigger>
          </TabsList>
          <TabsContent value="one" className="flex flex-col gap-4">
        <form id="new-character" onSubmit={submit}>
          <FieldGroup>
            <Field>
              <FieldLabel>资产模板</FieldLabel>
              <div className="grid gap-2 sm:grid-cols-2" role="radiogroup" aria-label="资产模板">
                {ids.map(k => {
                  const t = templates[k]
                  const on = k === tid
                  return (
                    <button key={k} type="button" role="radio" aria-checked={on} onClick={() => setTemplate(k)}
                      className={cn('flex flex-col gap-1 rounded-lg border p-3 text-left transition-colors hover:bg-accent', on && 'border-primary ring-1 ring-primary')}>
                      <span className="flex items-center justify-between text-sm font-medium">
                        {t.label}<span className="text-xs font-normal text-muted-foreground">{t.slots.length} 项资产</span>
                      </span>
                      <span className="text-xs text-muted-foreground">{t.description}</span>
                    </button>
                  )
                })}
              </div>
            </Field>
            <div className="grid grid-cols-2 gap-3">
              <Field data-invalid={id !== '' && !validId ? true : undefined}>
                <FieldLabel htmlFor="nc-id">ID</FieldLabel>
                <Input id="nc-id" value={id} onChange={e => setId(e.target.value)} placeholder="mage" aria-invalid={id !== '' && !validId} />
                <FieldDescription>小写英文、数字、下划线</FieldDescription>
              </Field>
              <Field>
                <FieldLabel htmlFor="nc-name">名称</FieldLabel>
                <Input id="nc-name" value={name} onChange={e => setName(e.target.value)} placeholder="法师" />
              </Field>
            </div>
            <Field>
              <FieldLabel htmlFor="nc-idea">一句话描述（给 Agent 补全设定用）</FieldLabel>
              <Textarea id="nc-idea" value={idea} onChange={e => setIdea(e.target.value)} rows={2}
                placeholder="来自学院的年轻法师，蓝色兜帽长袍，白金色头发，拿着法杖" />
            </Field>
          </FieldGroup>
        </form>
        <DialogFooter>
          <Button type="submit" form="new-character" disabled={!tid || !validId || !name || create.isPending}>
            {create.isPending && <Spinner data-icon="inline-start" />}创建角色
          </Button>
        </DialogFooter>
          </TabsContent>
          <TabsContent value="roster"><RosterImport pid={pid} onDone={() => onOpenChange(false)} /></TabsContent>
        </Tabs>
      </DialogContent>
    </Dialog>
  )
}
