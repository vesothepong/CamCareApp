import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, Plus, Trash2, TriangleAlert } from 'lucide-react'
import { useId, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Field } from '@/components/ui/field'
import { TimeSelect, timesFor } from '@/components/ui/time-select'
import { Label } from '@/components/ui/label'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import {
  bookingsApi, cambodiaIso, canQuote, lineAmount, maxQuotationLines, quotationFee, type Booking, type LineKind, type Quotation,
} from '@/lib/bookings'
import { apiDate, day, money, time, type Language, time24 } from '@/lib/format'
import { cn } from '@/lib/utils'

type Line = { key: number; kind: LineKind; description: string; quantity: string; unitPrice: string }

const kinds: LineKind[] = ['labor', 'material', 'extra', 'inspection']
const twoDecimals = /^\d+(\.\d{1,2})?$/

/** Checks one line the way the backend does (QuotationLine.cs). */
export function lineErrors(line: Line) {
  const quantity = Number(line.quantity)
  const price = Number(line.unitPrice)
  return {
    description: line.description.trim().length === 0 || line.description.trim().length > 200,
    quantity: !twoDecimals.test(line.quantity.trim()) || !(quantity > 0) || quantity > 9999,
    unitPrice: !twoDecimals.test(line.unitPrice.trim()) || !(price >= 0),
  }
}

/**
 * /provider/bookings/:id/quotation: builds a quotation line by line, or a new version of the last one
 * (prefilled with it) after the customer asked for a new price.
 */
export function QuotationBuilderPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const booking = useQuery({ queryKey: ['booking', id, i18n.language], queryFn: () => bookingsApi.get(id, i18n.language) })
  const quotation = useQuery({ queryKey: ['quotation', id], queryFn: () => bookingsApi.quotation(id) })

  return (
    <div className="mx-auto max-w-3xl">
      <Link to={`/provider/bookings/${id}`} className="mb-4 inline-flex min-h-11 items-center gap-2 text-[15px] font-medium text-primary-dark hover:underline">
        <ArrowLeft aria-hidden className="size-4" />
        {t('quotation.cancel')}
      </Link>
      {booking.isPending || quotation.isPending ? (
        <Skeleton className="h-96 rounded-[var(--radius-card)]" />
      ) : booking.isError || quotation.isError ? (
        <Card><ErrorState message={(booking.error ?? quotation.error)!.message} onRetry={() => { void booking.refetch(); void quotation.refetch() }} /></Card>
      ) : !canQuote(booking.data) ? (
        <Card><ErrorState message={t(`bookings.help.${booking.data.status}`)} /></Card>
      ) : (
        <Builder booking={booking.data} previous={quotation.data} />
      )}
    </div>
  )
}

