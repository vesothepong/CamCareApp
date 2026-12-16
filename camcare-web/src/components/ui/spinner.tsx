import { LoaderCircle } from 'lucide-react'
import { cn } from '@/lib/utils'

export function Spinner({ className, label }: { className?: string; label?: string }) {
  return (
    <span role={label ? 'status' : undefined} className="inline-flex items-center gap-2">
      <LoaderCircle aria-hidden className={cn('size-5 animate-spin', className)} />
      {label && <span className="text-[15px] text-muted">{label}</span>}
    </span>
  )
}

export function FullPageSpinner({ label }: { label: string }) {
  return (
    <div className="grid min-h-dvh place-items-center bg-page">
      <Spinner className="size-7 text-primary" label={label} />
    </div>
  )
}
