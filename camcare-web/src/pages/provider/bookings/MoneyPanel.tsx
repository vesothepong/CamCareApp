import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ShieldAlert, Undo2 } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ProofPhoto } from '@/components/ui/proof-photo'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import type { Booking } from '@/lib/bookings'
import { money, shortDay, time, type Language } from '@/lib/format'
import { moneyApi, type BookingMoney } from '@/lib/money'
import { NobodyCameCard } from './NobodyCame'

export const moneyKey = (bookingId: string) => ['booking-money', bookingId] as const

/** Statuses where a payment may exist, so the money panel is worth loading. */
const paidStatuses = ['paid', 'in_progress', 'awaiting_confirmation', 'completed', 'cancelled', 'disputed', 'refunded']

export function useBookingMoney(booking: Booking) {
  return useQuery({
    queryKey: moneyKey(booking.id),
    queryFn: () => moneyApi.forBooking(booking.id),
    enabled: paidStatuses.includes(booking.status),
    // During the job the customer may pay for more parts; after the job's time they may say that nobody came; while a
    // problem is open they may answer, or CamCare decide.
    refetchInterval: (query) => (['paid', 'in_progress', 'disputed'].includes(booking.status) || query.state.data?.dispute?.isOpen ? 30_000 : false),
  })
}

/**
 * For the provider: a problem that was reported (the customer's, with a box to give their side once, or their own), a mark
 * on their record, and any refund made on the booking. Shows nothing for a booking with none of these.
 */
export function MoneyPanel({ booking, money: data, language }: { booking: Booking; money: BookingMoney | undefined; language: Language }) {
  const { t } = useTranslation()
  if (!data || (!data.dispute && data.refunds.length === 0 && !data.marked)) return null

  return (
    <section aria-label={t('money.title')} className="flex flex-col gap-3">
      {data.dispute && (data.dispute.kind === 'nobody_came' ? <NobodyCameCard booking={booking} money={data} language={language} /> : data.dispute.kind ? <OwnReportCard booking={booking} money={data} language={language} /> : <DisputeCard booking={booking} money={data} language={language} />)}
      {data.marked && <p className="rounded-[var(--radius-field)] bg-warning-tint px-4 py-3 text-[14px] font-medium text-warning">{t('problem.marked')}</p>}
      {data.refunds.length > 0 && (
        <Card className="p-5 sm:p-6">
          <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><Undo2 aria-hidden className="size-5 text-primary" />{t('money.refundsTitle')}</h2>
          <ul className="mt-2 divide-y divide-border/60">
            {data.refunds.map((r) => (
              <li key={r.id} className="flex flex-wrap items-center justify-between gap-2 py-2.5">
                <div>
                  <p className="text-[15px] font-semibold text-ink tabular-nums">{money(r.amount, r.currency, language)}</p>
                  <p className="text-[13px] text-muted">
                    {r.state === 'sent' && r.sentAt ? t('money.refundSentOn', { day: shortDay(r.sentAt, language) }) : t('money.refundPending')}
                  </p>
                </div>
                <StatusPill kind={r.state === 'sent' ? 'done' : 'waiting'}>{t(`money.refundState.${r.state}`)}</StatusPill>
              </li>
            ))}
          </ul>
          <p className="mt-2 text-[13px] text-muted">{t('money.refundProviderNote')}</p>
        </Card>
      )}
    </section>
  )
}

