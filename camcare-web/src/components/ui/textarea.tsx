import { useId } from 'react'
import { Label } from './label'
import { cn } from '@/lib/utils'

type Props = React.ComponentProps<'textarea'> & { label: string; hint?: string; error?: string | null; count?: boolean }

/** A labelled multi-line field; with `count` and `maxLength` it shows how many characters are left. */
export function TextareaField({ label, hint, error, count, className, id, maxLength, value, ...props }: Props) {
  const autoId = useId()
  const fieldId = id ?? autoId
  const length = typeof value === 'string' ? value.length : 0
  return (
    <div className={cn('flex flex-col gap-1.5', className)}>
      <Label htmlFor={fieldId}>{label}</Label>
      <textarea
        id={fieldId}
        value={value}
        maxLength={maxLength}
        aria-invalid={error ? true : undefined}
        aria-describedby={[hint && `${fieldId}-hint`, error && `${fieldId}-error`].filter(Boolean).join(' ') || undefined}
        className={cn(
          'min-h-28 w-full resize-y rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3.5 py-3 text-[15px] text-ink placeholder:text-muted/70',
          'focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25 aria-invalid:border-danger',
        )}
        {...props}
      />
      <div className="flex justify-between gap-3">
        {error ? (
          <p id={`${fieldId}-error`} role="alert" className="text-[13px] font-medium text-danger">{error}</p>
        ) : hint ? (
          <p id={`${fieldId}-hint`} className="text-[13px] text-muted">{hint}</p>
        ) : <span />}
        {count && maxLength && <p className="shrink-0 text-[12px] text-muted tabular-nums">{length}/{maxLength}</p>}
      </div>
    </div>
  )
}
