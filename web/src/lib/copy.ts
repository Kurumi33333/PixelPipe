import { toast } from '@/components/ui/toast'

/** Copies `text` and says so; `what` names it in the toast (已复制{what}). */
export const copyText = (text: string, what: string) => {
  navigator.clipboard.writeText(text).then(
    () => toast.add({ title: `已复制${what}`, type: 'success' }),
    () => toast.add({ title: '复制失败', description: '浏览器拒绝了剪贴板', type: 'error' }))
}
