import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { Skeleton } from '@/components/ui/states'
import { ApiError } from '@/lib/api'
import { bookingsApi, maxQuotationLines, priceValidUntil, quotationFee, type Booking, type Quotation } from '@/lib/bookings'
import { day, money, time, type Language } from '@/lib/format'
import { ClashNote, isAhead, JobTimeFields, useJobTime } from './JobTime'

type Line = { key: number; part: boolean; description: string; price: string }

const twoDecimals = /^\d+(\.\d{1,2})?$/

/** Checks one line the way the backend does (QuotationLine.cs). */
export function lineErrors(line: Pick<Line, 'description' | 'price'>) {
  const text = line.description.trim()
  return { description: text.length === 0 || text.length > 200, price: !twoDecimals.test(line.price.trim()) }
}

/** The price for a request, over the chat or the booking page. The last price is filled in when there is one. */
export function SendPriceDialog({ booking, open, onOpenChange, onSent }: {
  booking: Booking
  open: boolean
  onOpenChange: (open: boolean) => void
  onSent: () => void
}) {
  const { t } = useTranslation()
  const name = booking.otherPartyName ?? t('bookings.theCustomer')
  const quotation = useQuery({ queryKey: ['quotation', booking.id], queryFn: () => bookingsApi.quotation(booking.id), enabled: open })
  return (
    <Dialog open={open} onOpenChange={onOpenChange} title={t('quotation.formTitle', { name })} description={t('quotation.formBody', { name })}>
      {quotation.isPending ? <Skeleton className="h-72 rounded-[var(--radius-control)]" />
        : <PriceForm booking={booking} name={name} previous={quotation.data ?? null} onSent={onSent} />}
    </Dialog>
  )
}

