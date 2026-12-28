import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Dialog } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { ApiError } from '@/lib/api'
import { bookingsApi, priceValidUntil, type Booking, type QuotationVersion } from '@/lib/bookings'
import { day, money, time, type Language } from '@/lib/format'
import { ClashNote, isAhead, JobTimeFields, useJobTime } from './JobTime'

/** Another time for the price that waits for the customer. The price stays, and the customer sees the new time large. */
export function ChangeTimeDialog({ booking, open, onOpenChange, onSent }: {
  booking: Booking
  open: boolean
  onOpenChange: (open: boolean) => void
  onSent: () => void
}) {
  const { t } = useTranslation()
  const name = booking.otherPartyName ?? t('bookings.theCustomer')
  const quotation = useQuery({ queryKey: ['quotation', booking.id], queryFn: () => bookingsApi.quotation(booking.id), enabled: open })
  const last = quotation.data ? [...quotation.data.versions].sort((a, b) => b.versionNo - a.versionNo)[0] : null
  return (
    <Dialog open={open} onOpenChange={onOpenChange} title={t('newTime.formTitle')} description={t('newTime.formBody', { name })}>
      {quotation.isPending ? <Skeleton className="h-56 rounded-[var(--radius-control)]" />
        : last ? <TimeForm booking={booking} name={name} last={last} onSent={onSent} />
        : <ErrorState message={quotation.error?.message ?? t('newTime.noPrice')} onRetry={() => void quotation.refetch()} />}
    </Dialog>
  )
}

function TimeForm({ booking, name, last, onSent }: { booking: Booking; name: string; last: QuotationVersion; onSent: () => void }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const queryClient = useQueryClient()
  const job = useJobTime(booking, last)
  const [tried, setTried] = useState(false)
  const now = last.proposedStart
  const same = now !== null && new Date(now).getTime() === job.startMs

  const send = useMutation({
    mutationFn: () => {
      if (job.end === null || !isAhead(job.startMs)) throw new ApiError(422, 'quotation.slot_past', t('quotation.errors.time'))
      return bookingsApi.sendQuotation(booking.id, {
        lines: last.lines.map(({ kind, description, quantity, unitPrice }) => ({ kind, description, quantity, unitPrice })),
        validUntil: priceValidUntil(job.startMs),
        note: last.note,
        proposedStart: job.start,
        proposedEnd: job.end,
      })
    },
    onSuccess: (quotation) => {
      queryClient.setQueryData(['quotation', booking.id], quotation)
      void queryClient.invalidateQueries({ queryKey: ['booking', booking.id] })
      void queryClient.invalidateQueries({ queryKey: ['provider-bookings'] })
      onSent()
    },
  })

  const error = send.error ? send.error.message : tried && same ? t('newTime.same') : null
  return (
    <form noValidate className="flex flex-col gap-4" onSubmit={(e) => { e.preventDefault(); setTried(true); if (!same) send.mutate() }}>
      {now && <p className="text-[15px] text-ink">{t('newTime.now', { time: `${day(now, language)}, ${time(now, language)}` })}</p>}
      <JobTimeFields value={job} />
      <ClashNote clash={job.clash} language={language} />
      <p className="text-[14px] text-muted">{t('newTime.priceStays', { amount: money(last.total, last.currency, language) })}</p>
      {error && <p role="alert" className="text-[14px] font-medium text-danger">{error}</p>}
      <Button type="submit" className="w-full" disabled={send.isPending || job.clash !== null}>
        {send.isPending ? <Spinner /> : t('newTime.send', { name })}
      </Button>
    </form>
  )
}
