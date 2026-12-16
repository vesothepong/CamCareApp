import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Receipt } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill, type PillKind } from '@/components/ui/status-pill'
import { consoleApi, paymentStatuses, type PaymentStatus } from '@/lib/admin'
import { day, money, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'
import { FilterSelect, Pager, SearchBox, useListFilter } from './ListParts'

const paymentKind: Record<PaymentStatus, PillKind> = { succeeded: 'done', pending: 'waiting', failed: 'problem', refunded: 'ended', partially_refunded: 'ended' }

/** /admin/payments: every payment attempt, newest first, with CamCare's commission on the booking. */
export function AdminPaymentsPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const [filter, update] = useListFilter()
  const list = useQuery({ queryKey: ['admin', 'payments', filter], queryFn: () => consoleApi.payments(filter), placeholderData: keepPreviousData })

  return (
    <div>
      <PageHeader title={t('nav.payments')} description={t('console.paymentsDescription')} />
      <div className="mb-4 flex flex-wrap gap-2">
        <SearchBox value={filter.q ?? ''} label={t('console.searchPayments')} onSearch={(q) => update({ q })} />
        <FilterSelect className="basis-56" label={t('console.statusFilter')} value={filter.status ?? ''} onChange={(status) => update({ status })}
          options={[{ value: '', label: t('console.allPayments') }, ...paymentStatuses.map((s) => ({ value: s, label: t(`console.payment.${s}`) }))]} />
      </div>
      {list.isPending ? (
        <div className="flex flex-col gap-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-18" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.items.length === 0 ? (
        <Card><EmptyState icon={Receipt} title={t('console.noPayments')} body={t('console.noResultsBody')} /></Card>
      ) : (
        <Card className={cn('overflow-hidden transition-opacity', list.isPlaceholderData && 'opacity-60')}>
          <div aria-hidden className="hidden grid-cols-[7rem_minmax(0,1fr)_10rem_7rem_7rem_9rem] gap-4 border-b border-border/60 bg-page/60 px-5 py-2.5 text-[12px] font-semibold uppercase tracking-wide text-muted lg:grid">
            <span>{t('console.code')}</span><span>{t('console.parties')}</span><span>{t('console.paidAt')}</span><span className="text-right">{t('console.amount')}</span><span className="text-right">{t('console.commission')}</span><span>{t('console.status')}</span>
          </div>
          <ul className="divide-y divide-border/60">
            {list.data.items.map((p) => (
              <li key={p.id} className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 px-4 py-3.5 sm:px-5 lg:grid-cols-[7rem_minmax(0,1fr)_10rem_7rem_7rem_9rem] lg:items-center">
                <span className="font-mono text-[14px] font-semibold text-ink">{p.bookingCode}</span>
                <span className="justify-self-end lg:order-last lg:justify-self-start"><StatusPill kind={paymentKind[p.status]}>{t(`console.payment.${p.status}`)}</StatusPill></span>
                <span className="col-span-2 min-w-0 lg:col-span-1">
                  <span className="block truncate text-[14px] text-ink">{p.customerName} → {p.providerName}</span>
                  <span className="block truncate text-[12px] text-muted">{p.method.toUpperCase()}{p.gatewayRef && ` · ${p.gatewayRef}`}</span>
                </span>
                <span className="text-[13px] text-muted">
                  {p.paidAt ? `${day(p.paidAt, language)}, ${time(p.paidAt, language)}` : t('console.startedAt', { when: `${day(p.createdAt, language)}, ${time(p.createdAt, language)}` })}
                </span>
                <span className="text-right text-[15px] font-semibold tabular-nums text-ink">{money(p.amount, p.currency, language)}</span>
                <span className="col-span-2 text-right text-[13px] tabular-nums text-muted lg:col-span-1 lg:text-[14px]">
                  <span className="lg:sr-only">{t('console.commission')}: </span>{p.commission != null ? money(p.commission, p.currency, language) : '—'}
                </span>
              </li>
            ))}
          </ul>
          <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={(page) => update({ page })} />
        </Card>
      )}
    </div>
  )
}
