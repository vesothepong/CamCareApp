import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, CalendarClock, FileText, Flag, Hash, Lock, MapPin, MessageCircle, MessageSquareText, Navigation, User, Wallet } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { Button, buttonVariants } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { ApiError } from '@/lib/api'
import { chatApi } from '@/lib/chat'
import { conversationsKey } from '../chat/live'
import { endReason, bookingsApi, canCancel, canQuote, canStartNow, deadline, mapsLink, minutesLeft, pillFor, revisionAsked, statusKey, startEarlyMs, type Booking } from '@/lib/bookings'
import { day, money, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'
import { InspectionDialog, ReasonDialog, useBookingAction, type ActionName } from './actions'
import { SameTimeNote, countdownText } from './BookingCard'
import { useNow } from './hooks'
import { QuotationSummary } from '../quotations/QuotationCard'
import { MoneyPanel, useBookingMoney } from './MoneyPanel'
import { ReportDialog } from '@/components/trust/ReportDialog'
import { myReportsKey, providerReasons, trustApi } from '@/lib/trust'

export function BookingDetailPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const booking = useQuery({
    queryKey: ['booking', id, i18n.language],
    queryFn: () => bookingsApi.get(id, i18n.language),
    refetchInterval: 30_000,
  })

  return (
    <div className="mx-auto max-w-3xl">
      <Link to="/provider/bookings" className="mb-4 inline-flex min-h-11 items-center gap-2 text-[15px] font-medium text-primary-dark hover:underline">
        <ArrowLeft aria-hidden className="size-4" />
        {t('bookings.back')}
      </Link>
      {booking.isPending ? (
        <div className="flex flex-col gap-4"><Skeleton className="h-44 rounded-[var(--radius-card)]" /><Skeleton className="h-64 rounded-[var(--radius-card)]" /></div>
      ) : booking.isError ? (
        <Card>
          <ErrorState
            message={booking.error instanceof ApiError && booking.error.status === 404 ? t('bookings.notFound') : booking.error.message}
            onRetry={() => void booking.refetch()}
          />
        </Card>
      ) : (
        <Detail booking={booking.data} />
      )}
    </div>
  )
}

