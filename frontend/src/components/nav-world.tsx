// The sidebar's 世界观 entry is a file tree: the documents are its children, a click opens one full-screen (handbook §346).
import { Link, useMatchRoute, useNavigate, useSearch } from '@tanstack/react-router'
import { FileCodeIcon, FileTextIcon, GlobeIcon, PlusIcon, Trash2Icon } from 'lucide-react'
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from '@/components/ui/collapsible'
import {
  SidebarMenuAction, SidebarMenuButton, SidebarMenuChevron, SidebarMenuItem,
  SidebarMenuSub, SidebarMenuSubButton, SidebarMenuSubItem, SidebarMenuSubLabel,
} from '@/components/ui/sidebar'
import { useConfirm } from '@/components/confirm'
import { FilePicker, Press } from '@/components/press'
import { notify } from '@/lib/notify'
import { docKind } from '@/DocPreview'
import { useWorld, useWorldMutations } from '@/queries'
import { useWorldUpload, WORLD_ACCEPT } from '@/worldUpload'

export function NavWorld({ pid }: { pid: string }) {
  const match = useMatchRoute()
  const navigate = useNavigate()
  const ask = useConfirm()
  const onWorld = !!match({ to: '/p/$pid/world', params: { pid } })
  const search = useSearch({ strict: false }) as { doc?: string }
  const { data } = useWorld(pid)
  const { removeDoc } = useWorldMutations(pid)
  const { upload, pending } = useWorldUpload(pid)
  const docs = data?.docs ?? []
  const current = onWorld ? (docs.some(d => d.name === search.doc) ? search.doc : docs[0]?.name) : undefined
  return (
    <Collapsible defaultOpen render={<SidebarMenuItem />}>
      {docs.length > 0 ? (
        <CollapsibleTrigger render={<SidebarMenuButton tooltip="世界观" />}>
          <GlobeIcon /><SidebarMenuSubLabel>世界观</SidebarMenuSubLabel><SidebarMenuChevron />
        </CollapsibleTrigger>
      ) : (
        <SidebarMenuButton tooltip="世界观" isActive={onWorld}
          render={<Link to="/p/$pid/world" params={{ pid }} />}>
          <GlobeIcon /><SidebarMenuSubLabel>世界观</SidebarMenuSubLabel>
        </SidebarMenuButton>
      )}
      <CollapsibleContent>
        <SidebarMenuSub>
          {docs.map(d => {
            const Icon = docKind(d.name) === 'html' ? FileCodeIcon : FileTextIcon
            return (
              <SidebarMenuSubItem key={d.name}>
                <SidebarMenuSubButton isActive={d.name === current} title={`${d.name} · ${d.chars} 字`}
                  render={<Link to="/p/$pid/world" params={{ pid }} search={{ doc: d.name }} />}>
                  <Icon /><SidebarMenuSubLabel>{d.name}</SidebarMenuSubLabel>
                </SidebarMenuSubButton>
                <SidebarMenuAction showOnHover aria-label={`删除 ${d.name}`} title={`删除 ${d.name}`}
                  onClick={async () => {
                    if (!(await ask({ title: `删除 ${d.name}？`, description: '原文件会一起删除。', danger: true }))) return
                    removeDoc.mutate(d.name, { onSuccess: () => { notify.ok('已删除'); if (d.name === current) navigate({ to: '/p/$pid/world', params: { pid }, search: {} }) } })
                  }}>
                  <Trash2Icon />
                </SidebarMenuAction>
              </SidebarMenuSubItem>
            )
          })}
          <SidebarMenuSubItem>
            <FilePicker accept={WORLD_ACCEPT} multiple onFiles={files => { void upload(files) }}>
              {open => (
                <SidebarMenuSubButton render={<Press />} onClick={open} aria-disabled={pending}
                  className="cursor-pointer text-muted-foreground">
                  <PlusIcon /><SidebarMenuSubLabel>上传文档</SidebarMenuSubLabel>
                </SidebarMenuSubButton>
              )}
            </FilePicker>
          </SidebarMenuSubItem>
        </SidebarMenuSub>
      </CollapsibleContent>
    </Collapsible>
  )
}
