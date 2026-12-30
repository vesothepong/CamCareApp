import { AlarmClock, CalendarClock, ChevronRight, Hourglass, MapPin, Timer, Users } from 'lucide-react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { StatusPill } from '@/components/ui/status-pill'
import { deadline, jobState, minutesLeft, pillFor, statusKey, type Booking, type BookingStatus } from '@/lib/bookings'
import i18n from '@/i18n'
import { day, money, shortDay, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'

/** One booking in a list: what, who, when, where, its status and, when a clock is running, how long is left. */
export function BookingCard({ booking, now, actions }: { booking: Booking; now: Date; actions?: React.ReactNode }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const left = deadline(booking)
  const state = jobState(booking, now)
  const minutes = left ? minutesLeft(left, now) : null
  const urgent = booking.status === 'requested' && minutes !== null && minutes <= 30

  return (
    <article className="relative rounded-[var(--radius-card)] border border-border/70 bg-surface p-4 shadow-[0_1px_2px_rgb(30_34_48/0.06)] transition-colors hover:border-primary/40">
      <div className="flex items-start gap-3">
        <div className="min-w-0 flex-1">
          <h3 className="text-[16px] font-semibold text-ink">
            {/* The whole card opens the booking; the link covers it, and buttons sit above it. */}
            <Link to={`/provider/bookings/${booking.id}`} className="after:absolute after:inset-0 after:rounded-[var(--radius-card)] focus:outline-none focus-visible:after:ring-3 focus-visible:after:ring-primary/30">
              {booking.serviceTitle ?? booking.code}
            </Link>
          </h3>
          <p className="truncate text-[14px] text-muted">{booking.otherPartyName}</p>
        </div>
        <StatusPill kind={pillFor(booking.status, booking.quotationStatus)}>{t(statusKey(booking))}</StatusPill>
      </div>

      <dl className="mt-3 grid gap-1.5 text-[14px] text-ink sm:grid-cols-2">
        <div className="flex items-center gap-2">
          <CalendarClock aria-hidden className="size-4 shrink-0 text-muted" />
          <dt className="sr-only">{t('bookings.when')}</dt>
          <dd>{booking.scheduledStart ? `${day(booking.scheduledStart, language)}, ${time(booking.scheduledStart, language)}` : t('bookings.timeToBeAgreed')}</dd>
        </div>
        <div className="flex items-center gap-2">
          <MapPin aria-hidden className="size-4 shrink-0 text-muted" />
          <dt className="sr-only">{t('bookings.address')}</dt>
          <dd>{booking.addressDistrict}</dd>
        </div>
      </dl>

      <SameTimeNote booking={booking} className="mt-3" />
      {state && state !== 'coming' && !booking.askDone && (
        <p className="mt-3 flex items-start gap-2 rounded-[var(--radius-field)] bg-warning-tint px-3 py-2 text-[13px] font-medium text-warning">
          <AlarmClock aria-hidden className="mt-0.5 size-4 shrink-0" />{t(`bookings.coming.${state}Card`)}
        </p>
      )}
      <div className="mt-3 flex flex-wrap items-center justify-between gap-2">
        {minutes !== null ? (
          <p className={cn('flex items-center gap-1.5 text-[13px] font-medium', urgent ? 'text-danger' : 'text-warning')}>
            <Timer aria-hidden className="size-4" />
            {countdownText(booking, minutes, t)}
          </p>
        ) : booking.providerEarnings !== null ? (
          <p className="text-[14px] font-semibold text-ink">{money(booking.providerEarnings, booking.currency, language)}</p>
        ) : <span />}
        {actions ? <div className="relative z-10 flex gap-2">{actions}</div> : <ChevronRight aria-hidden className="size-5 text-muted" />}
      </div>
    </article>
  )
}

/** On a waiting request: other customers want the same time, or it is held for one who is paying. */
export function SameTimeNote({ booking, className }: { booking: Booking; className?: string }) {
  const { t } = useTranslation()
  if (booking.status !== 'requested' || (!booking.timeHeld && !booking.othersWaiting)) return null
  return (
    <p className={cn('flex items-start gap-2 rounded-[var(--radius-field)] px-3 py-2 text-[13px] font-medium', booking.timeHeld ? 'bg-warning-tint text-warning' : 'bg-primary-tint text-primary-dark', className)}>
      {booking.timeHeld ? <Hourglass aria-hidden className="mt-0.5 size-4 shrink-0" /> : <Users aria-hidden className="mt-0.5 size-4 shrink-0" />}
      {booking.timeHeld ? t('bookings.timeHeld') : t('bookings.sameTime', { count: (booking.othersWaiting ?? 0) + 1 })}
    </p>
  )
}

/** On an open price request: the customer asked other providers too, so a fast answer helps. */
export function AskedNote({ count, status, name, className }: { count?: number; status: BookingStatus; name: string; className?: string }) {
  const { t } = useTranslation()
  if (!count || count < 2 || (status !== 'requested' && status !== 'quoted')) return null
  return (
    <p className={cn('flex items-start gap-2 rounded-[var(--radius-field)] bg-primary-tint px-3 py-2 text-[13px] font-medium text-primary-dark', className)}>
      <Users aria-hidden className="mt-0.5 size-4 shrink-0" />
      {t(status === 'requested' ? 'bookings.askedSeveral' : 'bookings.askedSeveralSent', { name, count })}
    </p>
  )
}

export function countdownText(booking: Booking, minutes: number, t: TFunction) {
  const span = minutes >= 60 ? t('bookings.hours', { h: Math.floor(minutes / 60), m: minutes % 60 }) : t('bookings.minutes', { m: minutes })
  // Overnight the clock pauses (21:00 to 07:00), so a long wait reads better as the clock time it ends.
  if (booking.status === 'requested' && minutes > 120 && booking.respondBy) {
    const language = i18n.language as Language
    return t('bookings.answerBy', { time: `${shortDay(booking.respondBy, language)}, ${time(booking.respondBy, language)}` })
  }
  if (booking.status === 'requested') return t('bookings.answerWithin', { time: span })
  if (booking.status === 'payment_pending') return t('bookings.paymentWithin', { minutes })
  return t('bookings.autoConfirmIn', { time: span })
}
