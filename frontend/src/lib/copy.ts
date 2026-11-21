import { notify } from '@/lib/notify'

/** Copies `text` and says so; `what` names it in the toast (已复制{what}). */
export const copyText = (text: string, what: string) => {
  navigator.clipboard.writeText(text).then(
    () => notify.ok(`已复制${what}`),
    () => notify.fail('复制失败', '浏览器拒绝了剪贴板'))
}
