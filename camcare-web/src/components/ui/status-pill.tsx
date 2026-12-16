import { cn } from '@/lib/utils'

export type PillKind = 'active' | 'waiting' | 'progress' | 'done' | 'ended' | 'problem'

const looks: Record<PillKind, string> = {
  active: 'bg-primary text-white',
  waiting: 'bg-warning-tint text-warning',
  progress: 'bg-primary-tint text-primary-dark',
  done: 'bg-success-tint text-success',
  ended: 'bg-neutral-tint text-muted',
  problem: 'bg-danger-tint text-danger',
}

/** The status pill: colour AND marker shape differ per kind, so it reads without colour too (as in the iOS app). */
export function StatusPill({ kind, children, className }: { kind: PillKind; children: React.ReactNode; className?: string }) {
  return (
    <span className={cn('inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold whitespace-nowrap', looks[kind], className)}>
      <Marker kind={kind} />
      {children}
    </span>
  )
}

function Marker({ kind }: { kind: PillKind }) {
  const base = 'inline-block shrink-0 bg-current'
  switch (kind) {
    case 'waiting':
      return <span aria-hidden className="inline-block size-2 shrink-0 rounded-full border-2 border-current" />
    case 'done':
      return <span aria-hidden className={cn(base, 'size-2 rounded-[2px]')} />
    case 'ended':
      return <span aria-hidden className={cn(base, 'h-[3px] w-2')} />
    case 'problem':
      return <span aria-hidden className={cn(base, 'size-[7px] rotate-45')} />
    default:
      return <span aria-hidden className={cn(base, 'size-2 rounded-full')} />
  }
}