function Builder({ booking, previous }: { booking: Booking; previous: Quotation | null }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const last = previous ? [...previous.versions].sort((a, b) => b.versionNo - a.versionNo)[0] : null
  const nextNo = (last?.versionNo ?? 0) + 1
  const [nextKey, setNextKey] = useState(100)

  const [lines, setLines] = useState<Line[]>(() =>
    last
      ? last.lines.map((l, i) => ({ key: i, kind: l.kind, description: l.description, quantity: String(l.quantity), unitPrice: String(l.unitPrice) }))
      : [{ key: 0, kind: 'labor', description: booking.serviceTitle ?? '', quantity: '1', unitPrice: '' }],
  )
  const [date, setDate] = useState(() => (last?.proposedStart ?? booking.scheduledStart) ? apiDate(new Date(last?.proposedStart ?? booking.scheduledStart!)) : apiDate(new Date(Date.now() + 2 * 864e5)))
  const [startTime, setStartTime] = useState(() => {
    const from = last?.proposedStart ?? booking.scheduledStart
    return from ? time24(from) : '09:00'
  })
  const [hours, setHours] = useState(2)
  const [validDays, setValidDays] = useState(3)
  const [note, setNote] = useState(last?.note ?? '')
  const [tried, setTried] = useState(false)
  const [today] = useState(() => apiDate(new Date()))

  const valid = lines.filter((l) => !lineErrors(l).quantity && !lineErrors(l).unitPrice)
    .map((l) => ({ kind: l.kind, amount: lineAmount(Number(l.quantity), Number(l.unitPrice)) }))
  const total = useMemo(() => lines.reduce((sum, l) => sum + (lineErrors(l).quantity || lineErrors(l).unitPrice ? 0 : lineAmount(Number(l.quantity), Number(l.unitPrice))), 0), [lines])
  const allErrors = lines.map(lineErrors)
  const linesOk = allErrors.every((e) => !e.description && !e.quantity && !e.unitPrice)
  const proposedStart = cambodiaIso(date, startTime)
  const startMs = new Date(proposedStart).getTime()
  const proposedEnd = Number.isNaN(startMs) ? null : new Date(startMs + hours * 3_600_000).toISOString()
  // Only helps the provider: if it fails, the quotation can still be sent.
  const check = useQuery({
    queryKey: ['quotation-check', booking.id, proposedStart, proposedEnd],
    queryFn: () => bookingsApi.checkQuotation(booking.id, proposedStart, proposedEnd!),
    enabled: proposedEnd !== null,
    placeholderData: keepPreviousData,
    retry: false,
  })
  const fee = check.data ? quotationFee(valid, check.data.commissionRate) : null
  const clash = !check.isPlaceholderData && check.data?.clashStart && check.data.clashEnd ? { start: check.data.clashStart, end: check.data.clashEnd } : null

  const send = useMutation({
    mutationFn: () => {
      if (new Date(proposedStart).getTime() <= Date.now()) throw new ApiError(422, 'quotation.slot_past', t('quotation.errors.time'))
      return bookingsApi.sendQuotation(booking.id, {
        lines: lines.map((l) => ({ kind: l.kind, description: l.description.trim(), quantity: Number(l.quantity), unitPrice: Number(l.unitPrice) })),
        // A minute short of the full days, so the backend's "at most 14 days" holds even with a slow network.
        validUntil: new Date(Date.now() + validDays * 864e5 - 60_000).toISOString(),
        note: note.trim() || null,
        proposedStart,
        proposedEnd: new Date(new Date(proposedStart).getTime() + hours * 3_600_000).toISOString(),
      })
    },
    onSuccess: async (quotation) => {
      queryClient.setQueryData(['quotation', booking.id], quotation)
      await queryClient.invalidateQueries({ queryKey: ['booking', booking.id] })
      void queryClient.invalidateQueries({ queryKey: ['provider-bookings'] })
      navigate(`/provider/bookings/${booking.id}`, { state: { notice: t('quotation.sent') } })
    },
  })

  function update(key: number, patch: Partial<Line>) {
    setLines((all) => all.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  }

  function submit(event: React.FormEvent) {
    event.preventDefault()
    setTried(true)
    if (linesOk && total > 0) send.mutate()
  }

  const formError = send.error instanceof ApiError ? send.error.message : tried && !linesOk ? t('quotation.errors.fix') : tried && total <= 0 ? t('quotation.errors.total') : null

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-4">
      <div>
        <h1 className="text-[22px] font-semibold text-ink sm:text-[26px]">{t('quotation.builderTitle', { service: booking.serviceTitle ?? booking.code })}</h1>
        <p className="mt-1 text-[15px] text-muted">{t('quotation.builderIntro')}</p>
        <p className="mt-1 text-[14px] text-muted">{booking.otherPartyName} · {booking.code}</p>
      </div>

      <Card className="p-4 sm:p-6">
        <h2 className="mb-4 text-[17px] font-semibold text-ink">{t('quotation.lines')}</h2>
        <ol className="flex flex-col gap-3">
          {lines.map((line, index) => (
            <LineEditor key={line.key} line={line} index={index} currency={booking.currency} language={language}
              errors={tried ? allErrors[index] : null} canRemove={lines.length > 1}
              onChange={(patch) => update(line.key, patch)} onRemove={() => setLines((all) => all.filter((l) => l.key !== line.key))} />
          ))}
        </ol>
        {lines.length < maxQuotationLines && (
          <Button variant="secondary" className="mt-3 w-full sm:w-auto" onClick={() => {
            setLines((all) => [...all, { key: nextKey, kind: 'material', description: '', quantity: '1', unitPrice: '' }])
            setNextKey((k) => k + 1)
          }}>
            <Plus />{t('quotation.addLine')}
          </Button>
        )}
        <div className="mt-5 flex items-baseline justify-between gap-3 border-t border-border/70 pt-4">
          <span className="text-[16px] font-semibold text-ink">{t('quotation.total')}</span>
          <span className="text-[24px] font-semibold tabular-nums text-ink" aria-live="polite">{money(total, booking.currency, language)}</span>
        </div>
        {fee === null || total <= 0 ? (
          <p className="mt-1 text-right text-[13px] text-muted">{t('quotation.feeNote')}</p>
        ) : (
          <div className="mt-2">
            <div className="flex items-baseline justify-between gap-3 text-[14px] text-muted">
              <span>{t('quotation.fee', { rate: check.data!.commissionRate })}</span>
              <span className="tabular-nums">−{money(fee, booking.currency, language)}</span>
            </div>
            <div className="mt-1 flex items-baseline justify-between gap-3 text-[15px] font-semibold text-success">
              <span>{t('quotation.youReceive')}</span>
              <span className="tabular-nums">{money(Math.round((total - fee) * 100) / 100, booking.currency, language)}</span>
            </div>
          </div>
        )}
      </Card>

      <Card className="p-4 sm:p-6">
        <h2 className="text-[17px] font-semibold text-ink">{t('quotation.jobTime')}</h2>
        <p className="mb-4 text-[14px] text-muted">{t('quotation.jobTimeHint')}</p>
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label={t('quotation.date')} type="date" min={today} value={date} onChange={(e) => setDate(e.target.value)} />
          <TimeSelect showLabel label={t('quotation.start')} value={startTime} options={timesFor(startTime)} onChange={setStartTime} />
          <Choice label={t('quotation.hours')} value={hours} options={[1, 2, 3, 4, 6, 8]} onChange={setHours} render={(h) => t('quotation.hoursValue', { h })} />
        </div>
        {clash && (
          <p role="status" className="mt-4 flex items-start gap-2 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] font-medium text-warning">
            <TriangleAlert aria-hidden className="mt-0.5 size-4 shrink-0" />
            {t('quotation.clash', { date: day(clash.start, language), from: time(clash.start, language), to: time(clash.end, language) })}
          </p>
        )}
        <div className="mt-4">
          <Choice label={t('quotation.validFor')} value={validDays} options={[1, 3, 7, 14]} onChange={setValidDays}
            render={(n) => (n === 1 ? t('quotation.day') : t('quotation.days', { n }))} buttons />
        </div>
      </Card>

      <Card className="p-4 sm:p-6">
        <TextareaField label={t('quotation.note')} hint={t('quotation.noteHint')} value={note} maxLength={1000} count onChange={(e) => setNote(e.target.value)} />
      </Card>

      {formError && <p role="alert" className="rounded-[var(--radius-field)] bg-danger-tint px-4 py-3 text-[14px] font-medium text-danger">{formError}</p>}
      <Button type="submit" disabled={send.isPending} className="sm:min-w-56 sm:self-end">
        {send.isPending ? <Spinner /> : nextNo === 1 ? t('quotation.submit') : t('quotation.submitNew', { n: nextNo })}
      </Button>
    </form>
  )
}

