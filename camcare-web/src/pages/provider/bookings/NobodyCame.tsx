import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ShieldAlert } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ProofPhoto } from '@/components/ui/proof-photo'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import type { Booking } from '@/lib/bookings'
import { money, shortDay, time, type Language } from '@/lib/format'
import { moneyApi, type BookingMoney } from '@/lib/money'
import { maxProblemText, minProblemText } from '@/lib/problem'
import { moneyKey } from './MoneyPanel'
import { PhotoInput, type PickedPhoto } from './PhotoInput'

/** The customer says that nobody came. The provider has 2 hours to say if that is right; without an answer the money goes back. */
export function NobodyCameCard({ booking, money: data, language }: { booking: Booking; money: BookingMoney; language: Language }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const d = data.dispute!
  const name = booking.otherPartyName ?? t('bookings.theCustomer')
  const [step, setStep] = useState<'came' | 'not' | null>(null)
  const [text, setText] = useState('')
  const [photo, setPhoto] = useState<PickedPhoto | null>(null)
  const [photoBad, setPhotoBad] = useState(false)
  const [tried, setTried] = useState(false)
  const tooShort = text.trim().length < minProblemText
  const send = useMutation({
    mutationFn: (came: boolean) => moneyApi.answerNobodyCame(booking.id, came, came ? text.trim() : '', came ? photo?.blob ?? null : null),
    onSuccess: (updated) => {
      queryClient.setQueryData(moneyKey(booking.id), updated)
      for (const key of [['booking', booking.id], ['provider-bookings'], ['payouts'], ['provider-record']]) void queryClient.invalidateQueries({ queryKey: key })
    },
  })
  const waiting = d.isOpen && !d.providerResponse
  const refund = d.isOpen ? d.refundIfAgreed ?? data.paidAmount ?? 0 : d.refundAmount ?? 0
  const amounts = { name, refund: money(refund, data.currency, language), keeps: money((booking.total ?? refund) - refund, data.currency, language) }

  return (
    <Card className={waiting ? 'border-danger/40 p-5 sm:p-6' : 'p-5 sm:p-6'}>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><ShieldAlert aria-hidden className="size-5 shrink-0 text-danger" />{t('nobodyCame.title', { name })}</h2>
        <StatusPill kind={d.isOpen ? 'problem' : 'ended'}>{t(waiting ? 'nobodyCame.answer' : d.isOpen ? 'money.disputeOpen' : 'money.disputeClosed')}</StatusPill>
      </div>

      {waiting && (
        <>
          <p className="mt-3 text-[15px] text-ink">{t('nobodyCame.body', { ...amounts, time: d.answerBy ? `${shortDay(d.answerBy, language)}, ${time(d.answerBy, language)}` : '' })}</p>
          {step === null && (
            <div className="mt-4 flex flex-col gap-2 sm:flex-row">
              <Button onClick={() => setStep('came')}>{t('nobodyCame.came')}</Button>
              <Button variant="ghost" className="text-danger hover:bg-danger-tint" onClick={() => setStep('not')}>{t('nobodyCame.didnt')}</Button>
            </div>
          )}
          {step === 'came' && (
            <form noValidate className="mt-4 flex flex-col gap-4" onSubmit={(e) => { e.preventDefault(); setTried(true); if (!tooShort) send.mutate(true) }}>
              <TextareaField label={t('problem.text')} hint={t('nobodyCame.textHint', { name })} value={text} maxLength={maxProblemText} rows={3} autoFocus
                onChange={(e) => setText(e.target.value)} error={tried && tooShort ? t('problem.textShort') : null} />
              <div>
                <PhotoInput photo={photo} onPhoto={setPhoto} bad={photoBad} onBad={setPhotoBad} />
                <p className="mt-1.5 text-[13px] text-muted">{t('nobodyCame.photoHint')}</p>
              </div>
              <Choices back={() => setStep(null)}><Button type="submit" disabled={send.isPending}>{send.isPending ? <Spinner /> : t('nobodyCame.send')}</Button></Choices>
            </form>
          )}
          {step === 'not' && (
            <div className="mt-4 flex flex-col gap-3 rounded-[var(--radius-field)] bg-danger-tint px-4 py-3">
              <p className="text-[15px] font-medium text-ink">{t('nobodyCame.sure', amounts)}</p>
              <Choices back={() => setStep(null)}><Button variant="danger" disabled={send.isPending} onClick={() => send.mutate(false)}>{send.isPending ? <Spinner /> : t('problem.sendCantDo')}</Button></Choices>
            </div>
          )}
          {send.error && <p role="alert" className="mt-3 text-[14px] font-medium text-danger">{send.error.message}</p>}
        </>
      )}

      {d.providerResponse && (
        <div className="mt-3 rounded-[var(--radius-field)] bg-page px-4 py-3">
          <h3 className="text-[13px] font-medium text-muted">{t('money.yourAnswer')}</h3>
          <p className="text-[15px] break-words text-ink">{d.providerResponse}</p>
          {d.providerPhotoUrl && <ProofPhoto url={d.providerPhotoUrl} label={t('problem.yourPhoto')} />}
        </div>
      )}
      {d.isOpen && d.providerResponse && <p className="mt-3 text-[14px] text-ink">{t('problem.camcareDecides')}</p>}
      {!d.isOpen && (
        <div className="mt-3 rounded-[var(--radius-field)] bg-primary-tint/60 px-4 py-3">
          <p className="text-[15px] font-semibold text-ink">
            {d.decision === 'release' ? t('nobodyCame.released') : d.fault === 'provider' ? t(d.providerResponse ? 'nobodyCame.decided' : 'nobodyCame.closed', amounts) : t(`problem.decided.${d.fault ?? 'nobody'}`, amounts)}
          </p>
          {d.adminNote && <p className="mt-1 text-[14px] text-ink">{d.adminNote}</p>}
        </div>
      )}
    </Card>
  )
}

function Choices({ back, children }: { back: () => void; children: React.ReactNode }) {
  const { t } = useTranslation()
  return <div className="flex flex-col gap-2 sm:flex-row">{children}<Button type="button" variant="secondary" onClick={back}>{t('common.back')}</Button></div>
}
