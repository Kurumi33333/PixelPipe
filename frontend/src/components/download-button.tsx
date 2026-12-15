import type { ReactNode } from 'react'
import { Button } from '@/components/ui/button'

export function DownloadButton({ href, disabled, size, variant, children }: {
  href: string
  disabled?: boolean
  size?: 'sm'
  variant?: 'outline'
  children: ReactNode
}) {
  if (disabled) return <Button disabled variant={variant} size={size}>{children}</Button>
  return <Button render={<a href={href} download />} nativeButton={false} variant={variant} size={size}>{children}</Button>
}