function LineEditor({ line, index, currency, language, errors, canRemove, onChange, onRemove }: {
  line: Line
  index: number
  currency: string
  language: Language
  errors: ReturnType<typeof lineErrors> | null
  canRemove: boolean
  onChange: (patch: Partial<Line>) => void
  onRemove: () => void
}) {
  const { t } = useTranslation()
  const id = useId()
  const amount = errors?.quantity || errors?.unitPrice || !line.unitPrice ? null : lineAmount(Number(line.quantity), Number(line.unitPrice))
  return (
    <li className="rounded-[var(--radius-control)] border border-border/70 bg-page/60 p-3 sm:p-4" aria-label={t('quotation.line', { n: index + 1 })}>
      <div className="grid gap-3 sm:grid-cols-[13rem_1fr]">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor={`${id}-kind`}>{t('quotation.kind')}</Label>
          <select id={`${id}-kind`} value={line.kind} onChange={(e) => onChange({ kind: e.target.value as LineKind })}
            className="min-h-12 rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25">
            {kinds.map((k) => <option key={k} value={k}>{t(`quotation.kinds.${k}`)}</option>)}
          </select>
        </div>
        <Field label={t('quotation.description')} placeholder={t('quotation.descriptionPlaceholder')} maxLength={200}
          value={line.description} onChange={(e) => onChange({ description: e.target.value })}
          error={errors?.description ? t('quotation.errors.description') : null} />
      </div>
      <div className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-[8rem_10rem_1fr_auto] sm:items-end">
        <Field label={t('quotation.quantity')} inputMode="decimal" value={line.quantity} onChange={(e) => onChange({ quantity: e.target.value })}
          error={errors?.quantity ? t('quotation.errors.quantity') : null} />
        <Field label={t('quotation.unitPrice', { currency })} inputMode="decimal" placeholder="0.00" value={line.unitPrice} onChange={(e) => onChange({ unitPrice: e.target.value })}
          error={errors?.unitPrice ? t('quotation.errors.price') : null} />
        <div className="flex min-h-12 flex-col justify-end sm:items-end">
          <span className="text-[13px] text-muted">{t('quotation.amount')}</span>
          <span className="text-[16px] font-semibold tabular-nums text-ink">{amount === null ? '—' : money(amount, currency, language)}</span>
        </div>
        {canRemove && (
          <Button variant="ghost" size="icon" className="justify-self-end text-danger hover:bg-danger-tint" onClick={onRemove} aria-label={t('quotation.removeLine', { n: index + 1 })}>
            <Trash2 />
          </Button>
        )}
      </div>
    </li>
  )
}

function Choice({ label, value, options, onChange, render, buttons }: {
  label: string
  value: number
  options: number[]
  onChange: (v: number) => void
  render: (v: number) => string
  buttons?: boolean
}) {
  const id = useId()
  if (!buttons) {
    return (
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={id}>{label}</Label>
        <select id={id} value={value} onChange={(e) => onChange(Number(e.target.value))}
          className="min-h-12 rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25">
          {options.map((o) => <option key={o} value={o}>{render(o)}</option>)}
        </select>
      </div>
    )
  }
  return (
    <fieldset className="min-w-0">
      <legend className="mb-1.5 text-[13px] font-medium text-ink">{label}</legend>
      <div className="flex flex-wrap gap-2">
        {options.map((o) => (
          <Button key={o} size="sm" variant={value === o ? 'primary' : 'secondary'} aria-pressed={value === o}
            className={cn('min-h-11 min-w-20 flex-1 sm:flex-none')} onClick={() => onChange(o)}>
            {render(o)}
          </Button>
        ))}
      </div>
    </fieldset>
  )
}
