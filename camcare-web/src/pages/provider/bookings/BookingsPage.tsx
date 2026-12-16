import { CalendarCheck } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { deadline, isPast, needsProvider, type Booking } from '@/lib/bookings'
import { cn } from '@/lib/utils'
import { BookingCard } from './BookingCard'
import { useNow, useProviderBookings } from './hooks'

type Tab = 'action' | 'waiting' | 'past'

/** Sorts a tab: the most urgent first (a running clock, then the soonest job); past ones newest first. */
function sortFor(tab: Tab) {
  const key = (b: Booking) => deadline(b)?.getTime() ?? (b.scheduledStart ? new Date(b.scheduledStart).getTime() : Number.MAX_SAFE_INTEGER)
  return tab === 'past'
    ? (a: Booking, b: Booking) => new Date(b.statusChangedAt).getTime() - new Date(a.statusChangedAt).getTime()
    : (a: Booking, b: Booking) => key(a) - key(b)
}

export function groupBookings(bookings: Booking[]): Record<Tab, Booking[]> {
  const groups: Record<Tab, Booking[]> = { action: [], waiting: [], past: [] }
  for (const b of bookings) groups[isPast(b) ? 'past' : needsProvider(b) ? 'action' : 'waiting'].push(b)
  for (const tab of Object.keys(groups) as Tab[]) groups[tab].sort(sortFor(tab))
  return groups
}

export function BookingsPage() {
  const { t } = useTranslation()
  const bookings = useProviderBookings()
  const now = useNow()
  const [tab, setTab] = useState<Tab>('action')
  const groups = groupBookings(bookings.data ?? [])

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
            {bookings.data && key !== 'past' && groups[key].length > 0 && (
              <span className={cn('min-w-5 rounded-full px-1.5 text-[12px] font-semibold', key === 'action' ? 'bg-primary text-white' : 'bg-border text-ink')}>
                {groups[key].length}
              </span>
            )}
          </button>
        ))}
      </div>

      <div id="booking-panel" role="tabpanel" aria-labelledby={`tab-${tab}`}>
        {bookings.isPending ? (
          <div className="grid gap-3 lg:grid-cols-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-36 rounded-[var(--radius-card)]" />)}</div>
        ) : bookings.isError ? (
          <Card><ErrorState message={bookings.error.message} onRetry={() => void bookings.refetch()} /></Card>
        ) : groups[tab].length === 0 ? (
          <Card><EmptyState icon={CalendarCheck} title={t(`bookings.empty.${tab}`)} /></Card>
        ) : (
          <ul className="grid gap-3 lg:grid-cols-2">
            {groups[tab].map((booking) => (
              <li key={booking.id}><BookingCard booking={booking} now={now} /></li>
            ))}
          </ul>
        )}
      </div>
    </>
  )
}