function Detail({ booking }: { booking: Booking }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const now = useNow()
  const location = useLocation()
  const [dialog, setDialog] = useState<ActionName | null>(null)
  const [notice, setNotice] = useState<string | null>((location.state as { notice?: string } | null)?.notice ?? null)
  const quotation = useQuery({
    queryKey: ['quotation', booking.id],
    queryFn: () => bookingsApi.quotation(booking.id),
    enabled: booking.bookingType === 'quote_based',
  })
  const moneyQuery = useBookingMoney(booking)
  const paidCancel = booking.status === 'paid' || booking.status === 'in_progress'
  const refund = moneyQuery.data?.cancellation
  const action = useBookingAction(booking, (name, updated) => {
    setDialog(null)
    const done = { accept: 'accepted', decline: 'declined', inspection: 'inspection', start: 'started', done: 'finished', cancel: 'cancelled' }[name]
    setNotice(name === 'inspection' && updated.proposedVisitStart ? t('bookings.visit.asked') : t(`bookings.done.${done}`))
  })
  const run = (name: ActionName, extra: { reason?: string; start?: string; end?: string } = {}) => {
    setNotice(null)
    action.mutate({ action: name, ...extra })
  }

  const left = deadline(booking)
  const help = revisionAsked(booking) ? 'bookings.help.quoted_revision'
    : booking.status === 'cancelled' && booking.cancelledByProvider != null ? `bookings.help.cancelled_by_${booking.cancelledByProvider ? 'you' : 'customer'}`
    : booking.status === 'accepted' ? `bookings.help.accepted_${booking.bookingType === 'quote_based' ? 'quote' : 'fixed'}`
    : `bookings.help.${booking.status}`
  const quoteBased = booking.bookingType === 'quote_based'
  const inlineError = action.error instanceof ApiError && (dialog === null || dialog === 'start' || dialog === 'accept') ? action.error.message : null

  return (
    <div className="flex flex-col gap-4">
      <Card className="p-5 sm:p-6">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0">
            <h1 className="text-[22px] font-semibold text-ink">{booking.serviceTitle ?? booking.code}</h1>
            <p className="text-[15px] text-muted">{booking.otherPartyName}</p>
          </div>
          <StatusPill kind={pillFor(booking.status, booking.quotationStatus)}>{t(statusKey(booking))}</StatusPill>
        </div>
        <MessageCustomer bookingId={booking.id} />
        <p className="mt-3 text-[15px] text-ink">{t(help)}</p>
        {left && <p className="mt-2 text-[14px] font-medium text-warning">{countdownText(booking, minutesLeft(left, now), t)}</p>}
        {booking.cancelReason && (
          <p className="mt-2 text-[14px] text-muted">{t('bookings.reason')}: {endReason(booking.cancelReason, t)}</p>
        )}

        <SameTimeNote booking={booking} className="mt-4" />
        {booking.proposedVisitStart && booking.scheduledStart && new Date(booking.proposedVisitStart) > now && (
          <div role="status" className="mt-4 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-3 text-[14px] text-warning">
            <p className="font-semibold">{t('bookings.visit.waiting')}</p>
            <p>{t(booking.status === 'inspection_scheduled' ? 'bookings.visit.now' : 'bookings.visit.wanted', { time: `${day(booking.scheduledStart, language)}, ${time(booking.scheduledStart, language)}` })}</p>
            <p>{t('bookings.visit.new', { time: `${day(booking.proposedVisitStart, language)}, ${time(booking.proposedVisitStart, language)}` })}</p>
            {booking.status === 'inspection_scheduled' && <p className="mt-1">{t('bookings.visit.oldCounts')}</p>}
          </div>
        )}
        {notice && <p role="status" className="mt-4 rounded-[var(--radius-field)] bg-success-tint px-3.5 py-2.5 text-[14px] font-medium text-success">{notice}</p>}
        {inlineError && <p role="alert" className="mt-4 rounded-[var(--radius-field)] bg-danger-tint px-3.5 py-2.5 text-[14px] font-medium text-danger">{inlineError}</p>}

        <Actions
          booking={booking}
          now={now}
          quoteBased={quoteBased}
          pending={action.isPending}
          onAccept={() => run('accept')}
          onStart={() => run('start')}
          onOpen={(name) => { action.reset(); setDialog(name) }}
          language={language}
        />
      </Card>

      {quotation.data && (
        <section aria-label={t('quotation.title')} className="flex flex-col gap-3">
          <h2 className="text-[17px] font-semibold text-ink">{t('quotation.title')}</h2>
          {revisionAsked(booking) && (
            <p role="status" className="rounded-[var(--radius-field)] bg-primary-tint px-4 py-3 text-[14px] font-medium text-primary-dark">{t('quotation.revisionBanner')}</p>
          )}
          <QuotationSummary quotation={quotation.data} />
        </section>
      )}

      <MoneyPanel booking={booking} money={moneyQuery.data} language={language} />

      <Card className="p-5 sm:p-6">
        <dl className="grid gap-4 sm:grid-cols-2">
          <Item icon={User} label={t('bookings.customer')} value={booking.otherPartyName ?? '—'} />
          <Item icon={FileText} label={t('bookings.service')} value={booking.serviceTitle ?? '—'} />
          <Item icon={CalendarClock} label={t('bookings.when')}
            value={booking.scheduledStart ? `${day(booking.scheduledStart, language)}, ${time(booking.scheduledStart, language)}${booking.scheduledEnd ? `–${time(booking.scheduledEnd, language)}` : ''}` : t('bookings.timeToBeAgreed')} />
          <Item icon={booking.addressLine ? MapPin : Lock} label={t('bookings.address')}
            value={booking.addressLine ? `${booking.addressLine}, ${booking.addressDistrict}` : `${booking.addressDistrict}. ${t('bookings.addressHidden')}`}>
            {booking.latitude !== null && booking.longitude !== null && (
              <a href={mapsLink(booking.latitude, booking.longitude)} target="_blank" rel="noopener noreferrer"
                className="inline-flex min-h-11 items-center gap-1.5 text-[14px] font-medium text-primary-dark hover:underline">
                <Navigation aria-hidden className="size-4" />{t('bookings.openMap')}
              </a>
            )}
          </Item>
          {booking.problemDescription && <Item icon={MessageSquareText} label={t('bookings.note')} value={booking.problemDescription} wide />}
          <Item icon={Wallet} label={t('bookings.youReceive')}
            value={booking.providerEarnings !== null && booking.total !== null
              ? `${money(booking.providerEarnings, booking.currency, language)} (${t('bookings.total')} ${money(booking.total, booking.currency, language)}, ${t('bookings.afterFee', { fee: money(booking.commissionAmount ?? 0, booking.currency, language) })})`
              : booking.total !== null ? money(booking.total, booking.currency, language) : t('bookings.afterQuote')} />
          <Item icon={Hash} label={t('bookings.code')} value={booking.code} />
        </dl>
      </Card>

      <ReportCustomer bookingId={booking.id} name={booking.otherPartyName ?? t('bookings.customer')} />

      <ReasonDialog kind="decline" open={dialog === 'decline'} onOpenChange={(o) => setDialog(o ? 'decline' : null)}
        onConfirm={(reason) => run('decline', { reason })} pending={action.isPending} error={action.error} />
      <ReasonDialog kind={paidCancel ? 'cancelPaid' : 'cancel'} open={dialog === 'cancel'} onOpenChange={(o) => setDialog(o ? 'cancel' : null)}
        description={paidCancel && refund ? t('bookings.dialogs.cancelPaidBody', { amount: money(refund.refund, refund.currency, language) }) : undefined}
        onConfirm={(reason) => run('cancel', { reason })} pending={action.isPending} error={action.error} />
      <InspectionDialog key={`${booking.status}-${booking.scheduledStart}`} booking={booking} open={dialog === 'inspection'} onOpenChange={(o) => setDialog(o ? 'inspection' : null)}
        onConfirm={(start, end, reason) => run('inspection', { start, end, reason })} pending={action.isPending} error={action.error} />
      <Dialog
        open={dialog === 'done'}
        onOpenChange={(o) => setDialog(o ? 'done' : null)}
        title={t('bookings.dialogs.doneTitle')}
        description={t('bookings.dialogs.doneBody')}
        footer={
          <>
            <Button variant="secondary" onClick={() => setDialog(null)}>{t('bookings.actions.keep')}</Button>
            <Button disabled={action.isPending} onClick={() => run('done')}>{action.isPending ? <Spinner /> : t('bookings.actions.confirmDone')}</Button>
          </>
        }
      >
        {action.error instanceof ApiError && <p role="alert" className="text-[13px] font-medium text-danger">{action.error.message}</p>}
      </Dialog>
    </div>
  )
}

