import { Check } from 'lucide-react'
import { cn } from '@/lib/utils'

type ChoiceProps = {
  type: 'radio' | 'checkbox'
  name: string
  checked: boolean
  onChange: (checked: boolean) => void
  title: React.ReactNode
  description?: string
  icon?: React.ReactNode
  disabled?: boolean
}

/**
 * A large tappable card around a real radio button or checkbox, so it works with the keyboard and screen readers,
 * and the selected state shows with a border, a tint AND a tick (not colour alone).
 */
export function ChoiceCard({ type, name, checked, onChange, title, description, icon, disabled }: ChoiceProps) {
  return (
    <label
      className={cn(
        'relative flex min-h-14 cursor-pointer items-start gap-3 rounded-[var(--radius-control)] border-[1.5px] bg-surface p-3.5 transition-colors duration-150',
        'has-[:focus-visible]:ring-3 has-[:focus-visible]:ring-primary/25',
        checked ? 'border-primary bg-primary-tint/60' : 'border-border hover:border-primary/50',
        disabled && 'cursor-not-allowed opacity-60',
      )}
    >
      <input type={type} name={name} checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} className="sr-only" />
      {icon && <span aria-hidden className={cn('mt-0.5 shrink-0', checked ? 'text-primary' : 'text-muted')}>{icon}</span>}
      <span className="flex min-w-0 flex-1 flex-col">
        <span className="text-[15px] font-medium text-ink">{title}</span>
        {description && <span className="text-[13px] text-muted">{description}</span>}
      </span>
      <span
        aria-hidden
        className={cn(
          'grid size-5 shrink-0 place-items-center border-[1.5px]',
          type === 'radio' ? 'rounded-full' : 'rounded-md',
          checked ? 'border-primary bg-primary text-white' : 'border-border bg-surface',
        )}
      >
        {checked && <Check className="size-3.5" strokeWidth={3} />}
      </span>
    </label>
  )
}
