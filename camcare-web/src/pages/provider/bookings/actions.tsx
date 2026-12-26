import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Dialog } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import { bookingsApi, type Booking } from '@/lib/bookings'

export type ActionName = 'accept' | 'decline' | 'start' | 'done' | 'cancel'

/** Runs one booking step and keeps the list and the detail page in step with the answer. */
export function useBookingAction(booking: Booking, onDone?: (action: ActionName, updated: Booking) => void) {
  const queryClient = useQueryClient()
  const { i18n } = useTranslation()
  return useMutation({
    mutationFn: async ({ action, reason }: { action: ActionName; reason?: string }) => {
      switch (action) {
        case 'accept': return bookingsApi.accept(booking.id)
        case 'decline': return bookingsApi.decline(booking.id, reason ?? '')
        case 'start': return bookingsApi.start(booking.id)
        case 'done': return bookingsApi.done(booking.id)
        case 'cancel': return bookingsApi.cancel(booking.id, reason ?? '')
      }
    },
    onSuccess: (updated, { action }) => {
      // Action answers carry no labels; keep the ones we had.
      const merged = { ...updated, serviceTitle: updated.serviceTitle ?? booking.serviceTitle, otherPartyName: updated.otherPartyName ?? booking.otherPartyName, photos: booking.photos, distanceKm: booking.distanceKm }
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

/** Decline a request (or say no to a price request), or cancel a booking: both need a reason the customer will read. */
export function ReasonDialog({ kind, open, onOpenChange, onConfirm, pending, error, description }: {
  kind: 'decline' | 'cantDo' | 'cancel' | 'cancelPaid'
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
        hint={kind === 'decline' || kind === 'cantDo' ? t(`bookings.dialogs.${kind}ReasonHint`) : undefined}
        error={(tried && missing ? t('bookings.dialogs.reasonRequired') : null) ?? serverError}
        value={reason}
        maxLength={500}
        onChange={(e) => setReason(e.target.value)}
        autoFocus
      />
    </Dialog>
  )
}
