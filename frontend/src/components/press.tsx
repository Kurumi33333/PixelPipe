// A clickable area that is not a button-looking button: a picture, a card, a list row. The one place a raw <button> is allowed
// (lint bans it elsewhere) so focus ring, cursor and disabled state are the same everywhere.
import { useRef, type ReactNode } from 'react'
import { cn } from '@/lib/utils'

export function Press({ className, type = 'button', ...rest }: React.ComponentProps<'button'>) {
  return (
    <button type={type} {...rest}
      className={cn('cursor-pointer rounded-md text-left outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-50', className)} />
  )
}

/** A hidden file input behind any control (the browser's own file field cannot be styled): `{open => <Button onClick={open}>…}`. */
export function FilePicker({ accept, multiple, onFiles, children }: {
  accept?: string; multiple?: boolean; onFiles: (files: File[]) => void; children: (open: () => void) => ReactNode
}) {
  const ref = useRef<HTMLInputElement>(null)
  return (
    <>
      <input ref={ref} type="file" hidden accept={accept} multiple={multiple}
        onChange={e => { const fs = [...(e.target.files ?? [])]; e.target.value = ''; if (fs.length) onFiles(fs) }} />
      {children(() => ref.current?.click())}
    </>
  )
}
