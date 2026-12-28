import { BellRing, CalendarCheck, CalendarDays, CheckCircle2, Circle, Hourglass } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Button, buttonVariants } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { isSameCambodiaDay, type Booking } from '@/lib/bookings'
import { cn } from '@/lib/utils'
import { RecordCard } from './RecordCard'
import { BookingCard } from './bookings/BookingCard'
import { ReasonDialog, useBookingAction } from './bookings/actions'
import { useFinishedBookings, useNow, useProviderBookings } from './bookings/hooks'
import { useMyApplication } from './application/useMyApplication'
import { useSchedule, useServices } from './setup/hooks'
import { groupBookings } from './bookings/BookingsPage'

/** The provider's start page: what needs answering, what is on today, and a few counts. */
export function OverviewPage() {
  const { t } = useTranslation()
  const application = useMyApplication()
  const bookings = useProviderBookings()
  const finished = useFinishedBookings()
  const now = useNow()
  // Providers are known by their business name (a new phone account's own name is only "Customer 1234").
  const name = application.data?.businessName ?? ''

  const all = bookings.data ?? []
  const requests = all.filter((b) => b.status === 'requested').sort((a, b) => a.createdAt.localeCompare(b.createdAt))
  const today = all
    .filter((b) => b.status !== 'requested' && b.scheduledStart && isSameCambodiaDay(b.scheduledStart, now))
    .sort((a, b) => a.scheduledStart!.localeCompare(b.scheduledStart!))
  const groups = groupBookings(all)
  const month = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Phnom_Penh', year: 'numeric', month: '2-digit' })
  const doneThisMonth = finished.data?.filter((b) => month.format(new Date(b.statusChangedAt)) === month.format(now)).length

  return (
    <>
      <div className="mb-6">
        <h1 className="text-[22px] font-semibold text-ink sm:text-[26px]">{t('overview.hello', { name })}</h1>
        <p className="mt-1 text-[15px] text-muted">{t('overview.today')}</p>
      </div>

      <RecordCard />
      <SetupChecklist />

      {bookings.isError ? (
        <Card><ErrorState message={bookings.error.message} onRetry={() => void bookings.refetch()} /></Card>
      ) : (
        <>
          <ul className="mb-8 grid grid-cols-2 gap-3 lg:grid-cols-4">
            <Kpi icon={BellRing} label={t('overview.kpiRequests')} value={bookings.data ? requests.length : null} strong={requests.length > 0} />
            <Kpi icon={CalendarDays} label={t('overview.kpiToday')} value={bookings.data ? today.length : null} />
            <Kpi icon={Hourglass} label={t('overview.kpiWaiting')} value={bookings.data ? groups.waiting.length : null} />
            <Kpi icon={CheckCircle2} label={t('overview.kpiDone')} value={doneThisMonth ?? null} />
          </ul>

          <div className="grid gap-8 lg:grid-cols-2">
            <Section title={t('overview.requestsTitle')} count={requests.length}>
              {bookings.isPending ? <Skeleton className="h-40 rounded-[var(--radius-card)]" />
                : requests.length === 0 ? <Card><EmptyState icon={BellRing} title={t('overview.requestsEmpty')} /></Card>
                : requests.map((b) => <BookingCard key={b.id} booking={b} now={now} actions={<RequestActions booking={b} />} />)}
            </Section>
            <Section title={t('overview.todayTitle')} count={today.length}>
              {bookings.isPending ? <Skeleton className="h-40 rounded-[var(--radius-card)]" />
                : today.length === 0 ? <Card><EmptyState icon={CalendarCheck} title={t('overview.todayEmpty')} /></Card>
                : today.map((b) => <BookingCard key={b.id} booking={b} now={now} />)}
            </Section>
          </div>
          <div className="mt-6">
            <Link to="/provider/bookings" className="inline-flex min-h-11 items-center text-[15px] font-medium text-primary-dark hover:underline">
              {t('overview.seeAll')} →
            </Link>
          </div>
        </>
      )}
    </>
  )
}

