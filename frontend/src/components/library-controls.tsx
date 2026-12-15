import { ArrowLeftIcon, SearchIcon, XIcon } from 'lucide-react'
import { row } from '@/components/layout'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'

export function LibrarySearch({ label, placeholder, value, onChange, onSearch }: {
  label: string
  placeholder: string
  value: string
  onChange: (value: string) => void
  onSearch?: (value: string) => void
}) {
  return <div className={row('xs', { align: 'center' })}>
    <div className="relative w-64">
      <SearchIcon className="pointer-events-none absolute left-2 top-1/2 size-3.5 -translate-y-1/2 text-muted-foreground" />
      <Input className="h-8 px-7" value={value} aria-label={label} placeholder={placeholder}
        onChange={e => onChange(e.target.value)}
        onKeyDown={e => {
          if (e.nativeEvent.isComposing) return
          if (e.key === 'Enter' && value.trim()) onSearch?.(value)
        }} />
      {value && <Button size="icon-xs" variant="ghost" className="absolute right-1 top-1/2 -translate-y-1/2"
        aria-label={`清空${label}`} onClick={() => onChange('')}><XIcon /></Button>}
    </div>
    {onSearch && <Button size="sm" disabled={!value.trim()} onClick={() => onSearch(value)}>搜索</Button>}
  </div>
}

export function LibraryFilter<T extends string>({ label, options, value, onChange }: {
  label: string
  options: readonly { id: T; label: string }[]
  value: T
  onChange: (id: T) => void
}) {
  return <ToggleGroup variant="outline" size="sm" value={[value]} aria-label={label}
    onValueChange={values => {
      const next = options.find(option => option.id === values[0])
      if (next) onChange(next.id)
    }}>
    {options.map(option => <ToggleGroupItem key={option.id} value={option.id}>{option.label}</ToggleGroupItem>)}
  </ToggleGroup>
}

export function LibraryBack({ onBack, canvas = false }: { onBack: () => void; canvas?: boolean }) {
  return <Button size="sm" variant="ghost" onClick={onBack}>
    <ArrowLeftIcon data-icon="inline-start" />{canvas ? '回到画布' : '回到列表'}
  </Button>
}