function Actions({ booking, now, quoteBased, pending, onAccept, onStart, onOpen, language }: {
  booking: Booking
  now: Date
  quoteBased: boolean
  pending: boolean
  onAccept: () => void
  onStart: () => void
  onOpen: (name: ActionName) => void
  language: Language
}) {
  const { t } = useTranslation()
  const buttons: React.ReactNode[] = []

  if (booking.status === 'requested') {
    buttons.push(
      <Button key="accept" onClick={onAccept} disabled={pending || booking.timeHeld}>{pending ? <Spinner /> : t('bookings.actions.accept')}</Button>,
      <Button key="decline" variant="secondary" onClick={() => onOpen('decline')}>{t('bookings.actions.decline')}</Button>,
    )
  }
  // Just accepted a quotation job: two ways to go on, each with when to use it.
  const choosing = quoteBased && booking.status === 'accepted'
  if (choosing) {
    buttons.push(
      <WithHint key="inspection" hint={t('bookings.actions.inspectionHint')}>
        <Button className="w-full" onClick={() => onOpen('inspection')}>{t('bookings.actions.inspection')}</Button>
      </WithHint>,
    )
  }
  if (canQuote(booking)) {
    // The main step once accepted is the inspection; after it, or when the customer asks for a new price, the quotation.
    const main = booking.status === 'inspection_scheduled' || revisionAsked(booking)
    const link = (
      <Link key="quotation" to={`/provider/bookings/${booking.id}/quotation`} className={cn(buttonVariants({ variant: main ? 'primary' : 'secondary' }), choosing && 'w-full')}>
        {booking.status === 'quoted' ? t('quotation.sendNew') : t('quotation.send')}
      </Link>
    )
    buttons.push(choosing ? <WithHint key="quotation" hint={t('bookings.actions.quotationHint')}>{link}</WithHint> : link)
  }
  if (booking.status === 'inspection_scheduled') {
    buttons.push(<Button key="visit" variant="secondary" onClick={() => onOpen('inspection')}>{t('bookings.visit.change')}</Button>)
  }
  if (booking.status === 'paid') {
    buttons.push(
      <Button key="start" onClick={onStart} disabled={pending || !canStartNow(booking, now)}>{pending ? <Spinner /> : t('bookings.actions.start')}</Button>,
    )
  }
  if (booking.status === 'in_progress') {
    buttons.push(<Button key="done" onClick={() => onOpen('done')}>{t('bookings.actions.done')}</Button>)
  }
  // A paid job can be cancelled too (the customer gets everything back); see the money panel.
  if ((canCancel(booking) && booking.status !== 'requested') || booking.status === 'paid' || booking.status === 'in_progress') {
    buttons.push(<Button key="cancel" variant="ghost" className="text-danger hover:bg-danger-tint" onClick={() => onOpen('cancel')}>{t('bookings.actions.cancel')}</Button>)
  }

  const startHint = booking.status === 'paid' && booking.scheduledStart && !canStartNow(booking, now)
    ? t('bookings.actions.startFrom', { time: time(new Date(new Date(booking.scheduledStart).getTime() - startEarlyMs), language) })
    : null

  if (buttons.length === 0) return null
  return (
    <div className="mt-5 flex flex-col gap-2">
      <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-start">{buttons}</div>
      {startHint && <p className="text-[13px] text-muted">{startHint}</p>}
    </div>
  )
}

