import { AlertCircle, type LucideIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Button } from './button'
import { cn } from '@/lib/utils'

export function Skeleton({ className }: { className?: string }) {
  return <div aria-hidden className={cn('animate-pulse rounded-[var(--radius-field)] bg-neutral-tint', className)} />
}

/** What a page shows when loading failed: the reason (kept on screen) and a way to try again. */
export function ErrorState({ message, onRetry }: { message: string; onRetry?: () => void }) {
  const { t } = useTranslation()
  return (
    <div role="alert" className="flex flex-col items-center gap-3 px-6 py-12 text-center">
      <AlertCircle aria-hidden className="size-9 text-muted" />
      <p className="max-w-sm text-[15px] text-ink">{message}</p>
      {onRetry && (
        <Button variant="secondary" onClick={onRetry}>
          {t('common.tryAgain')}
        </Button>
      )}
    </div>
  )
}

export function EmptyState({ icon: Icon, title, body, children }: { icon: LucideIcon; title: string; body?: string; children?: React.ReactNode }) {
  return (
    <div className="flex flex-col items-center gap-2 px-6 py-14 text-center">
      <span className="mb-1 grid size-14 place-items-center rounded-full bg-primary-tint text-primary">
        <Icon aria-hidden className="size-7" />
      </span>
      <h2 className="text-base font-semibold text-ink">{title}</h2>
      {body && <p className="max-w-sm text-[15px] text-muted">{body}</p>}
      {children}
    </div>
  )
}
