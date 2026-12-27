import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Wrench } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill, type PillKind } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import { quotationFee, type Booking } from '@/lib/bookings'
import { canAskExtra, extraWorkApi, maxDescription, minDescription, waitingExtra, type ExtraWork, type ExtraWorkList, type ExtraWorkStatus } from '@/lib/extraWork'
import { money, type Language } from '@/lib/format'

const extraWorkKey = (bookingId: string) => ['extra-work', bookingId] as const
const askable = 'in_progress'
const pills: Record<ExtraWorkStatus, PillKind> = { asked: 'waiting', paid: 'done', declined: 'ended', withdrawn: 'ended' }
const twoDecimals = /^\d+(\.\d{1,2})?$/

/** The job's extras. While one waits for the customer it asks again every few seconds, so the provider sees the answer. */
export function useExtraWork(booking: Booking) {
  return useQuery({
    queryKey: extraWorkKey(booking.id),
    queryFn: () => extraWorkApi.list(booking.id),
    enabled: ['in_progress', 'awaiting_confirmation', 'completed', 'disputed', 'refunded'].includes(booking.status),
    refetchInterval: (query) => (waitingExtra(query.state.data) ? 5000 : false),
  })
}

/** During the job: ask for extra work, and see what the customer answered. Afterwards only what was asked. */
export function ExtraWorkPanel({ booking, list, name, language }: { booking: Booking; list: ExtraWorkList; name: string; language: Language }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [asking, setAsking] = useState(false)
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: extraWorkKey(booking.id) })
    void queryClient.invalidateQueries({ queryKey: ['booking', booking.id] })
  }
  const withdraw = useMutation({ mutationFn: (id: string) => extraWorkApi.withdraw(id), onSettled: refresh })
  // A paid extra changes the job's total, so the page reads the booking again.
  const paid = list.items.filter((e) => e.status === 'paid').length
  useEffect(() => {
    if (paid > 0) void queryClient.invalidateQueries({ queryKey: ['booking', booking.id] })
  }, [paid, booking.id, queryClient])

  const working = booking.status === askable
  if (!working && list.items.length === 0) return null
  const waiting = waitingExtra(list)

  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><Wrench aria-hidden className="size-5 text-primary" />{t('extra.title')}</h2>
      {list.items.length > 0 && (
        <ul className="mt-2 divide-y divide-border/60">
          {list.items.map((e) => (
            <li key={e.id} className="py-3">
              <div className="flex items-start justify-between gap-3">
                <p className="min-w-0 break-words text-[15px] text-ink">{e.description}</p>
                <span className="text-[15px] font-semibold tabular-nums text-ink">{money(e.amount, e.currency, language)}</span>
              </div>
              <div className="mt-1.5"><StatusPill kind={pills[e.status]}>{t(`extra.states.${e.status}`, { name })}</StatusPill></div>
            </li>
          ))}
        </ul>
      )}
      {waiting && (
        <div className="mt-1 flex flex-col items-start gap-2">
          <p className="text-[14px] font-medium text-warning">{t('extra.waitFirst', { name })}</p>
          {withdraw.error && <p role="alert" className="text-[14px] font-medium text-danger">{withdraw.error.message}</p>}
          <Button variant="secondary" disabled={withdraw.isPending} onClick={() => withdraw.mutate(waiting.id)}>{withdraw.isPending ? <Spinner /> : t('extra.takeBack')}</Button>
        </div>
      )}
      {working && canAskExtra(list) && (
        <>
          <p className="mt-1 text-[14px] text-muted">{t('extra.intro', { name })}</p>
          <Button variant="secondary" className="mt-3" onClick={() => setAsking(true)}>{t('extra.ask')}</Button>
        </>
      )}
      <Dialog open={asking} onOpenChange={setAsking} title={t('extra.formTitle')} description={t('extra.formBody')}>
        <AskForm booking={booking} name={name} rate={list.commissionRate} language={language} onSent={() => { setAsking(false); refresh() }} />
      </Dialog>
    </Card>
  )
}

function AskForm({ booking, name, rate, language, onSent }: { booking: Booking; name: string; rate: number | null; language: Language; onSent: (extra: ExtraWork) => void }) {
  const { t } = useTranslation()
  const [description, setDescription] = useState('')
  const [labor, setLabor] = useState('')
  const [parts, setParts] = useState('')
  const [tried, setTried] = useState(false)

  const amountOf = (text: string) => (text.trim() === '' ? 0 : twoDecimals.test(text.trim()) ? Number(text) : null)
  const work = amountOf(labor)
  const bought = amountOf(parts)
  const total = Math.round(((work ?? 0) + (bought ?? 0)) * 100) / 100
  const words = description.trim().length
  const ok = words >= minDescription && words <= maxDescription && work !== null && bought !== null && total > 0
  const fee = rate === null ? null : quotationFee([{ kind: 'labor', amount: work ?? 0 }], rate)
  const send = useMutation({ mutationFn: () => extraWorkApi.ask(booking.id, { description: description.trim(), labor: work!, parts: bought! }), onSuccess: onSent })

  const priceError = (value: number | null) => (tried && value === null ? t('quotation.errors.price') : null)
  const amount = money(total, booking.currency, language)
  return (
    <form noValidate className="flex flex-col gap-4" onSubmit={(e) => { e.preventDefault(); setTried(true); if (ok) send.mutate() }}>
      <TextareaField label={t('extra.what')} placeholder={t('extra.whatExample')} maxLength={maxDescription} value={description}
        onChange={(e) => setDescription(e.target.value)} error={tried && words < minDescription ? t('extra.errors.what') : null} />
      <div className="grid grid-cols-2 gap-3">
        <Field label={t('extra.work', { currency: booking.currency })} inputMode="decimal" placeholder="0.00" value={labor} onChange={(e) => setLabor(e.target.value)} error={priceError(work)} />
        <Field label={t('extra.parts', { currency: booking.currency })} inputMode="decimal" placeholder="0.00" value={parts} onChange={(e) => setParts(e.target.value)} error={priceError(bought)} />
      </div>
      {total > 0 && (
        <div className="rounded-[var(--radius-control)] bg-page px-4 py-3">
          <p className="flex items-baseline justify-between gap-3 text-[15px] font-semibold text-ink"><span>{t('quotation.pays', { name })}</span><span className="text-[20px] tabular-nums">{amount}</span></p>
          {fee !== null && <p className="mt-1 flex items-baseline justify-between gap-3 text-[15px] font-semibold text-success"><span>{t('quotation.youReceive')}</span><span className="tabular-nums">{money(Math.round((total - fee) * 100) / 100, booking.currency, language)}</span></p>}
        </div>
      )}
      {send.error && <p role="alert" className="text-[14px] font-medium text-danger">{send.error.message}</p>}
      {tried && !send.error && work !== null && bought !== null && total <= 0 && <p role="alert" className="text-[14px] font-medium text-danger">{t('quotation.errors.total')}</p>}
      <p className="text-[13px] text-muted">{t('extra.rule', { name })}</p>
      <Button type="submit" disabled={send.isPending} className="w-full">{send.isPending ? <Spinner /> : total > 0 ? t('extra.send', { name, amount }) : t('extra.sendEmpty')}</Button>
    </form>
  )
}
