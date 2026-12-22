import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query'
import { ChevronLeft, ChevronRight, Clock, Download, ReceiptText, ShieldAlert, Wallet } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Spinner } from '@/components/ui/spinner'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { downloadCsv } from '@/lib/account'
import { earningsApi, mainCurrency, monthKey, monthLabel, shiftMonth, stateKind, type Earnings, type EarningsBalance, type EarningsItem } from '@/lib/earnings'
import { money, shortDay, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'
import { PayoutsSection } from './Payouts'

/**
 * /provider/earnings?month=2026-12: what the provider earned, what is still on hold, and every paid job of a month,
 * with CamCare's fee shown per job. Months follow Cambodia time.
 */
export function EarningsPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const [params, setParams] = useSearchParams()
  const current = monthKey()
  const asked = params.get('month')
  const month = asked && /^\d{4}-\d{2}$/.test(asked) && asked <= current ? asked : current
  const earnings = useQuery({
    queryKey: ['earnings', month, language],
    queryFn: () => earningsApi.get(month, language),
    placeholderData: keepPreviousData,
  })
  const choose = (next: string) => setParams(next === current ? {} : { month: next }, { replace: true })

  return (
    <div>
      <PageHeader title={t('earnings.title')} description={t('earnings.description')} />
      {earnings.isPending ? (
        <div className="flex flex-col gap-4">
          <div className="grid gap-3 sm:grid-cols-2">{[0, 1].map((i) => <Skeleton key={i} className="h-32" />)}</div>
          <Skeleton className="h-64" />
        </div>
      ) : earnings.isError ? (
        <Card><ErrorState message={earnings.error.message} onRetry={() => void earnings.refetch()} /></Card>
      ) : (
        <div className="flex flex-col gap-5">
          <PayoutsSection language={language} />
          <Balances balances={earnings.data.balances} language={language} />
          <Card className="p-4 sm:p-6">
            <MonthSwitcher month={month} current={current} language={language} onChoose={choose} />
            <MonthChart earnings={earnings.data} selected={month} language={language} onChoose={choose} />
            <MonthSummary earnings={earnings.data} language={language} />
            {earnings.data.month === month && earnings.data.items.length > 0 && <Statement key={month} month={month} language={language} />}
          </Card>
          <Jobs items={earnings.data.items} language={language} busy={earnings.isFetching && earnings.data.month !== month} />
          <HowItWorks />
        </div>
      )}
    </div>
  )
}

function Balances({ balances, language }: { balances: EarningsBalance[]; language: Language }) {
  const { t } = useTranslation()
  const list = balances.length > 0 ? balances : [{ currency: 'USD', earned: 0, onHold: 0, underReview: 0 }]
  const amounts = (pick: (b: EarningsBalance) => number) => list.filter((b, i) => pick(b) > 0 || i === 0 || list.length === 1).map((b) => money(pick(b), b.currency, language))
  const review = list.some((b) => b.underReview > 0)
  const cards = [
    { key: 'earned', icon: Wallet, tone: 'bg-success-tint text-success', values: amounts((b) => b.earned) },
    { key: 'onHold', icon: Clock, tone: 'bg-warning-tint text-warning', values: amounts((b) => b.onHold) },
    ...(review ? [{ key: 'underReview', icon: ShieldAlert, tone: 'bg-danger-tint text-danger', values: amounts((b) => b.underReview) }] : []),
  ]
  return (
    <section aria-label={t('earnings.balances')} className={cn('grid gap-3', review ? 'sm:grid-cols-3' : 'sm:grid-cols-2')}>
      {cards.map((c) => (
        <Card key={c.key} className="flex gap-3.5 p-4 sm:p-5">
          <span aria-hidden className={cn('grid size-11 shrink-0 place-items-center rounded-full', c.tone)}><c.icon className="size-5" /></span>
          <div className="min-w-0">
            <h2 className="text-[14px] font-medium text-muted">{t(`earnings.${c.key}`)}</h2>
            {c.values.map((v) => <p key={v} className="text-[24px] font-semibold leading-tight text-ink tabular-nums">{v}</p>)}
            <p className="mt-1 text-[13px] text-muted">{t(`earnings.${c.key}Help`)}</p>
          </div>
        </Card>
      ))}
    </section>
  )
}