function PriceForm({ booking, name, previous, onSent }: { booking: Booking; name: string; previous: Quotation | null; onSent: () => void }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const queryClient = useQueryClient()
  const last = previous ? [...previous.versions].sort((a, b) => b.versionNo - a.versionNo)[0] : null
  const [lines, setLines] = useState<Line[]>(() => last
    ? last.lines.map((l, i) => ({ key: i, part: l.kind === 'material', description: l.description, price: String(l.amount) }))
    : [{ key: 0, part: false, description: booking.serviceTitle ?? '', price: '' }])
  const [nextKey, setNextKey] = useState(100)

  const job = useJobTime(booking, last)
  const { start, startMs, end, clash } = job
  const [choosing, setChoosing] = useState(job.known === null)
  const [tried, setTried] = useState(false)

  const errors = lines.map(lineErrors)
  const amounts = lines.map((l, i) => ({ kind: l.part ? 'material' as const : 'labor' as const, amount: errors[i].price ? 0 : Number(l.price) }))
  const total = Math.round(amounts.reduce((sum, l) => sum + l.amount, 0) * 100) / 100
  const fee = job.commissionRate !== null ? quotationFee(amounts, job.commissionRate) : null

  const send = useMutation({
    mutationFn: () => {
      if (end === null || !isAhead(startMs)) throw new ApiError(422, 'quotation.slot_past', t('quotation.errors.time'))
      return bookingsApi.sendQuotation(booking.id, {
        lines: lines.map((l) => ({ kind: l.part ? 'material' as const : 'labor' as const, description: l.description.trim(), quantity: 1, unitPrice: Number(l.price) })),
        validUntil: priceValidUntil(startMs),
        note: null,
        proposedStart: start,
        proposedEnd: end,
      })
    },
    onSuccess: (quotation) => {
      queryClient.setQueryData(['quotation', booking.id], quotation)
      void queryClient.invalidateQueries({ queryKey: ['booking', booking.id] })
      void queryClient.invalidateQueries({ queryKey: ['provider-bookings'] })
      onSent()
    },
  })

  const update = (key: number, patch: Partial<Line>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  function add(part: boolean) {
    setLines((all) => [...all, { key: nextKey, part, description: '', price: '' }])
    setNextKey((k) => k + 1)
  }

  const linesOk = errors.every((e) => !e.description && !e.price)
  function submit(event: React.FormEvent) {
    event.preventDefault()
    setTried(true)
    if (linesOk && total > 0) send.mutate()
  }

  const formError = send.error ? send.error.message : tried && !linesOk ? t('quotation.errors.fix') : tried && total <= 0 ? t('quotation.errors.total') : null
  const amount = money(total, booking.currency, language)
  const group = (part: boolean) => lines.map((line, i) => ({ line, error: errors[i] })).filter((x) => x.line.part === part)

  const rows = (part: boolean) => group(part).map(({ line, error }, i, all) => (
    <LineRow key={line.key} line={line} currency={booking.currency} errors={tried ? error : null}
      label={t(part ? 'quotation.partLine' : 'quotation.workLine', { n: i + 1 })}
      onChange={(patch) => update(line.key, patch)}
      onRemove={part || all.length > 1 ? () => setLines((ls) => ls.filter((l) => l.key !== line.key)) : undefined} />
  ))
  const adder = (part: boolean, label: string) => lines.length < maxQuotationLines && (
    <Button variant="ghost" size="sm" className="-ml-3 mt-1 min-h-11 text-primary-dark" onClick={() => add(part)}><Plus aria-hidden />{label}</Button>
  )

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-5">
      <section aria-labelledby="price-work">
        <h3 id="price-work" className="mb-2 text-[15px] font-semibold text-ink">{t('quotation.work')}</h3>
        <ol className="flex flex-col gap-3">{rows(false)}</ol>
        {adder(false, t('quotation.addWork'))}
      </section>

      <section aria-labelledby="price-parts" className="border-t border-border/60 pt-4">
        <h3 id="price-parts" className="text-[15px] font-semibold text-ink">{t('quotation.parts')}</h3>
        <p className="mb-2 text-[13px] text-muted">{t('quotation.partsHint')}</p>
        <ol className="flex flex-col gap-3">{rows(true)}</ol>
        {adder(true, t('quotation.addPart'))}
      </section>

      <section aria-labelledby="price-time" className="border-t border-border/60 pt-4">
        <div className="flex items-start justify-between gap-3">
          <div>
            <h3 id="price-time" className="text-[15px] font-semibold text-ink">{t('quotation.jobTime')}</h3>
            {choosing ? <p className="text-[13px] text-muted">{t('quotation.jobTimeHint')}</p>
              : end && <p className="text-[15px] text-ink">{day(start, language)}, {time(start, language)}–{time(end, language)}</p>}
          </div>
          {!choosing && <Button variant="ghost" size="sm" className="-mr-3 min-h-11 text-primary-dark" onClick={() => setChoosing(true)}>{t('quotation.changeTime')}</Button>}
        </div>
        {choosing && (
          <div className="mt-3"><JobTimeFields value={job} /></div>
        )}
        <ClashNote clash={clash} language={language} className="mt-3" />
      </section>

      <div className="rounded-[var(--radius-control)] bg-page px-4 py-3">
        <div className="flex items-baseline justify-between gap-3">
          <span className="text-[15px] font-semibold text-ink">{t('quotation.pays', { name })}</span>
          <span className="text-[20px] font-semibold tabular-nums text-ink" aria-live="polite">{amount}</span>
        </div>
        {fee !== null && total > 0 && (
          <>
            <div className="mt-1 flex items-baseline justify-between gap-3 text-[13px] text-muted">
              <span>{t('quotation.fee', { rate: job.commissionRate })}</span>
              <span className="tabular-nums">−{money(fee, booking.currency, language)}</span>
            </div>
            <div className="mt-1 flex items-baseline justify-between gap-3 text-[15px] font-semibold text-success">
              <span>{t('quotation.youReceive')}</span>
              <span className="tabular-nums">{money(Math.round((total - fee) * 100) / 100, booking.currency, language)}</span>
            </div>
          </>
        )}
      </div>

      <div className="sticky bottom-0 -mx-5 -mb-3 flex flex-col gap-2.5 border-t border-border/60 bg-surface px-5 py-4">
        {formError && <p role="alert" className="text-[14px] font-medium text-danger">{formError}</p>}
        {total > 0 && <p className="text-[13px] text-muted">{t('quotation.promise', { amount })}</p>}
        <Button type="submit" disabled={send.isPending || clash !== null} className="w-full">
          {send.isPending ? <Spinner /> : total > 0 ? t('quotation.send', { amount, name }) : t('quotation.sendEmpty')}
        </Button>
      </div>
    </form>
  )
}

function LineRow({ line, label, currency, errors, onChange, onRemove }: {
  line: Line
  label: string
  currency: string
  errors: ReturnType<typeof lineErrors> | null
  onChange: (patch: Partial<Line>) => void
  onRemove?: () => void
}) {
  const { t } = useTranslation()
  return (
    <li aria-label={label} className="grid grid-cols-[1fr_6.5rem_auto] items-start gap-2">
      <Field label={t(line.part ? 'quotation.whatPart' : 'quotation.what')} maxLength={200} value={line.description}
        onChange={(e) => onChange({ description: e.target.value })} error={errors?.description ? t('quotation.errors.description') : null} />
      <Field label={t('quotation.price', { currency })} inputMode="decimal" placeholder="0.00" value={line.price}
        onChange={(e) => onChange({ price: e.target.value })} error={errors?.price ? t('quotation.errors.price') : null} />
      {onRemove && (
        <Button variant="ghost" size="icon" className="mt-6 text-danger hover:bg-danger-tint" onClick={onRemove} aria-label={t('quotation.remove', { line: label })}>
          <Trash2 aria-hidden />
        </Button>
      )}
    </li>
  )
}
