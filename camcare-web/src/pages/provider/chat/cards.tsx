import { CalendarClock, Lock, MapPin } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { StatusPill, type PillKind } from '@/components/ui/status-pill'
import { pillFor } from '@/lib/bookings'
import { AskedNote } from '../bookings/BookingCard'
import type { ExtraWork } from '@/lib/extraWork'
import type { PriceCard, RequestCard } from '@/lib/chat'
import { day, money, shortDay, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'

/** A customer's price request in the chat: what is wrong, with photos, when and how far. Never the address. */
export function RequestMessage({ request, photos, name, onPhotoError }: { request: RequestCard; photos: string[]; name: string; onPhotoError: () => void }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const service = (language === 'km' && request.serviceTitleKm) || request.serviceTitle
  const open = ['requested', 'accepted', 'inspection_scheduled', 'quoted', 'payment_pending'].includes(request.status)
  return (
    <section aria-label={t('chat.request.title')} className="my-1.5 w-full max-w-sm self-start rounded-[var(--radius-control)] border border-border/70 bg-surface p-4">
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-[15px] font-semibold text-ink">{t('chat.request.title')}</h3>
        <StatusPill kind={pillFor(request.status)}>{t(request.choseAnother ? 'status.closed' : `status.${request.status}`)}</StatusPill>
      </div>
      {service && <p className="text-[13px] text-muted">{t('chat.request.for', { service })}</p>}
      {photos.length > 0 && (
        <ul className={cn('mt-3 grid gap-1.5', photos.length > 1 && 'grid-cols-2')}>
          {photos.map((url, i) => (
            <li key={url} className={cn(photos.length === 3 && i === 0 && 'col-span-2')}>
              <a href={url} target="_blank" rel="noopener noreferrer">
                <img src={url} alt={t('chat.request.photo', { n: i + 1 })} loading="lazy" onError={onPhotoError}
                  className="h-40 w-full rounded-[var(--radius-field)] bg-neutral-tint object-cover" />
              </a>
            </li>
          ))}
        </ul>
      )}
      <p className="mt-3 whitespace-pre-wrap break-words text-[15px] text-ink">{request.problem}</p>
      <AskedNote count={request.askedProviders} status={request.status} name={name} className="mt-3" />
      {request.choseAnother && <p className="mt-3 text-[14px] font-medium text-ink">{t('bookings.help.chose_another')}</p>}
      <dl className="mt-3 flex flex-col gap-1.5 border-t border-border/60 pt-3 text-[14px] text-ink">
        <div className="flex gap-2">
          <dt className="mt-0.5 text-muted"><CalendarClock aria-hidden className="size-4" /><span className="sr-only">{t('chat.request.when')}</span></dt>
          <dd>{request.start ? `${day(request.start, language)}, ${time(request.start, language)}` : t('bookings.timeToBeAgreed')}</dd>
        </div>
        <div className="flex gap-2">
          <dt className="mt-0.5 text-muted"><MapPin aria-hidden className="size-4" /><span className="sr-only">{t('chat.request.area')}</span></dt>
          <dd>{request.distanceKm === null ? request.district : t('chat.request.km', { district: request.district, km: request.distanceKm })}</dd>
        </div>
      </dl>
      {open && (
        <p className="mt-2 flex gap-2 text-[13px] text-muted"><Lock aria-hidden className="mt-0.5 size-4 shrink-0" />{t('bookings.addressAfterPay', { name })}</p>
      )}
      {request.status === 'requested' && request.respondBy && (
        <p className="mt-2 text-[13px] font-medium text-warning">{t('bookings.answerBy', { time: `${shortDay(request.respondBy, language)}, ${time(request.respondBy, language)}` })}</p>
      )}
      <Link to={`/provider/bookings/${request.bookingId}`} className="mt-1 inline-flex min-h-11 items-center text-[14px] font-medium text-primary-dark hover:underline">
        {t('chat.openBooking')}
      </Link>
    </section>
  )
}

/** Extra work the provider asked for during a job, with what the customer answered. */
export function ExtraMessage({ extra, name, sentAt }: { extra: ExtraWork; name: string; sentAt: string }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const kind: PillKind = extra.status === 'asked' ? 'waiting' : extra.status === 'paid' ? 'done' : 'ended'
  return (
    <section aria-label={t('extra.title')} className="my-1.5 w-full max-w-sm self-end rounded-[var(--radius-control)] border border-border/70 bg-surface p-4">
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-[15px] font-semibold text-ink">{t('extra.title')}</h3>
        <StatusPill kind={kind}>{t(`extra.states.${extra.status}`, { name })}</StatusPill>
      </div>
      <p className="mt-2 flex items-start justify-between gap-3 text-[15px] text-ink">
        <span className="min-w-0 break-words">{extra.description}</span>
        <span className="text-[18px] font-semibold tabular-nums">{money(extra.amount, extra.currency, language)}</span>
      </p>
      <Link to={`/provider/bookings/${extra.bookingId}`} className="mt-1 inline-flex min-h-11 items-center text-[14px] font-medium text-primary-dark hover:underline">{t('chat.openBooking')}</Link>
      <p className="text-[11px] text-muted">{time(sentAt, language)}</p>
    </section>
  )
}

type State = 'waiting' | 'paying' | 'paid' | 'replaced' | 'no' | 'newAsked' | 'ended' | 'notPaid'

/** Where a price stands: its own status says what the customer answered, the booking's says whether they paid. */
export function priceState(price: PriceCard): State {
  if (price.status === 'superseded') return 'replaced'
  if (price.status === 'rejected') return 'no'
  if (price.status === 'revision_requested') return 'newAsked'
  if (price.status === 'expired') return 'ended'
  if (price.status === 'accepted') {
    if (price.bookingStatus === 'payment_pending') return 'paying'
    if (price.bookingStatus === 'expired') return 'notPaid'
    return price.bookingStatus === 'cancelled' || price.bookingStatus === 'refunded' ? 'ended' : 'paid'
  }
  return price.bookingStatus === null || price.bookingStatus === 'quoted' ? 'waiting' : 'ended'
}

const pills: Record<State, PillKind> = { waiting: 'waiting', paying: 'waiting', paid: 'done', replaced: 'ended', no: 'ended', newAsked: 'active', ended: 'ended', notPaid: 'ended' }

/** The price the provider sent, with what the customer answered. */
export function PriceMessage({ price, name, sentAt }: { price: PriceCard; name: string; sentAt: string }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const state = priceState(price)
  const over = state === 'replaced'
  const oldStart = state === 'waiting' && price.jobStart ? price.previousStart : null
  return (
    <section aria-label={t('chat.price.title')} className={cn('my-1.5 w-full max-w-sm self-end rounded-[var(--radius-control)] border border-border/70 bg-surface p-4', over && 'opacity-70')}>
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-[15px] font-semibold text-ink">{t(oldStart && price.samePrice ? 'newTime.title' : 'chat.price.title')}</h3>
        <StatusPill kind={pills[state]}>{t(`chat.price.states.${state}`, { name })}</StatusPill>
      </div>
      {oldStart && price.jobStart && (
        <div className="mt-3 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-warning">
          <p className="text-[13px]"><span className="sr-only">{t('newTime.old')}: </span><s>{day(oldStart, language)}, {time(oldStart, language)}</s></p>
          <p className="flex items-start gap-1.5 text-[15px] font-semibold"><CalendarClock aria-hidden className="mt-0.5 size-4 shrink-0" /><span>{day(price.jobStart, language)}, {time(price.jobStart, language)}</span></p>
          <p className="mt-0.5 text-[13px]">{t('newTime.waiting', { name })}</p>
        </div>
      )}
      {!over && price.lines.length > 0 && (
        <ul className="mt-3 flex flex-col gap-1.5 text-[14px] text-ink">
          {price.lines.map((line, i) => (
            <li key={i} className="flex justify-between gap-3">
              <span className="min-w-0 break-words">{line.description}</span>
              <span className="tabular-nums">{money(line.amount, price.currency, language)}</span>
            </li>
          ))}
        </ul>
      )}
      <p className={cn('flex items-baseline justify-between gap-3 font-semibold text-ink', over ? 'mt-1' : 'mt-2 border-t border-border/60 pt-2')}>
        <span className="text-[15px]">{t('quotation.total')}</span>
        <span className="text-[20px] tabular-nums">{money(price.total, price.currency, language)}</span>
      </p>
      {!over && !oldStart && price.jobStart && (
        <p className="mt-1 text-[14px] text-muted">{t('chat.price.jobTime')}: {day(price.jobStart, language)}, {time(price.jobStart, language)}</p>
      )}
      {state === 'paid' && price.bookingId && (
        <Link to={`/provider/bookings/${price.bookingId}`} className="mt-1 inline-flex min-h-11 items-center text-[14px] font-medium text-primary-dark hover:underline">{t('chat.price.goNow')}</Link>
      )}
      <p className="mt-1 text-[11px] text-muted">{time(sentAt, language)}</p>
    </section>
  )
}