function MonthSwitcher({ month, current, language, onChoose }: { month: string; current: string; language: Language; onChoose: (m: string) => void }) {
  const { t } = useTranslation()
  return (
    <div className="flex items-center justify-between gap-2">
      <Button variant="ghost" size="icon" aria-label={t('earnings.previous')} onClick={() => onChoose(shiftMonth(month, -1))}><ChevronLeft /></Button>
      <h2 className="text-[17px] font-semibold text-ink" aria-live="polite">{monthLabel(month, language)}</h2>
      <Button variant="ghost" size="icon" className="disabled:bg-transparent disabled:opacity-35" aria-label={t('earnings.next')} disabled={month >= current} onClick={() => onChoose(shiftMonth(month, 1))}><ChevronRight /></Button>
    </div>
  )
}

/** Six columns, one per month, with the amount written on each: a button that opens that month. */
function MonthChart({ earnings, selected, language, onChoose }: { earnings: Earnings; selected: string; language: Language; onChoose: (m: string) => void }) {
  const { t } = useTranslation()
  const currency = mainCurrency(earnings)
  const months = earnings.months.filter((m) => m.currency === currency)
  const top = Math.max(...months.map((m) => m.earnings), 0)
  return (
    <ol aria-label={t('earnings.chart', { currency })} className="mt-4 grid grid-cols-6 items-end gap-1.5 sm:gap-3">
      {months.map((m) => {
        const active = m.month === selected
        const height = top > 0 ? Math.max(4, Math.round((m.earnings / top) * 100)) : 4
        return (
          <li key={m.month}>
            {/* The button's name is its own visible text plus hidden detail, so voice control ("click Dec") works too. */}
            <button type="button" onClick={() => onChoose(m.month)} aria-pressed={active}
              className="group flex w-full flex-col items-center gap-1.5 rounded-[var(--radius-field)] px-0.5 pb-1 pt-2 focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/30">
              <span className="sr-only">{monthLabel(m.month, language)}: </span>
              <span className={cn('text-[11px] tabular-nums sm:text-[12px]', active ? 'font-semibold text-ink' : 'text-muted')}>
                {compact(m.earnings, currency, language)}
              </span>
              <span aria-hidden className="flex h-32 w-full items-end justify-center">
                <span style={{ height: `${height}%` }}
                  className={cn('w-full max-w-12 rounded-t-[8px] transition-colors duration-150', active ? 'bg-primary' : 'bg-primary-tint group-hover:bg-primary/40')} />
              </span>
              <span className={cn('text-[12px] sm:text-[13px]', active ? 'font-semibold text-primary-dark underline underline-offset-4' : 'text-muted')}>
                {monthLabel(m.month, language, true)}
              </span>
              <span className="sr-only">, {money(m.earnings, currency, language)}, {t('earnings.jobs', { count: m.jobs })}</span>
            </button>
          </li>
        )
      })}
    </ol>
  )
}

/** "$1.2k" style for the column labels, so six of them fit on a phone. */
function compact(amount: number, currency: string, language: Language) {
  if (amount < 1000) return money(Math.round(amount), currency, language).replace(/\.00$/, '')
  const short = new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 }).format(amount)
  return currency === 'KHR' ? `${short} ៛` : currency === 'USD' ? `$${short}` : `${short} ${currency}`
}

function MonthSummary({ earnings, language }: { earnings: Earnings; language: Language }) {
  const { t } = useTranslation()
  const rows = earnings.months.filter((m) => m.month === earnings.month && (m.jobs > 0 || m.currency === mainCurrency(earnings)))
  return (
    <dl className="mt-4 grid grid-cols-3 gap-2 border-t border-border/70 pt-4 text-center">
      <div>
        <dt className="text-[13px] text-muted">{t('earnings.monthJobs')}</dt>
        <dd className="text-[18px] font-semibold text-ink tabular-nums">{rows.reduce((n, m) => n + m.jobs, 0)}</dd>
      </div>
      <div>
        <dt className="text-[13px] text-muted">{t('earnings.monthEarnings')}</dt>
        {rows.map((m) => <dd key={m.currency} className="text-[18px] font-semibold text-ink tabular-nums">{money(m.earnings, m.currency, language)}</dd>)}
      </div>
      <div>
        <dt className="text-[13px] text-muted">{t('earnings.monthFee')}</dt>
        {rows.map((m) => <dd key={m.currency} className="text-[18px] font-semibold text-muted tabular-nums">{money(m.commission, m.currency, language)}</dd>)}
      </div>
    </dl>
  )
}

