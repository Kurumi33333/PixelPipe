import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Field, FieldDescription, FieldGroup, FieldLabel } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { useCreateProject } from '@/queries'

export function NewProjectDialog({ open, onOpenChange, onCreated }: {
  open: boolean; onOpenChange: (o: boolean) => void; onCreated: (id: string) => void
}) {
  const create = useCreateProject()
  const [id, setId] = useState('')
  const [name, setName] = useState('')
  const valid = /^[a-z0-9_-]+$/.test(id)
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>新建项目</DialogTitle>
          <DialogDescription>每个项目有自己的美术规格、角色和资产，互相隔离。</DialogDescription>
        </DialogHeader>
        <form id="new-project" onSubmit={async e => {
          e.preventDefault()
          if (!valid) return
          await create.mutateAsync({ id, name: name || id })
          onCreated(id)
        }}>
          <FieldGroup>
            <Field data-invalid={id !== '' && !valid ? true : undefined}>
              <FieldLabel htmlFor="np-id">项目 ID</FieldLabel>
              <Input id="np-id" value={id} onChange={e => setId(e.target.value)} aria-invalid={id !== '' && !valid} placeholder="my_game" />
              <FieldDescription>小写英文、数字、下划线或连字符，用作目录名 projects/&lt;id&gt;/</FieldDescription>
            </Field>
            <Field>
              <FieldLabel htmlFor="np-name">名称</FieldLabel>
              <Input id="np-name" value={name} onChange={e => setName(e.target.value)} placeholder="我的游戏" />
            </Field>
          </FieldGroup>
        </form>
        <DialogFooter>
          <Button type="submit" form="new-project" disabled={!valid || create.isPending}>创建</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