function Kpi({ icon: Icon, label, value, strong }: { icon: React.ComponentType<{ className?: string }>; label: string; value: number | null; strong?: boolean }) {
  return (
    <li className={`rounded-[var(--radius-card)] border p-4 ${strong ? 'border-primary bg-primary text-white' : 'border-border/70 bg-surface text-ink'}`}>
      <Icon aria-hidden className={`size-5 ${strong ? 'text-white/90' : 'text-primary'}`} />
      <p className="mt-3 text-[28px] font-semibold leading-none tabular-nums">{value ?? <span className="inline-block h-7 w-8 animate-pulse rounded bg-current/10" />}</p>
      <p className={`mt-1.5 text-[13px] ${strong ? 'text-white' : 'text-muted'}`}>{label}</p>
    </li>
  )
}

function Section({ title, count, children }: { title: string; count: number; children: React.ReactNode }) {
  return (
    <section className="flex flex-col gap-3" aria-label={title}>
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink">
        {title}
        {count > 0 && <span className="rounded-full bg-primary-tint px-2 text-[13px] font-semibold text-primary-dark">{count}</span>}
      </h2>
      {children}
    </section>
  )
}

/** Accept straight from the overview; declining asks for a reason first. */
function RequestActions({ booking }: { booking: Booking }) {
  const { t } = useTranslation()
  const [declining, setDeclining] = useState(false)
  const action = useBookingAction(booking, () => setDeclining(false))
  // A price needs the photos and maybe a question first, so that starts on the request itself.
  if (booking.bookingType === 'quote_based') {
    return (
      <Link to={`/provider/bookings/${booking.id}`} className={cn(buttonVariants({ size: 'sm' }), 'min-h-11')}>{t('bookings.actions.seeRequest')}</Link>
    )
  }
  return (
    <>
      <Button size="sm" variant="secondary" className="min-h-11" onClick={() => setDeclining(true)}>{t('bookings.actions.decline')}</Button>
      <Button size="sm" className="min-h-11" disabled={action.isPending || booking.timeHeld} onClick={() => action.mutate({ action: 'accept' })}>
        {action.isPending && action.variables?.action === 'accept' ? <Spinner /> : t('bookings.actions.accept')}
      </Button>
      <ReasonDialog kind="decline" open={declining} onOpenChange={setDeclining} pending={action.isPending} error={action.error}
        onConfirm={(reason) => action.mutate({ action: 'decline', reason })} />
    </>
  )
}

/** Shown until the provider has what customers need to book them: a service, working hours and where they work. */
function SetupChecklist() {
  const { t } = useTranslation()
  const services = useServices()
  const schedule = useSchedule()
  if (!services.data || !schedule.data) return null
  const steps = [
    { key: 'services', done: services.data.some((s) => s.isActive), to: '/provider/services' },
    { key: 'hours', done: schedule.data.workingHours.length > 0, to: '/provider/services?tab=hours' },
    { key: 'areas', done: schedule.data.workArea !== null, to: '/provider/services?tab=areas' },
  ]
  if (steps.every((s) => s.done)) return null

  return (
    <Card className="mb-8 border-primary/40 p-5">
      <h2 className="text-[17px] font-semibold text-ink">{t('setup.checklist.title')}</h2>
      <p className="mt-1 text-[14px] text-muted">{t('setup.checklist.body')}</p>
      <ul className="mt-4 flex flex-col gap-2">
        {steps.map((step) => (
          <li key={step.key} className="flex items-center justify-between gap-3">
            <span className={`flex items-center gap-2.5 text-[15px] ${step.done ? 'text-muted line-through' : 'text-ink'}`}>
              {step.done
                ? <CheckCircle2 aria-hidden className="size-5 text-success" />
                : <Circle aria-hidden className="size-5 text-border" />}
              {t(`setup.checklist.${step.key}`)}
            </span>
            {!step.done && (
              <Link to={step.to} className="inline-flex min-h-11 shrink-0 items-center whitespace-nowrap text-[14px] font-medium text-primary-dark hover:underline">
                {t('setup.checklist.go')} →
              </Link>
            )}
          </li>
        ))}
      </ul>
    </Card>
  )
}