/** The month's paid jobs as a CSV, for the provider's own books. */
function Statement({ month, language }: { month: string; language: Language }) {
  const { t } = useTranslation()
  const run = useMutation({ mutationFn: () => downloadCsv('provider/earnings/statement.csv', { month, lang: language }, `camcare-earnings-${month}.csv`) })
  return (
    <div className="mt-4 flex flex-wrap items-center gap-3 border-t border-border/70 pt-4">
      <Button variant="secondary" size="sm" className="min-h-11" disabled={run.isPending} onClick={() => run.mutate()}>
        {run.isPending ? <Spinner /> : <Download aria-hidden />}{t('earnings.statement')}
      </Button>
      <p role="status" className="text-[13px] text-muted">{run.isSuccess ? t('exports.saved', { name: run.data }) : t('earnings.statementHelp')}</p>
      {run.isError && <p role="alert" className="text-[13px] font-medium text-danger">{run.error.message}</p>}
    </div>
  )
}

function Jobs({ items, language, busy }: { items: EarningsItem[]; language: Language; busy: boolean }) {
  const { t } = useTranslation()
  return (
    <section aria-label={t('earnings.jobsTitle')} aria-busy={busy}>
      <h2 className="mb-3 text-[17px] font-semibold text-ink">{t('earnings.jobsTitle')}</h2>
      {items.length === 0 ? (
        <Card><EmptyState icon={ReceiptText} title={t('earnings.empty')} body={t('earnings.emptyBody')} /></Card>
      ) : (
        <Card className={cn('transition-opacity', busy && 'opacity-60')}>
          <ul className="divide-y divide-border/60">
            {items.map((item) => (
              <li key={item.bookingId}>
                <Link to={`/provider/bookings/${item.bookingId}`} className="flex flex-wrap items-start justify-between gap-x-4 gap-y-2 px-4 py-3.5 hover:bg-page sm:px-5">
                  <div className="min-w-0 flex-1">
                    <p className="truncate text-[15px] font-semibold text-ink">{item.serviceTitle}</p>
                    <p className="truncate text-[13px] text-muted">{item.customerName} · {item.bookingCode} · {t('earnings.paidOn', { day: shortDay(item.paidAt, language) })}</p>
                    <StatusPill kind={stateKind[item.state]} className="mt-2">{t(`earnings.states.${item.state}`)}</StatusPill>
                  </div>
                  <div className="text-right">
                    <p className={cn('text-[17px] font-semibold tabular-nums', item.state === 'refunded' ? 'text-muted line-through' : 'text-ink')}>
                      {money(item.earnings, item.currency, language)}
                    </p>
                    <p className="text-[13px] text-muted tabular-nums">{t('earnings.ofTotal', { total: money(item.total, item.currency, language) })}</p>
                    <p className="text-[13px] text-muted tabular-nums">{t('earnings.fee', { fee: money(item.commission, item.currency, language) })}</p>
                  </div>
                </Link>
              </li>
            ))}
          </ul>
        </Card>
      )}
    </section>
  )
}

function HowItWorks() {
  const { t } = useTranslation()
  return (
    <Card className="bg-primary-tint/40 p-4 sm:p-5">
      <h2 className="text-[15px] font-semibold text-ink">{t('earnings.howTitle')}</h2>
      <ol className="mt-2 flex list-decimal flex-col gap-1 pl-5 text-[14px] text-ink">
        <li>{t('earnings.how1')}</li>
        <li>{t('earnings.how2')}</li>
        <li>{t('earnings.how3')}</li>
        <li>{t('earnings.how4')}</li>
      </ol>
    </Card>
  )
}
