import type { ComponentProps } from 'react'
import { cn } from '@/lib/utils'

export function Input({ className, 'aria-invalid': invalid, ...props }: ComponentProps<'input'>) {
  return (
    <input
      aria-invalid={invalid}
      className={cn(
        'min-h-12 w-full rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3.5 text-[15px] text-ink placeholder:text-muted/70',
        'focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25',
        'aria-invalid:border-danger disabled:bg-neutral-tint',
        className,
      )}
      {...props}
    />
  )
}
