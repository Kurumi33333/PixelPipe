// The one way to tell the user how an action went (UI rules, handbook §343): success is a green toast, failure a red toast with
// the reason, a caution an amber one, nothing is ever silent. Pages call `notify`, never `toast.add` or `window.alert`.
import { toast } from '@/components/ui/toast'

const reason = (e: unknown) => (e instanceof Error ? e.message : e == null ? undefined : String(e))
type Extra = { actionProps?: { children: string; onClick: () => void } }

export const notify = {
  ok: (title: string, description?: string, extra?: Extra) => toast.add({ title, description, type: 'success', ...extra }),
  info: (title: string, description?: string, extra?: Extra) => toast.add({ title, description, type: 'info', ...extra }),
  warn: (title: string, description?: string, extra?: Extra) => toast.add({ title, description, type: 'warning', ...extra }),
  fail: (title: string, error?: unknown) => toast.add({ title, description: reason(error), type: 'error' }),
}
