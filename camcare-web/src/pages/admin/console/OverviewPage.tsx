import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, BadgeCheck, CheckCircle2, Clock, CreditCard, Flag, Hourglass, Landmark, ShieldAlert, ShieldCheck, Store, Undo2, UserPlus, Users } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { consoleApi, type AdminOverview } from '@/lib/admin'
import type { BookingStatus } from '@/lib/bookings'
import { dateText, money, time, type DateParts, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'

const inMotion: BookingStatus[] = ['requested', 'accepted', 'inspection_scheduled', 'quoted', 'payment_pending', 'paid', 'in_progress', 'awaiting_confirmation']

/** /admin: what needs attention first, then money, the last 14 days, bookings in motion and people. */
export function AdminOverviewPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const overview = useQuery({ queryKey: ['admin', 'overview'], queryFn: consoleApi.overview, refetchInterval: 60_000 })

  return (
    <div>
      <PageHeader title={t('nav.overview')}
        description={overview.data ? t('console.updated', { time: time(overview.data.generatedAt, language) }) : t('console.overviewDescription')} />
      {overview.isPending ? (
        <div className="flex flex-col gap-4">
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-6">{[0, 1, 2, 3, 4, 5].map((i) => <Skeleton key={i} className="h-28" />)}</div>
          <Skeleton className="h-72" />
        </div>
      ) : overview.isError ? (
        <Card><ErrorState message={overview.error.message} onRetry={() => void overview.refetch()} /></Card>
      ) : (
        <div className="flex flex-col gap-6">
          <Attention data={overview.data} />
          <Money data={overview.data} language={language} />
          <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1.6fr)_minmax(0,1fr)]">
            <DaysChart data={overview.data} language={language} />
            <InMotion data={overview.data} />
          </div>
          <People data={overview.data} />
        </div>
      )}
    </div>
  )
}

function Attention({ data }: { data: AdminOverview }) {
  const { t } = useTranslation()
  const a = data.attention
  const items = [
    { key: 'applications', count: a.pendingApplications, to: '/admin/applications', icon: BadgeCheck },
    { key: 'late', count: a.lateRequests, to: '/admin/bookings?status=requested', icon: Clock },
    { key: 'disputes', count: a.disputes, to: '/admin/money', icon: ShieldAlert },
    { key: 'refunds', count: a.refundsToSend ?? 0, to: '/admin/money', icon: Undo2 },
    { key: 'confirm', count: a.awaitingConfirmation, to: '/admin/bookings?status=awaiting_confirmation', icon: Hourglass },
    { key: 'unpaid', count: a.paymentPending, to: '/admin/bookings?status=payment_pending', icon: CreditCard },
    { key: 'reports', count: a.openReports, to: '/admin/reports', icon: Flag },
    { key: 'checks', count: a.providerChecks ?? 0, to: '/admin/checks', icon: ShieldCheck },
    { key: 'payouts', count: a.payoutsDue, to: '/admin/money', icon: Landmark },
  ]
  return (
    <section aria-labelledby="attention-title">
      <h2 id="attention-title" className="mb-3 text-[17px] font-semibold text-ink">{t('console.attention')}</h2>
      <ul className="grid grid-cols-2 gap-3 sm:grid-cols-3 2xl:grid-cols-9">
        {items.map((i) => {
          const urgent = i.count > 0 && (i.key === 'late' || i.key === 'disputes' || i.key === 'refunds' || i.key === 'reports')
          const busy = i.count > 0
          return (
            <li key={i.key}>
              <Link to={i.to} className={cn('flex h-full flex-col gap-2 rounded-[var(--radius-card)] border p-3.5 transition-colors hover:border-primary sm:p-4',
                urgent ? 'border-danger/40 bg-danger-tint/50' : busy ? 'border-warning/40 bg-warning-tint/50' : 'border-border/70 bg-surface')}>
                <span className="flex items-center justify-between">
                  <i.icon aria-hidden className={cn('size-5', urgent ? 'text-danger' : busy ? 'text-warning' : 'text-muted')} />
                  {!busy && <CheckCircle2 aria-hidden className="size-4 text-success" />}
                </span>
                <span className="text-[28px] font-semibold leading-none tabular-nums text-ink">{i.count}</span>
                <span className="text-[13px] leading-snug text-ink sm:text-[14px]">{t(`console.attentionItems.${i.key}`)}</span>
              </Link>
            </li>
          )
        })}
      </ul>
    </section>
  )
}

function Money({ data, language }: { data: AdminOverview; language: Language }) {
  const { t } = useTranslation()
  const main = data.money.find((m) => m.currency === 'USD') ?? data.money[0]
  const others = data.money.filter((m) => m !== main)
  if (!main) return null
  const tiles = [
    { key: 'today', value: main.paidToday },
    { key: 'week', value: main.paid7Days },
    { key: 'month', value: main.paid30Days },
    { key: 'commission', value: main.commission30Days },
  ]
  return (
    <section aria-labelledby="money-title">
      <h2 id="money-title" className="mb-3 text-[17px] font-semibold text-ink">{t('console.money')}</h2>
      <dl className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        {tiles.map((tile) => (
          <Card key={tile.key} className="p-4 sm:p-5">
            <dt className="text-[14px] text-muted">{t(`console.moneyTiles.${tile.key}`)}</dt>
            <dd className={cn('mt-1 text-[22px] font-semibold tabular-nums sm:text-[26px]', tile.key === 'commission' ? 'text-primary-dark' : 'text-ink')}>
              {money(tile.value, main.currency, language)}
            </dd>
            {tile.key === 'month' && <dd className="text-[13px] text-muted">{t('console.payments30', { count: main.payments30Days })}</dd>}
          </Card>
        ))}
      </dl>
      {others.map((m) => (
        <p key={m.currency} className="mt-2 text-[14px] text-muted">
          {t('console.otherCurrency', { today: money(m.paidToday, m.currency, language), month: money(m.paid30Days, m.currency, language), commission: money(m.commission30Days, m.currency, language) })}
        </p>
      ))}
    </section>
  )
}

