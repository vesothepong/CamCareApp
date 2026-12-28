import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { ChevronDown, TriangleAlert } from 'lucide-react'
import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Field } from '@/components/ui/field'
import { Label } from '@/components/ui/label'
import { TimeSelect, timesFor } from '@/components/ui/time-select'
import { bookingsApi, cambodiaIso, type Booking, type QuotationVersion } from '@/lib/bookings'
import { apiDate, day, time, time24, type Language } from '@/lib/format'

export const isAhead = (ms: number) => ms > Date.now()

/** The time a price is for: the last price's, or the one the customer asked for, as long as it is still ahead. */
export function useJobTime(booking: Booking, last: QuotationVersion | null) {
  const [known] = useState(() => {
    const wanted = [
      last?.proposedStart ? { start: last.proposedStart, end: last.proposedEnd } : null,
      booking.scheduledStart ? { start: booking.scheduledStart, end: booking.scheduledEnd } : null,
    ]
    return wanted.find((w) => w && isAhead(new Date(w.start).getTime())) ?? null
  })
  const [date, setDate] = useState(() => apiDate(known ? new Date(known.start) : new Date(Date.now() + 864e5)))
  const [startTime, setStartTime] = useState(() => (known ? time24(known.start) : '09:00'))
  const [minutes, setMinutes] = useState(() => (known?.end ? Math.round((new Date(known.end).getTime() - new Date(known.start).getTime()) / 60_000) : 120))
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
  const clash = !check.isPlaceholderData && check.data?.clashStart && check.data.clashEnd ? { start: check.data.clashStart, end: check.data.clashEnd } : null

  return { known, date, setDate, startTime, setStartTime, minutes, setMinutes, start, startMs, end, clash, commissionRate: check.data?.commissionRate ?? null }
}

export type JobTime = ReturnType<typeof useJobTime>

/** Date, start and length of the job. */
export function JobTimeFields({ value }: { value: JobTime }) {
  const { t } = useTranslation()
  const [today] = useState(() => apiDate(new Date()))
  return (
    <div className="grid grid-cols-2 gap-3">
      <div className="col-span-2"><Field label={t('quotation.date')} type="date" min={today} value={value.date} onChange={(e) => value.setDate(e.target.value)} /></div>
      <TimeSelect showLabel label={t('quotation.start')} value={value.startTime} options={timesFor(value.startTime)} onChange={value.setStartTime} />
      <Length minutes={value.minutes} onChange={value.setMinutes} />
    </div>
  )
}

/** Another job of the provider is at that time. */
export function ClashNote({ clash, language, className = '' }: { clash: JobTime['clash']; language: Language; className?: string }) {
  const { t } = useTranslation()
  if (!clash) return null
  return (
    <p role="status" className={`flex items-start gap-2 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] font-medium text-warning ${className}`}>
      <TriangleAlert aria-hidden className="mt-0.5 size-4 shrink-0" />
      {t('quotation.clash', { date: day(clash.start, language), from: time(clash.start, language), to: time(clash.end, language) })}
    </p>
  )
}

function Length({ minutes, onChange }: { minutes: number; onChange: (minutes: number) => void }) {
  const { t } = useTranslation()
  const id = useId()
  const options = [...new Set([60, 90, 120, 180, 240, 360, 480, minutes])].sort((a, b) => a - b)
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>{t('quotation.hours')}</Label>
      <div className="relative">
        <select id={id} value={minutes} onChange={(e) => onChange(Number(e.target.value))}
          className="min-h-12 w-full appearance-none rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface pl-3 pr-9 text-[15px] text-ink tabular-nums focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25">
          {options.map((m) => <option key={m} value={m}>{t('quotation.hoursValue', { h: m / 60 })}</option>)}
        </select>
        <ChevronDown aria-hidden className="pointer-events-none absolute right-3 top-1/2 size-4 -translate-y-1/2 text-muted" />
      </div>
    </div>
  )
}
