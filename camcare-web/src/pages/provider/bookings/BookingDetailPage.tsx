import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlarmClock, ArrowLeft, CalendarClock, FileText, Flag, Hash, ImageIcon, Lock, MapPin, MessageCircle, MessageSquareText, Navigation, User, Wallet } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { ApiError } from '@/lib/api'
import { waitingExtra } from '@/lib/extraWork'
import { chatApi } from '@/lib/chat'
import { conversationsKey } from '../chat/live'
import { endReason, bookingsApi, canCancel, canQuote, canStartNow, closedForTime, deadline, isPast, jobState, mapsLink, minutesLeft, pillFor, reasonIsExplained, revisionAsked, statusKey, startEarlyMs, type Booking, type JobState } from '@/lib/bookings'
import { day, money, time, type Language } from '@/lib/format'
import { ReasonDialog, useBookingAction, type ActionName } from './actions'
import { ExtraWorkPanel, useExtraWork } from './ExtraWork'
import { AskedNote, SameTimeNote, countdownText } from './BookingCard'
import { useNow } from './hooks'
import { QuotationSummary } from '../quotations/QuotationCard'
import { ChangeTimeDialog } from '../quotations/ChangeTimeDialog'
import { SendPriceDialog } from '../quotations/SendPriceDialog'
import { MoneyPanel, useBookingMoney } from './MoneyPanel'
import { PartsReceipt } from './PartsReceipt'
import { ReportProblemDialog } from './ReportProblem'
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
  const [dialog, setDialog] = useState<ActionName | 'price' | 'time' | 'problem' | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const quoteBased = booking.bookingType === 'quote_based'
  const customer = booking.otherPartyName ?? t('bookings.theCustomer')
  const quotation = useQuery({
    queryKey: ['quotation', booking.id],
    queryFn: () => bookingsApi.quotation(booking.id),
    enabled: quoteBased,
  })
  const moneyQuery = useBookingMoney(booking)
  const extraWork = useExtraWork(booking)
  const action = useBookingAction(booking, (name) => {
    setDialog(null)
    const done = { accept: 'accepted', decline: 'declined', start: 'started', done: 'finished', cancel: 'cancelled', coming: null }[name]
    // "I'm coming" stays on the page as its own green line.
    if (done) setNotice(t(`bookings.done.${done}`, { name: customer }))
  })
  const run = (name: ActionName, extra: { reason?: string } = {}) => {
    setNotice(null)
    action.mutate({ action: name, ...extra })
  }

  const left = deadline(booking)
  // Their own problem report: the card below says what it was and how it ended.
  const ownReport = !!moneyQuery.data?.dispute?.kind
  const nobodyCame = moneyQuery.data?.dispute?.kind === 'nobody_came'
  const state = jobState(booking, now)
  const help = nobodyCame && (booking.status === 'disputed' || booking.status === 'cancelled') ? `bookings.help.nobody_came_${booking.status === 'disputed' ? 'open' : 'closed'}`
    : booking.status === 'disputed' && ownReport ? 'bookings.help.disputed_by_you'
    : booking.status === 'cancelled' && ownReport ? 'bookings.help.closed_by_report'
    : revisionAsked(booking) ? 'bookings.help.quoted_revision'
    : booking.choseAnother ? 'bookings.help.chose_another'
    : booking.status === 'cancelled' && booking.cancelledByProvider != null ? `bookings.help.cancelled_by_${booking.cancelledByProvider ? 'you' : 'customer'}`
    : booking.status === 'declined' && closedForTime(booking) ? 'bookings.help.declined_taken'
    : quoteBased && (booking.status === 'requested' || booking.status === 'payment_pending') ? `bookings.help.${booking.status}_quote`
    : `bookings.help.${booking.status}`
  const inlineError = action.error instanceof ApiError && (dialog === null || dialog === 'start' || dialog === 'accept' || dialog === 'coming') ? action.error.message : null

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
        {!booking.askDone && state !== 'late' && state !== 'over' && <p className="mt-3 text-[15px] text-ink">{t(help)}</p>}
        {left && <p className="mt-2 text-[14px] font-medium text-warning">{countdownText(booking, minutesLeft(left, now), t)}</p>}
        {booking.cancelReason && !reasonIsExplained(booking) && !ownReport && (
          <p className="mt-2 text-[14px] text-muted">{t('bookings.reason')}: {endReason(booking.cancelReason, t)}</p>
        )}

        {state && !booking.askDone && <JobNote booking={booking} state={state} now={now} name={customer} language={language} />}
        {booking.askDone && (
          <p className="mt-4 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] text-ink">
            {t(`bookings.lateJob.${booking.status === 'paid' ? 'start' : 'done'}`, { name: customer })}
          </p>
        )}
        <SameTimeNote booking={booking} className="mt-4" />
        <AskedNote count={booking.askedProviders} status={booking.status} name={customer} className="mt-4" />
        {notice && <p role="status" className="mt-4 rounded-[var(--radius-field)] bg-success-tint px-3.5 py-2.5 text-[14px] font-medium text-success">{notice}</p>}
        {inlineError && <p role="alert" className="mt-4 rounded-[var(--radius-field)] bg-danger-tint px-3.5 py-2.5 text-[14px] font-medium text-danger">{inlineError}</p>}

        <Actions
          booking={booking}
          now={now}
          quoteBased={quoteBased}
          pending={action.isPending}
          extraWaits={!!waitingExtra(extraWork.data)}
          needsReceipt={!!moneyQuery.data?.receiptNeeded}
          onAccept={() => run('accept')}
          onPrice={() => { setNotice(null); setDialog('price') }}
          onTime={() => { setNotice(null); setDialog('time') }}
          onStart={() => run('start')}
          onComing={() => run('coming')}
          onOpen={(name) => { action.reset(); setDialog(name) }}
          onProblem={moneyQuery.data?.problemOptions ? () => { setNotice(null); setDialog('problem') } : undefined}
          language={language}
        />
      </Card>

      {quotation.data && (
        <section aria-label={t('quotation.title')} className="flex flex-col gap-3">
          <h2 className="text-[17px] font-semibold text-ink">{t('quotation.title')}</h2>
          <QuotationSummary quotation={quotation.data} />
        </section>
      )}

      {extraWork.data && <ExtraWorkPanel booking={booking} list={extraWork.data} name={customer} language={language} />}

      <PartsReceipt booking={booking} money={moneyQuery.data} language={language} />

      <MoneyPanel booking={booking} money={moneyQuery.data} language={language} />

      <Card className="p-5 sm:p-6">
        <dl className="grid gap-4 sm:grid-cols-2">
          <Item icon={User} label={t('bookings.customer')} value={booking.otherPartyName ?? '—'} />
          <Item icon={FileText} label={t('bookings.service')} value={booking.serviceTitle ?? '—'} />
          <Item icon={CalendarClock} label={t('bookings.when')}
            value={booking.scheduledStart ? `${day(booking.scheduledStart, language)}, ${time(booking.scheduledStart, language)}${booking.scheduledEnd ? `–${time(booking.scheduledEnd, language)}` : ''}` : t('bookings.timeToBeAgreed')} />
          <Item icon={booking.addressLine ? MapPin : Lock} label={t('bookings.address')}
            value={booking.addressLine ? `${booking.addressLine}, ${booking.addressDistrict}`
              : isPast(booking) ? booking.addressDistrict
              : `${booking.addressDistrict}. ${t('bookings.addressAfterPay', { name: customer })}`}>
            {booking.distanceKm != null && <span className="text-[14px] text-muted">{t('bookings.distance', { km: booking.distanceKm })}</span>}
            {booking.latitude !== null && booking.longitude !== null && (
              <a href={mapsLink(booking.latitude, booking.longitude)} target="_blank" rel="noopener noreferrer"
                className="inline-flex min-h-11 items-center gap-1.5 text-[14px] font-medium text-primary-dark hover:underline">
                <Navigation aria-hidden className="size-4" />{t('bookings.openMap')}
              </a>
            )}
          </Item>
          {booking.problemDescription && <Item icon={MessageSquareText} label={t('bookings.note')} value={booking.problemDescription} wide />}
          {booking.photos && booking.photos.length > 0 && (
            <Item icon={ImageIcon} label={t('bookings.photos')} value="" wide>
              <span className="mt-1 flex flex-wrap gap-2">
                {booking.photos.map((url, i) => (
                  <a key={i} href={url} target="_blank" rel="noopener noreferrer" aria-label={t('bookings.openPhoto', { n: i + 1 })}>
                    <img src={url} alt="" className="size-24 rounded-[var(--radius-field)] bg-neutral-tint object-cover sm:size-28" />
                  </a>
                ))}
              </span>
            </Item>
          )}
          {/* A booking that closed without a price has nothing to receive. */}
          {(booking.total !== null || canCancel(booking)) && (
            <Item icon={Wallet} label={t('bookings.youReceive')}
              value={booking.providerEarnings !== null && booking.total !== null
                ? `${money(booking.providerEarnings, booking.currency, language)} (${t('bookings.total')} ${money(booking.total, booking.currency, language)}, ${t('bookings.afterFee', { fee: money(booking.commissionAmount ?? 0, booking.currency, language) })})`
                : booking.total !== null ? money(booking.total, booking.currency, language) : t('bookings.afterQuote')} />
          )}
          <Item icon={Hash} label={t('bookings.code')} value={booking.code} />
        </dl>
      </Card>

      <ReportCustomer bookingId={booking.id} name={booking.otherPartyName ?? t('bookings.customer')} />

      <ReasonDialog kind={quoteBased ? 'cantDo' : 'decline'} open={dialog === 'decline'} onOpenChange={(o) => setDialog(o ? 'decline' : null)}
        onConfirm={(reason) => run('decline', { reason })} pending={action.isPending} error={action.error} />
      <ReasonDialog kind="cancel" open={dialog === 'cancel'} onOpenChange={(o) => setDialog(o ? 'cancel' : null)}
        onConfirm={(reason) => run('cancel', { reason })} pending={action.isPending} error={action.error} />
      {moneyQuery.data?.problemOptions && (
        <ReportProblemDialog booking={booking} options={moneyQuery.data.problemOptions} name={customer} now={now} language={language}
          open={dialog === 'problem'} onOpenChange={(o) => setDialog(o ? 'problem' : null)}
          onSent={(kind) => { setDialog(null); setNotice(t(kind === 'cant_do' ? 'problem.sentCantDo' : 'problem.sent', { name: customer })) }} />
      )}
      {quoteBased && (
        <SendPriceDialog booking={booking} open={dialog === 'price'} onOpenChange={(o) => setDialog(o ? 'price' : null)}
          onSent={() => { setDialog(null); setNotice(t('quotation.sent', { name: customer })) }} />
      )}
      {quoteBased && (
        <ChangeTimeDialog booking={booking} open={dialog === 'time'} onOpenChange={(o) => setDialog(o ? 'time' : null)}
          onSent={() => { setDialog(null); setNotice(t('newTime.sent', { name: customer })) }} />
      )}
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