/** Fourteen columns of money paid per day; the amount is in each column's name for screen readers and shown above it on wider screens. */
function DaysChart({ data, language }: { data: AdminOverview; language: Language }) {
  const { t } = useTranslation()
  const currency = data.money.find((m) => m.currency === 'USD')?.currency ?? data.money[0]?.currency ?? 'USD'
  const days = data.days.filter((d) => d.currency === currency)
  const top = Math.max(...days.map((d) => d.paid), 0)
  const label = (iso: string, opts: DateParts) =>
    dateText(`${iso}T12:00:00Z`, language, opts, 'UTC')
  return (
    <Card className="p-4 sm:p-6">
      <h2 className="text-[17px] font-semibold text-ink">{t('console.daysTitle')}</h2>
      <p className="text-[14px] text-muted">{t('console.daysHelp', { currency })}</p>
      <ol aria-label={t('console.daysTitle')} className="mt-4 grid grid-cols-14 items-end gap-1 sm:gap-1.5">
        {days.map((d, i) => {
          const today = i === days.length - 1
          const height = top > 0 ? Math.max(3, Math.round((d.paid / top) * 100)) : 3
          return (
            <li key={d.day} aria-label={`${label(d.day, { weekday: 'long', day: 'numeric', month: 'long' })}: ${money(d.paid, currency, language)}, ${t('console.newBookings', { count: d.bookings })}`}
              className="flex flex-col items-center gap-1">
              <span aria-hidden className="hidden text-[10px] tabular-nums text-muted sm:block">{d.paid > 0 ? Math.round(d.paid) : ''}</span>
              <span aria-hidden className="flex h-36 w-full items-end">
                <span style={{ height: `${height}%` }} className={cn('w-full rounded-t-[5px]', today ? 'bg-primary' : d.paid > 0 ? 'bg-primary/45' : 'bg-neutral-tint')} />
              </span>
              <span aria-hidden className={cn('text-[11px] tabular-nums', today ? 'font-semibold text-primary-dark' : 'text-muted', i % 2 === 1 && !today && 'invisible sm:visible')}>
                {label(d.day, { day: 'numeric' })}
              </span>
            </li>
          )
        })}
      </ol>
    </Card>
  )
}

function InMotion({ data }: { data: AdminOverview }) {
  const { t } = useTranslation()
  // New bookings never have a visit booked, so that row only shows while an old booking still has one.
  const counts = inMotion.map((s) => ({ status: s, count: data.bookingsByStatus[s] ?? 0 }))
    .filter((c) => c.status !== 'inspection_scheduled' || c.count > 0)
  const top = Math.max(...counts.map((c) => c.count), 1)
  return (
    <Card className="p-4 sm:p-6">
      <h2 className="text-[17px] font-semibold text-ink">{t('console.inMotion')}</h2>
      <p className="text-[14px] text-muted">{t('console.inMotionHelp', { active: data.activeBookings, today: data.bookingsToday })}</p>
      <ul className="mt-3 flex flex-col">
        {counts.map((c) => (
          <li key={c.status}>
            <Link to={`/admin/bookings?status=${c.status}`} className="grid min-h-11 grid-cols-[minmax(0,11.5rem)_1fr_2.5rem] items-center gap-3 rounded-[var(--radius-field)] px-1 hover:bg-page">
              <span className="truncate text-[14px] text-ink">{t(`status.${c.status}`)}</span>
              <span aria-hidden className="h-2 rounded-full bg-neutral-tint">
                <span style={{ width: `${(c.count / top) * 100}%` }} className="block h-2 rounded-full bg-primary/70" />
              </span>
              <span className="text-right text-[14px] font-semibold tabular-nums text-ink">{c.count}</span>
            </Link>
          </li>
        ))}
      </ul>
    </Card>
  )
}

function People({ data }: { data: AdminOverview }) {
  const { t } = useTranslation()
  const tiles = [
    { key: 'customers', value: data.users.customers, icon: Users, to: '/admin/users?role=customer' },
    { key: 'providers', value: data.users.verifiedProviders, icon: Store, to: '/admin/users?role=provider' },
    { key: 'new', value: data.users.newSince, icon: UserPlus, to: '/admin/users' },
  ]
  return (
    <section aria-labelledby="people-title">
      <h2 id="people-title" className="mb-3 text-[17px] font-semibold text-ink">{t('console.people')}</h2>
      <ul className="grid gap-3 sm:grid-cols-3">
        {tiles.map((tile) => (
          <li key={tile.key}>
            <Link to={tile.to} className="flex items-center gap-3.5 rounded-[var(--radius-card)] border border-border/70 bg-surface p-4 hover:border-primary">
              <span aria-hidden className="grid size-11 place-items-center rounded-full bg-primary-tint text-primary-dark"><tile.icon className="size-5" /></span>
              <span>
                <span className="block text-[22px] font-semibold leading-tight tabular-nums text-ink">{tile.value}</span>
                <span className="block text-[14px] text-muted">{t(`console.peopleTiles.${tile.key}`)}</span>
              </span>
            </Link>
          </li>
        ))}
      </ul>
      <p className="mt-3 flex items-center gap-1.5 text-[13px] text-muted"><AlertTriangle aria-hidden className="size-3.5" />{t('console.timesNote')}</p>
    </section>
  )
}
