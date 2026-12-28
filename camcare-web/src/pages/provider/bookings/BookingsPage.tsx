import { CalendarCheck } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { deadline, needsProvider, type Booking } from '@/lib/bookings'
import { cn } from '@/lib/utils'
import { BookingCard } from './BookingCard'
import { useNow, usePastBookings, useProviderBookings } from './hooks'

type Tab = 'action' | 'waiting' | 'past'

/** Splits what is going on by whose move it is, the most urgent first: a running clock, then the soonest job. */
export function groupBookings(bookings: Booking[]): Record<'action' | 'waiting', Booking[]> {
  const key = (b: Booking) => deadline(b)?.getTime() ?? (b.scheduledStart ? new Date(b.scheduledStart).getTime() : Number.MAX_SAFE_INTEGER)
  const sorted = [...bookings].sort((a, b) => key(a) - key(b))
  return { action: sorted.filter(needsProvider), waiting: sorted.filter((b) => !needsProvider(b)) }
}

export function BookingsPage() {
  const { t } = useTranslation()
  const open = useProviderBookings()
  const now = useNow()
  const [tab, setTab] = useState<Tab>('action')
  const past = usePastBookings(tab === 'past')
  const groups = groupBookings(open.data ?? [])
  const query = tab === 'past' ? past : open
  const shown = tab === 'past' ? (past.data?.pages.flatMap((page) => page.items) ?? []) : groups[tab]

  return (
    <>
      <PageHeader title={t('bookings.title')} />
      <div role="tablist" aria-label={t('bookings.title')} className="mb-5 flex gap-1 overflow-x-auto rounded-[var(--radius-control)] bg-neutral-tint p-1">
        {(['action', 'waiting', 'past'] as Tab[]).map((key) => (
          <button
            key={key}
            role="tab"
            type="button"
            id={`tab-${key}`}
            aria-selected={tab === key}
            aria-controls="booking-panel"
            onClick={() => setTab(key)}
            className={cn('flex min-h-10 flex-1 items-center justify-center gap-2 whitespace-nowrap rounded-[10px] px-3 text-[14px] font-medium transition-colors',
              tab === key ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink')}
          >
            {t(`bookings.tabs.${key}`)}
            {open.data && key !== 'past' && groups[key].length > 0 && (
              <span className={cn('min-w-5 rounded-full px-1.5 text-[12px] font-semibold', key === 'action' ? 'bg-primary text-white' : 'bg-border text-ink')}>
                {groups[key].length}
              </span>
            )}
          </button>
        ))}
      </div>

      <div id="booking-panel" role="tabpanel" aria-labelledby={`tab-${tab}`}>
        {query.isPending ? (
          <div className="grid gap-3 lg:grid-cols-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-36 rounded-[var(--radius-card)]" />)}</div>
        ) : query.isError && shown.length === 0 ? (
          <Card><ErrorState message={query.error.message} onRetry={() => void query.refetch()} /></Card>
        ) : shown.length === 0 ? (
          <Card><EmptyState icon={CalendarCheck} title={t(`bookings.empty.${tab}`)} /></Card>
        ) : (
          <>
            <ul className="grid gap-3 lg:grid-cols-2">
              {shown.map((booking) => (
                <li key={booking.id}><BookingCard booking={booking} now={now} /></li>
              ))}
            </ul>
            {tab === 'past' && past.hasNextPage && (
              <div className="mt-5 flex justify-center">
                <Button variant="secondary" disabled={past.isFetchingNextPage} onClick={() => void past.fetchNextPage()}>
                  {past.isFetchingNextPage ? <Spinner /> : t('bookings.showMore')}
                </Button>
              </div>
            )}
          </>
        )}
      </div>
    </>
  )
}
