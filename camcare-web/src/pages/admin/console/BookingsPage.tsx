import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { CalendarSearch } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { bookingStatuses, consoleApi } from '@/lib/admin'
import { pillFor } from '@/lib/bookings'
import { day, money, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'
import { FilterSelect, Pager, SearchBox, useListFilter } from './ListParts'

/** /admin/bookings: every booking, newest first; search by code, name or phone, filter by status. */
export function AdminBookingsPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const [filter, update] = useListFilter()
  const list = useQuery({ queryKey: ['admin', 'bookings', filter], queryFn: () => consoleApi.bookings(filter), placeholderData: keepPreviousData })

  return (
    <div>
      <PageHeader title={t('nav.bookings')} description={t('console.bookingsDescription')} />
      <div className="mb-4 flex flex-wrap gap-2">
        <SearchBox value={filter.q ?? ''} label={t('console.searchBookings')} onSearch={(q) => update({ q })} />
        <FilterSelect className="basis-56" label={t('console.statusFilter')} value={filter.status ?? ''} onChange={(status) => update({ status })}
          options={[{ value: '', label: t('console.allStatuses') }, ...bookingStatuses.map((s) => ({ value: s, label: t(`status.${s}`) }))]} />
      </div>
      {list.isPending ? (
        <div className="flex flex-col gap-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-18" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.items.length === 0 ? (
        <Card><EmptyState icon={CalendarSearch} title={t('console.noBookings')} body={t('console.noResultsBody')} /></Card>
      ) : (
        <Card className={cn('overflow-hidden transition-opacity', list.isPlaceholderData && 'opacity-60')}>
          <div aria-hidden className="hidden grid-cols-[7rem_minmax(0,1.4fr)_minmax(0,1fr)_9rem_7rem_10rem] gap-4 border-b border-border/60 bg-page/60 px-5 py-2.5 text-[12px] font-semibold uppercase tracking-wide text-muted lg:grid">
            <span>{t('console.code')}</span><span>{t('console.job')}</span><span>{t('console.provider')}</span><span>{t('console.when')}</span><span className="text-right">{t('console.total')}</span><span>{t('console.status')}</span>
          </div>
          <ul className="divide-y divide-border/60">
            {list.data.items.map((b) => (
              <li key={b.id} className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 px-4 py-3.5 sm:px-5 lg:grid-cols-[7rem_minmax(0,1.4fr)_minmax(0,1fr)_9rem_7rem_10rem] lg:items-center">
                <span className="font-mono text-[14px] font-semibold text-ink lg:order-none">{b.code}</span>
                <span className="justify-self-end lg:order-last lg:justify-self-start"><StatusPill kind={pillFor(b.status)}>{t(`status.${b.status}`)}</StatusPill></span>
                <span className="col-span-2 min-w-0 lg:col-span-1">
                  <span className="block truncate text-[15px] font-medium text-ink">{b.serviceTitle}</span>
                  <span className="block truncate text-[13px] text-muted">{t('console.forCustomer', { name: b.customerName })}</span>
                </span>
                <span className="col-span-2 truncate text-[14px] text-ink lg:col-span-1">{b.providerName}</span>
                <span className="text-[13px] text-muted">
                  {b.scheduledStart ? `${day(b.scheduledStart, language)}, ${time(b.scheduledStart, language)}` : t('console.notScheduled')}
                </span>
                <span className="text-right text-[14px] font-medium tabular-nums text-ink">{b.total != null ? money(b.total, b.currency, language) : '—'}</span>
              </li>
            ))}
          </ul>
          <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={(page) => update({ page })} />
        </Card>
      )}
    </div>
  )
}