/** A button with a line under it that says when to choose it. */
function WithHint({ hint, children }: { hint: string; children: React.ReactNode }) {
  return (
    <div className="mb-1.5 flex flex-col gap-1.5 sm:mb-0 sm:w-56">
      {children}
      <p className="text-center text-[13px] text-muted">{hint}</p>
    </div>
  )
}

function Item({ icon: Icon, label, value, wide, children }: { icon: React.ComponentType<{ className?: string }>; label: string; value: string; wide?: boolean; children?: React.ReactNode }) {
  return (
    // dt and dd sit directly in the div (as a description list requires); the icon goes in the term.
    <div className={wide ? 'relative min-w-0 pl-8 sm:col-span-2' : 'relative min-w-0 pl-8'}>
      <dt className="text-[13px] text-muted">
        <span aria-hidden className="absolute left-0 top-0.5 text-primary"><Icon className="size-5" /></span>
        {label}
      </dt>
      <dd className="text-[15px] text-ink break-words">{value}{children && <div>{children}</div>}</dd>
    </div>
  )
}

/** Opens (or starts) the chat for this booking. */
function MessageCustomer({ bookingId }: { bookingId: string }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const open = useMutation({
    mutationFn: () => chatApi.openForBooking(bookingId),
    onSuccess: async (conversation) => {
      await queryClient.invalidateQueries({ queryKey: conversationsKey })
      void navigate(`/provider/chat/${conversation.id}`)
    },
  })
  return (
    <div className="mt-3">
      <Button variant="secondary" size="sm" className="min-h-11" disabled={open.isPending} onClick={() => open.mutate()}>
        {open.isPending ? <Spinner /> : <MessageCircle aria-hidden />}
        {t('chat.messageCustomer')}
      </Button>
      {open.error && <p role="alert" className="mt-2 text-[14px] text-danger">{open.error.message}</p>}
    </div>
  )
}

/**
 * For behaviour, not the job or the money (those are disputes): a customer who was abusive, not home, or asked to pay
 * outside the app. Once reported, the page says so until an admin has looked.
 */
function ReportCustomer({ bookingId, name }: { bookingId: string; name: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const mine = useQuery({ queryKey: myReportsKey, queryFn: trustApi.myReports })
  const report = mine.data?.find((r) => r.bookingId === bookingId && r.reviewId === null)
  return (
    <section aria-labelledby="report-customer" className="rounded-[var(--radius-card)] border border-border/70 bg-surface p-5 sm:p-6">
      <h2 id="report-customer" className="text-[15px] font-semibold text-ink">{t('trust.customerProblem')}</h2>
      {report?.status === 'open' ? (
        <p role="status" className="mt-1 text-[14px] text-muted">{t('trust.alreadyReported')}</p>
      ) : (
        <>
          <p className="mt-1 text-[14px] text-muted">{report ? t('trust.reportLookedAt') : t('trust.reportCustomerHint')}</p>
          <Button variant="ghost" className="mt-3 text-danger hover:bg-danger-tint" onClick={() => setOpen(true)}>
            <Flag aria-hidden />{t('trust.reportCustomer')}
          </Button>
        </>
      )}
      <ReportDialog open={open} onOpenChange={setOpen} subject={{ bookingId }} reasons={providerReasons}
        title={t('trust.reportName', { name })} hint={t('trust.reportCustomerPrivacy')} />
    </section>
  )
}