/** Shortly before a paid job and after its time: what the customer knows, and what the provider should do now. */
function JobNote({ booking, state, now, name, language }: { booking: Booking; state: JobState; now: Date; name: string; language: Language }) {
  const { t } = useTranslation()
  if (state === 'coming') {
    return <p role="status" className="mt-4 rounded-[var(--radius-field)] bg-success-tint px-3.5 py-2.5 text-[14px] font-medium text-success">{t('bookings.coming.said', { name })}</p>
  }

  const told = state === 'askComing' && !!booking.unconfirmedFrom && now >= new Date(booking.unconfirmedFrom)
  const start = booking.scheduledStart ? time(booking.scheduledStart, language) : ''
  const key = state === 'askComing' ? (told ? 'told' : 'ask') : state
  return (
    <div className="mt-4 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-3">
      <p className="flex items-center gap-2 text-[16px] font-semibold text-warning"><AlarmClock aria-hidden className="size-5 shrink-0" />{t(`bookings.coming.${key}Title`, { name, time: start })}</p>
      <p className="mt-1 text-[14px] text-ink">{t(`bookings.coming.${key}Body`, { name, time: start })}</p>
    </div>
  )
}

function Actions({ booking, now, quoteBased, pending, extraWaits, needsReceipt, onAccept, onPrice, onTime, onStart, onComing, onOpen, onProblem, language }: {
  booking: Booking
  now: Date
  quoteBased: boolean
  pending: boolean
  /** Extra work waits for the customer's answer, so the job can't be finished yet. */
  extraWaits: boolean
  /** Parts above $20: the photo of the receipt comes before "done". */
  needsReceipt: boolean
  onAccept: () => void
  onPrice: () => void
  /** Another time for the price that waits for the customer. */
  onTime: () => void
  onStart: () => void
  /** "I'm coming", shortly before the job. */
  onComing: () => void
  onOpen: (name: ActionName) => void
  /** For a paid job: it can't be cancelled by the provider, only reported. */
  onProblem?: () => void
  language: Language
}) {
  const { t } = useTranslation()
  const buttons: React.ReactNode[] = []

  if (canQuote(booking)) {
    // Until the customer has a price, sending one is the main step. Afterwards it is only a way to change it.
    const waiting = booking.status === 'quoted' && !revisionAsked(booking)
    buttons.push(
      <Button key="price" variant={waiting ? 'secondary' : 'primary'} onClick={onPrice}>
        {booking.status === 'quoted' ? t('bookings.actions.sendNewPrice') : t('bookings.actions.sendPrice')}
      </Button>,
    )
    if (waiting) buttons.push(<Button key="time" variant="secondary" onClick={onTime}><CalendarClock aria-hidden />{t('newTime.button')}</Button>)
  }
  if (booking.status === 'requested') {
    if (!quoteBased) {
      buttons.push(<Button key="accept" onClick={onAccept} disabled={pending || booking.timeHeld}>{pending ? <Spinner /> : t('bookings.actions.accept')}</Button>)
    }
    buttons.push(<Button key="decline" variant="secondary" onClick={() => onOpen('decline')}>{quoteBased ? t('bookings.actions.cantDo') : t('bookings.actions.decline')}</Button>)
  }
  const state = jobState(booking, now)
  if (state === 'askComing') {
    buttons.push(<Button key="coming" onClick={onComing} disabled={pending}>{pending ? <Spinner /> : t('bookings.coming.button')}</Button>)
  }
  if (booking.status === 'paid') {
    buttons.push(
      <Button key="start" variant={state === 'askComing' ? 'secondary' : 'primary'} onClick={onStart} disabled={pending || !canStartNow(booking, now)}>{pending ? <Spinner /> : t('bookings.actions.start')}</Button>,
    )
  }
  if (state === 'over') {
    buttons.push(<Button key="forgot" variant="secondary" onClick={() => onOpen('done')}>{t('bookings.coming.finished')}</Button>)
  }
  if (booking.status === 'in_progress') {
    buttons.push(<Button key="done" disabled={extraWaits || needsReceipt} onClick={() => onOpen('done')}>{t('bookings.actions.done')}</Button>)
  }
  if (canCancel(booking) && booking.status !== 'requested') {
    buttons.push(<Button key="cancel" variant="ghost" className="text-danger hover:bg-danger-tint" onClick={() => onOpen('cancel')}>{t('bookings.actions.cancel')}</Button>)
  }

  if (onProblem && (booking.status === 'paid' || booking.status === 'in_progress')) {
    buttons.push(<Button key="problem" variant="ghost" className="text-danger hover:bg-danger-tint" onClick={onProblem}>{t('problem.title')}</Button>)
  }

  const startHint = booking.status === 'paid' && booking.scheduledStart && !canStartNow(booking, now)
    ? t('bookings.actions.startFrom', { time: time(new Date(new Date(booking.scheduledStart).getTime() - startEarlyMs), language) })
    : null

  if (buttons.length === 0) return null
  return (
    <div className="mt-5 flex flex-col gap-2">
      <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-start">{buttons}</div>
      {booking.status === 'in_progress' && needsReceipt && <p className="text-[13px] font-medium text-warning">{t('receipt.first')}</p>}
      {startHint && <p className="text-[13px] text-muted">{startHint}</p>}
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
