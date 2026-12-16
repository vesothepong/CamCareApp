import { api } from './api'
import type { PillKind } from '@/components/ui/status-pill'

export type BookingStatus =
  | 'requested' | 'accepted' | 'inspection_scheduled' | 'quoted' | 'payment_pending' | 'paid' | 'in_progress'
  | 'awaiting_confirmation' | 'completed' | 'declined' | 'expired' | 'rejected' | 'cancelled' | 'disputed' | 'refunded'

export type Booking = {
  id: string
  code: string
  status: BookingStatus
  bookingType: 'fixed_price' | 'quote_based'
  serviceId: string
  customerId: string
  providerId: string
  /** Hidden from the provider until they accept the request (the customer's privacy). */
  addressLine: string | null
  addressDistrict: string
  problemDescription: string | null
  scheduledStart: string | null
  scheduledEnd: string | null
  total: number | null
  currency: string
  commissionAmount: number | null
  providerEarnings: number | null
  cancelReason: string | null
  createdAt: string
  statusChangedAt: string
  serviceTitle: string | null
  /** For a provider: the customer's name. */
  otherPartyName: string | null
}

type BookingPage = { items: Booking[]; total: number; page: number; pageSize: number }

// The backend's time limits (Booking.cs).
export const responseTimeMs = 2 * 60 * 60 * 1000
export const paymentHoldMs = 15 * 60 * 1000
export const confirmationWindowMs = 48 * 60 * 60 * 1000
export const startEarlyMs = 60 * 60 * 1000

export const bookingsApi = {
  /** The newest 50 bookings this provider received: enough for the dashboard and lists at launch. */
  listForProvider: (language: string) =>
    api<BookingPage>('bookings', { query: { as: 'provider', pageSize: 50, lang: language } }).then((page) => page.items),
  get: (id: string, language: string) => api<Booking>(`bookings/${id}`, { query: { lang: language } }),
  accept: (id: string) => api<Booking>(`bookings/${id}/accept`, { method: 'POST' }),
  decline: (id: string, reason: string) => api<Booking>(`bookings/${id}/decline`, { method: 'POST', body: { reason } }),
  scheduleInspection: (id: string, start: string, end: string) =>
    api<Booking>(`bookings/${id}/inspection`, { method: 'POST', body: { start, end } }),
  start: (id: string) => api<Booking>(`bookings/${id}/start`, { method: 'POST' }),
  done: (id: string) => api<Booking>(`bookings/${id}/done`, { method: 'POST' }),
  cancel: (id: string, reason: string) => api<Booking>(`bookings/${id}/cancel`, { method: 'POST', body: { reason } }),
}

export const pastStatuses: BookingStatus[] = ['completed', 'declined', 'expired', 'rejected', 'cancelled', 'refunded']

export function isPast(b: Booking) {
  return pastStatuses.includes(b.status)
}

/** How the status pill looks for the provider: "your move" is the strong blue one. */
export function pillFor(status: BookingStatus): PillKind {
  switch (status) {
    case 'requested':
    case 'paid':
    case 'in_progress':
      return 'active'
    case 'accepted':
    case 'inspection_scheduled':
      return 'progress'
    case 'quoted':
    case 'payment_pending':
    case 'awaiting_confirmation':
      return 'waiting'
    case 'completed':
      return 'done'
    case 'disputed':
      return 'problem'
    default:
      return 'ended'
  }
}

/** True when the next step is the provider's. */
export function needsProvider(b: Booking) {
  return b.status === 'requested' || b.status === 'paid' || b.status === 'in_progress'
    || (b.bookingType === 'quote_based' && (b.status === 'accepted' || b.status === 'inspection_scheduled'))
}

/** When the current waiting period ends, if there is one: answering a request, the customer paying, confirming. */
export function deadline(b: Booking): Date | null {
  const from = (iso: string, ms: number) => new Date(new Date(iso).getTime() + ms)
  switch (b.status) {
    case 'requested':
      return from(b.createdAt, responseTimeMs)
    case 'payment_pending':
      return from(b.statusChangedAt, paymentHoldMs)
    case 'awaiting_confirmation':
      return from(b.statusChangedAt, confirmationWindowMs)
    default:
      return null
  }
}

/** The job can start from one hour before its booked time (the backend's rule). */
export function canStartNow(b: Booking, now = new Date()) {
  return b.status === 'paid' && (!b.scheduledStart || now.getTime() >= new Date(b.scheduledStart).getTime() - startEarlyMs)
}

export function canCancel(b: Booking) {
  return ['requested', 'accepted', 'inspection_scheduled', 'quoted', 'payment_pending'].includes(b.status)
}

/** Minutes left, rounded up, never below zero. */
export function minutesLeft(until: Date, now = new Date()) {
  return Math.max(0, Math.ceil((until.getTime() - now.getTime()) / 60_000))
}

/** "2026-12-18" and "09:30" typed as Cambodia time, as an ISO time with the +07:00 offset. */
export function cambodiaIso(date: string, time: string) {
  return `${date}T${time}:00+07:00`
}

export function isSameCambodiaDay(iso: string, day: Date) {
  const f = (d: Date) => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Phnom_Penh' }).format(d)
  return f(new Date(iso)) === f(day)
}
