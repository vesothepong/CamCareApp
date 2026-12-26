import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, Trash2, TriangleAlert } from 'lucide-react'
import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Label } from '@/components/ui/label'
import { Spinner } from '@/components/ui/spinner'
import { Skeleton } from '@/components/ui/states'
import { TimeSelect, timesFor } from '@/components/ui/time-select'
import { ApiError } from '@/lib/api'
import { bookingsApi, cambodiaIso, maxQuotationLines, priceValidUntil, quotationFee, type Booking, type Quotation } from '@/lib/bookings'
import { apiDate, day, money, time, time24, type Language } from '@/lib/format'

type Line = { key: number; part: boolean; description: string; price: string }

const isAhead = (ms: number) => ms > Date.now()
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

  // The last price's time, or the one the customer asked for, as long as it is still ahead.
  const [known] = useState(() => {
    const wanted = [
      last?.proposedStart ? { start: last.proposedStart, end: last.proposedEnd } : null,
      booking.scheduledStart ? { start: booking.scheduledStart, end: booking.scheduledEnd } : null,
    ]
    return wanted.find((w) => w && isAhead(new Date(w.start).getTime())) ?? null
  })
  const [choosing, setChoosing] = useState(known === null)
  const [today] = useState(() => apiDate(new Date()))
  const [date, setDate] = useState(() => apiDate(known ? new Date(known.start) : new Date(Date.now() + 864e5)))
  const [startTime, setStartTime] = useState(() => (known ? time24(known.start) : '09:00'))
  const [minutes, setMinutes] = useState(() => (known?.end ? Math.round((new Date(known.end).getTime() - new Date(known.start).getTime()) / 60_000) : 120))
  const [tried, setTried] = useState(false)

  const errors = lines.map(lineErrors)
  const amounts = lines.map((l, i) => ({ kind: l.part ? 'material' as const : 'labor' as const, amount: errors[i].price ? 0 : Number(l.price) }))
  const total = Math.round(amounts.reduce((sum, l) => sum + l.amount, 0) * 100) / 100
  const start = cambodiaIso(date, startTime)
  const startMs = new Date(start).getTime()
  const end = Number.isNaN(startMs) ? null : new Date(startMs + minutes * 60_000).toISOString()

  // Only helps the provider: if it fails, the price can still be sent.
  const check = useQuery({
    queryKey: ['quotation-check', booking.id, start, end],
    queryFn: () => bookingsApi.checkQuotation(booking.id, start, end!),
    enabled: end !== null,
    placeholderData: keepPreviousData,
    retry: false,
  })
  const fee = check.data ? quotationFee(amounts, check.data.commissionRate) : null
  const clash = !check.isPlaceholderData && check.data?.clashStart && check.data.clashEnd ? { start: check.data.clashStart, end: check.data.clashEnd } : null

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
          <div className="mt-3 grid grid-cols-2 gap-3">
            <div className="col-span-2"><Field label={t('quotation.date')} type="date" min={today} value={date} onChange={(e) => setDate(e.target.value)} /></div>
            <TimeSelect showLabel label={t('quotation.start')} value={startTime} options={timesFor(startTime)} onChange={setStartTime} />
            <Length minutes={minutes} onChange={setMinutes} />
          </div>
        )}
        {clash && (
          <p role="status" className="mt-3 flex items-start gap-2 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] font-medium text-warning">
            <TriangleAlert aria-hidden className="mt-0.5 size-4 shrink-0" />
            {t('quotation.clash', { date: day(clash.start, language), from: time(clash.start, language), to: time(clash.end, language) })}
          </p>
        )}
      </section>

      <div className="rounded-[var(--radius-control)] bg-page px-4 py-3">
        <div className="flex items-baseline justify-between gap-3">
          <span className="text-[15px] font-semibold text-ink">{t('quotation.pays', { name })}</span>
          <span className="text-[20px] font-semibold tabular-nums text-ink" aria-live="polite">{amount}</span>
        </div>
        {fee !== null && total > 0 && (
          <>
            <div className="mt-1 flex items-baseline justify-between gap-3 text-[13px] text-muted">
              <span>{t('quotation.fee', { rate: check.data!.commissionRate })}</span>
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

function Length({ minutes, onChange }: { minutes: number; onChange: (minutes: number) => void }) {
  const { t } = useTranslation()
  const id = useId()
  const options = [...new Set([60, 90, 120, 180, 240, 360, 480, minutes])].sort((a, b) => a - b)
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>{t('quotation.hours')}</Label>
      <select id={id} value={minutes} onChange={(e) => onChange(Number(e.target.value))}
        className="min-h-12 rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25">
        {options.map((m) => <option key={m} value={m}>{t('quotation.hoursValue', { h: m / 60 })}</option>)}
      </select>
    </div>
  )
}