/** What the provider reported, what the customer answered, and how it ended. */
function OwnReportCard({ booking, money: data, language }: { booking: Booking; money: BookingMoney; language: Language }) {
  const { t } = useTranslation()
  const d = data.dispute!
  const name = booking.otherPartyName ?? t('bookings.theCustomer')
  const waiting = d.isOpen && d.customerAgreed == null && !!d.answerBy && new Date(d.answerBy) > new Date()
  const refund = d.refundAmount ?? 0
  const amounts = { name, refund: money(refund, data.currency, language), keeps: money((booking.total ?? refund) - refund, data.currency, language) }

  return (
    <Card className="p-5 sm:p-6">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><ShieldAlert aria-hidden className="size-5 text-warning" />{t('problem.yourReport')}</h2>
        <StatusPill kind={waiting ? 'waiting' : d.isOpen ? 'problem' : 'ended'}>{t(waiting ? 'problem.waiting' : d.isOpen ? 'money.disputeOpen' : 'money.disputeClosed')}</StatusPill>
      </div>
      <div className="mt-3 rounded-[var(--radius-field)] bg-page px-4 py-3">
        <h3 className="text-[15px] font-medium text-ink">{t(`problem.kind.${d.kind!}`)}</h3>
        <p className="text-[15px] break-words text-ink">{d.reason}</p>
        {d.providerPhotoUrl && <ProofPhoto url={d.providerPhotoUrl} label={t('problem.yourPhoto')} />}
      </div>
      {d.customerResponse && (
        <div className="mt-3 rounded-[var(--radius-field)] bg-page px-4 py-3">
          <h3 className="text-[15px] font-medium text-ink">{t('problem.notAgreed', { name })}</h3>
          <p className="text-[15px] break-words text-ink">{d.customerResponse}</p>
          {d.customerPhotoUrl && <ProofPhoto url={d.customerPhotoUrl} label={t('problem.theirPhoto', { name })} />}
        </div>
      )}
      {d.isOpen ? (
        <p className="mt-3 text-[14px] text-ink">{waiting ? t('problem.askedUntil', { name, time: `${shortDay(d.answerBy!, language)}, ${time(d.answerBy!, language)}` }) : t('problem.camcareDecides')}</p>
      ) : d.fault && (
        <div className="mt-3 rounded-[var(--radius-field)] bg-primary-tint/60 px-4 py-3">
          <p className="text-[15px] font-semibold text-ink">{t(`problem.${d.customerAgreed ? 'agreed' : 'decided'}.${d.fault}`, amounts)}</p>
          {d.adminNote && <p className="mt-1 text-[14px] text-ink">{d.adminNote}</p>}
        </div>
      )}
    </Card>
  )
}

function DisputeCard({ booking, money: data, language }: { booking: Booking; money: BookingMoney; language: Language }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const dispute = data.dispute!
  const [answer, setAnswer] = useState('')
  const [tried, setTried] = useState(false)
  const respond = useMutation({
    mutationFn: () => moneyApi.respond(booking.id, answer.trim()),
    onSuccess: (updated) => queryClient.setQueryData(moneyKey(booking.id), updated),
  })
  const tooShort = answer.trim().length < 10
  const serverError = respond.error instanceof ApiError ? respond.error.message : null

  return (
    <Card className="border-danger/40 p-5 sm:p-6">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><ShieldAlert aria-hidden className="size-5 text-danger" />{t(dispute.automatic ? 'money.checkTitle' : 'money.disputeTitle')}</h2>
        <StatusPill kind={dispute.isOpen ? 'problem' : 'ended'}>{t(dispute.isOpen ? 'money.disputeOpen' : 'money.disputeClosed')}</StatusPill>
      </div>
      {dispute.automatic ? <p className="mt-3 text-[15px] text-ink">{t('money.checkBody')}</p> : (
        <>
          <p className="mt-1 text-[13px] text-muted">{t('money.reportedOn', { day: shortDay(dispute.createdAt, language) })}</p>
          <blockquote className="mt-3 rounded-[var(--radius-field)] bg-page px-4 py-3 text-[15px] text-ink">{dispute.reason}</blockquote>
        </>
      )}

      {dispute.providerResponse ? (
        <div className="mt-3">
          <h3 className="text-[13px] font-medium text-muted">{t('money.yourAnswer')}</h3>
          <p className="text-[15px] text-ink">{dispute.providerResponse}</p>
        </div>
      ) : dispute.isOpen ? (
        <div className="mt-4 flex flex-col gap-2">
          <TextareaField
            label={t('money.answerLabel')}
            hint={t('money.answerHint')}
            value={answer}
            maxLength={2000}
            count
            onChange={(e) => setAnswer(e.target.value)}
            error={(tried && tooShort ? t('money.answerTooShort') : null) ?? serverError}
          />
          <div>
            <Button disabled={respond.isPending} onClick={() => { setTried(true); if (!tooShort) respond.mutate() }}>
              {respond.isPending ? <Spinner /> : t('money.sendAnswer')}
            </Button>
          </div>
        </div>
      ) : null}

      {!dispute.isOpen && dispute.decision && (
        <div className="mt-4 rounded-[var(--radius-field)] bg-primary-tint/60 px-4 py-3">
          <p className="text-[15px] font-semibold text-ink">
            {t(`money.decision.${dispute.decision}`, { amount: money(dispute.refundAmount ?? 0, data.currency, language) })}
          </p>
          {dispute.adminNote && <p className="mt-1 text-[14px] text-ink">{dispute.adminNote}</p>}
        </div>
      )}
      {dispute.isOpen && <p className="mt-3 text-[13px] text-muted">{t('money.disputeHeld')}</p>}
    </Card>
  )
}
