import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import { apiDate } from '@/lib/format'
import { bookingsApi, cambodiaIso, type Booking } from '@/lib/bookings'

export type ActionName = 'accept' | 'decline' | 'inspection' | 'start' | 'done' | 'cancel'

/** Runs one booking step and keeps the list and the detail page in step with the answer. */
export function useBookingAction(booking: Booking, onDone?: (action: ActionName, updated: Booking) => void) {
  const queryClient = useQueryClient()
  const { i18n } = useTranslation()
  return useMutation({
    mutationFn: async ({ action, reason, start, end }: { action: ActionName; reason?: string; start?: string; end?: string }) => {
      switch (action) {
        case 'accept': return bookingsApi.accept(booking.id)
        case 'decline': return bookingsApi.decline(booking.id, reason ?? '')
        case 'inspection': return bookingsApi.scheduleInspection(booking.id, start!, end!)
        case 'start': return bookingsApi.start(booking.id)
        case 'done': return bookingsApi.done(booking.id)
        case 'cancel': return bookingsApi.cancel(booking.id, reason ?? '')
      }
    },
    onSuccess: (updated, { action }) => {
      // Action answers carry no labels; keep the ones we had.
      const merged = { ...updated, serviceTitle: updated.serviceTitle ?? booking.serviceTitle, otherPartyName: updated.otherPartyName ?? booking.otherPartyName }
      queryClient.setQueryData(['booking', booking.id, i18n.language], merged)
      void queryClient.invalidateQueries({ queryKey: ['provider-bookings'] })
      // Cancelling a paid booking creates a refund; the money panel and payouts change with it.
      if (action === 'cancel') {
        void queryClient.invalidateQueries({ queryKey: ['booking-money', booking.id] })
        void queryClient.invalidateQueries({ queryKey: ['payouts'] })
      }
      onDone?.(action, merged)
    },
  })
}

/** Decline a request, or cancel a booking: both need a reason the customer will read. */
export function ReasonDialog({ kind, open, onOpenChange, onConfirm, pending, error, description }: {
  kind: 'decline' | 'cancel' | 'cancelPaid'
  /** Replaces the standard text, for example with the refund the customer will get. */
  description?: string
  open: boolean
  onOpenChange: (open: boolean) => void
  onConfirm: (reason: string) => void
  pending: boolean
  error: unknown
}) {
  const { t } = useTranslation()
  const [reason, setReason] = useState('')
  const [tried, setTried] = useState(false)
  const missing = reason.trim().length === 0
  const serverError = error instanceof ApiError ? error.message : null

  return (
    <Dialog
      open={open}
      onOpenChange={onOpenChange}
      title={t(`bookings.dialogs.${kind}Title`)}
      description={description ?? t(`bookings.dialogs.${kind}Body`)}
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)}>{t('bookings.actions.keep')}</Button>
          <Button variant="danger" disabled={pending} onClick={() => { setTried(true); if (!missing) onConfirm(reason.trim()) }}>
            {pending ? <Spinner /> : t(`bookings.dialogs.${kind}Confirm`)}
          </Button>
        </>
      }
    >
      <TextareaField
        label={t(`bookings.dialogs.${kind}Reason`)}
        hint={kind === 'decline' ? t('bookings.dialogs.declineReasonHint') : undefined}
        error={(tried && missing ? t('bookings.dialogs.reasonRequired') : null) ?? serverError}
        value={reason}
        maxLength={500}
        onChange={(e) => setReason(e.target.value)}
        autoFocus
      />
    </Dialog>
  )
}

/** Book an inspection visit: a day, a start time and a length, in Cambodia time. */
export function InspectionDialog({ open, onOpenChange, onConfirm, pending, error }: {
  open: boolean
  onOpenChange: (open: boolean) => void
  onConfirm: (start: string, end: string) => void
  pending: boolean
  error: unknown
}) {
  const { t } = useTranslation()
  // Tomorrow, worked out once when the dialog first appears.
  const [date, setDate] = useState(() => apiDate(new Date(Date.now() + 24 * 60 * 60 * 1000)))
  const [today] = useState(() => apiDate(new Date()))
  const [startTime, setStartTime] = useState('09:00')
  const [minutes, setMinutes] = useState(60)

  function confirm() {
    const start = cambodiaIso(date, startTime)
    const end = new Date(new Date(start).getTime() + minutes * 60_000)
    // Keep the +07:00 form for the end too, so both read as Cambodia time.
    const endLocal = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Phnom_Penh', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(end)
    onConfirm(start, cambodiaIso(apiDate(end), endLocal))
  }

  return (
    <Dialog
      open={open}
      onOpenChange={onOpenChange}
      title={t('bookings.dialogs.inspectionTitle')}
      description={t('bookings.dialogs.inspectionBody')}
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)}>{t('bookings.actions.keep')}</Button>
          <Button disabled={pending || !date || !startTime} onClick={confirm}>
            {pending ? <Spinner /> : t('bookings.dialogs.inspectionConfirm')}
          </Button>
        </>
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('bookings.dialogs.date')} type="date" min={today} value={date} onChange={(e) => setDate(e.target.value)} />
        <Field label={t('bookings.dialogs.startTime')} type="time" step={900} value={startTime} onChange={(e) => setStartTime(e.target.value)} />
        <fieldset className="sm:col-span-2">
          <legend className="mb-1.5 text-[13px] font-medium text-ink">{t('bookings.dialogs.duration')}</legend>
          <div className="flex gap-2">
            {[30, 60, 90].map((m) => (
              <Button key={m} size="sm" className="min-h-11 flex-1" variant={minutes === m ? 'primary' : 'secondary'} aria-pressed={minutes === m} onClick={() => setMinutes(m)}>
                {t('bookings.minutes', { m })}
              </Button>
            ))}
          </div>
        </fieldset>
        {error instanceof ApiError && <p role="alert" className="text-[13px] font-medium text-danger sm:col-span-2">{error.message}</p>}
      </div>
    </Dialog>
  )
}
