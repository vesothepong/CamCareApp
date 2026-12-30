import { api, ApiError } from './api'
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
  /** Hidden from the provider until the customer paid. */
  addressLine: string | null
  addressDistrict: string
  /** The pin the customer set on the map; hidden like the address, and null when they did not set one. */
  latitude: number | null
  longitude: number | null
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
  /** While the request waits: when it expires (2 hours counted 07:00–21:00, 6 for a price request, ending 1 hour before the job). */
  respondBy?: string | null
  serviceTitle: string | null
  /** For a provider: the customer's name. */
  otherPartyName: string | null
  /** Quote-based bookings: where the quotation stands. "revision_requested" means the customer wants a new price. */
  quotationStatus?: QuotationStatus | null
  /** A waiting request: how many other customers wait for the same time. */
  othersWaiting?: number
  /** A waiting request whose time is held for another customer, who was accepted and is paying. */
  timeHeld?: boolean
  /** Photos the customer sent with a price request; the links work for 15 minutes. Only on the booking page. */
  photos?: string[] | null
  /** How far the job is from the provider's base, in whole kilometres. Only on the booking page. */
  distanceKm?: number | null
  /** A cancelled booking: whether the provider or the customer cancelled it. */
  cancelledByProvider?: boolean | null
  /** A day late, nobody started the job or marked it done: the customer is asked if it was done. */
  askDone?: boolean
  /** A paid job: when the provider said "I'm coming". */
  providerConfirmedAt?: string | null
  /** From when they can say it, from when the customer is told that they have not, and from when the job is late. */
  confirmFrom?: string | null
  unconfirmedFrom?: string | null
  lateFrom?: string | null
  /** How many providers got the same price request; 1 for any other booking. */
  askedProviders?: number
  /** Closed by itself, because the customer paid another provider they had asked for a price. */
  choseAnother?: boolean
}

const takenReason = 'The provider took another booking for this time.'

const systemReasons: Record<string, string> = {
  'The provider did not answer in time.': 'noAnswer',
  'The payment was not completed in time.': 'notPaid',
  'It could not be repaired.': 'notRepaired',
  'The customer was not home or said no.': 'customerAbsent',
  'The provider did not do the job.': 'notDone',
  'The provider did not come.': 'notCome',
  'The provider did not confirm in time.': 'notConfirmed',
}

/** CamCare closed it because another customer paid for the time: the provider declined nobody. */
export function closedForTime(b: Booking) {
  return b.cancelReason === takenReason
}

/** Reasons that the page already explains in a sentence of its own. */
export function reasonIsExplained(b: Booking) {
  return closedForTime(b) || !!b.choseAnother
}

/** Why a booking ended. Reasons that CamCare wrote are shown in the provider's language; a person's own words stay as written. */
export function endReason(reason: string, t: (key: string) => string) {
  const known = systemReasons[reason]
  return known ? t(`bookings.systemReasons.${known}`) : reason
}

export type QuotationStatus = 'pending' | 'accepted' | 'revision_requested' | 'rejected' | 'expired' | 'superseded'
export type LineKind = 'labor' | 'material' | 'extra' | 'inspection'

export type QuotationLine = { kind: LineKind; description: string; quantity: number; unitPrice: number; amount: number }

export type QuotationVersion = {
  id: string
  versionNo: number
  status: QuotationStatus
  total: number
  currency: string
  validUntil: string
  note: string | null
  proposedStart: string | null
  proposedEnd: string | null
  createdAt: string
  lines: QuotationLine[]
}

export type Quotation = { id: string; bookingId: string; status: QuotationStatus; versions: QuotationVersion[] }

export type QuotationBody = {
  lines: { kind: LineKind; description: string; quantity: number; unitPrice: number }[]
  validUntil: string
  note: string | null
  proposedStart: string
  proposedEnd: string
}

// The backend's quotation limits (Quotation.cs, QuotationLine.cs).
export const maxQuotationLines = 30
/** A price stays open for 3 days, and never past the start of the job (the backend's rule). */
const priceOpenMs = 3 * 864e5

export function priceValidUntil(jobStartMs: number, now = Date.now()) {
  return new Date(Math.min(jobStartMs, now + priceOpenMs)).toISOString()
}

export const pastPageSize = 20

export type BookingPage = { items: Booking[]; total: number; page: number; pageSize: number }

// The backend's time limits (Booking.cs).
export const responseTimeMs = 2 * 60 * 60 * 1000
export const paymentHoldMs = 15 * 60 * 1000
export const confirmationWindowMs = 48 * 60 * 60 * 1000
export const startEarlyMs = 60 * 60 * 1000

export const bookingsApi = {
  /** Every booking of this provider that is still going on, however long ago it was asked for. */
  listOpen: async (language: string) => {
    const found: Booking[] = []
    for (let page = 1; ; page++) {
      const next = await api<BookingPage>('bookings', { query: { as: 'provider', active: true, page, pageSize: 100, lang: language } })
      found.push(...next.items)
      if (next.items.length === 0 || found.length >= next.total) return found
    }
  },
  /** What is over, the latest first, a page at a time. */
  listPast: (language: string, page: number) =>
    api<BookingPage>('bookings', { query: { as: 'provider', active: false, page, pageSize: pastPageSize, lang: language } }),
  /** The last finished jobs, to count this month's. */
  listFinished: (language: string) =>
    api<BookingPage>('bookings', { query: { as: 'provider', active: false, status: 'completed', pageSize: 100, lang: language } }).then((page) => page.items),
  get: (id: string, language: string) => api<Booking>(`bookings/${id}`, { query: { lang: language } }),
  accept: (id: string) => api<Booking>(`bookings/${id}/accept`, { method: 'POST' }),
  decline: (id: string, reason: string) => api<Booking>(`bookings/${id}/decline`, { method: 'POST', body: { reason } }),
  coming: (id: string) => api<Booking>(`bookings/${id}/coming`, { method: 'POST' }),
  start: (id: string) => api<Booking>(`bookings/${id}/start`, { method: 'POST' }),
  done: (id: string) => api<Booking>(`bookings/${id}/done`, { method: 'POST' }),
  cancel: (id: string, reason: string) => api<Booking>(`bookings/${id}/cancel`, { method: 'POST', body: { reason } }),
  /** Null when no quotation has been sent yet. */
  quotation: async (id: string) => {
    try {
      return await api<Quotation>(`bookings/${id}/quotation`)
    } catch (error) {
      if (error instanceof ApiError && error.code === 'quotation.not_found') return null
      throw error
    }
  },
  /** While writing a quotation: the commission rate, and the provider's other job at that time, if any. */
  checkQuotation: (id: string, start: string, end: string) =>
    api<QuotationCheck>(`bookings/${id}/quotation/check`, { query: { start, end } }),
  sendQuotation: (id: string, body: QuotationBody) => api<Quotation>(`bookings/${id}/quotation`, { method: 'POST', body }),
}

export const pastStatuses: BookingStatus[] = ['completed', 'declined', 'expired', 'rejected', 'cancelled', 'refunded']

export function isPast(b: Booking) {
  return pastStatuses.includes(b.status)
}

/** How the status pill looks for the provider: "your move" is the strong blue one. */
export function pillFor(status: BookingStatus, quotationStatus?: QuotationStatus | null): PillKind {
  if (status === 'quoted' && quotationStatus === 'revision_requested') return 'active'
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
    || revisionAsked(b)
}

/** The customer asked for a new price: the booking stays "quoted", but the next step is the provider's. */
export function revisionAsked(b: Booking) {
  return b.status === 'quoted' && b.quotationStatus === 'revision_requested'
}

/** A request that can get a (new) price now. The two middle statuses are left from before the price came first. */
export function canQuote(b: Booking) {
  return b.bookingType === 'quote_based' && ['requested', 'accepted', 'inspection_scheduled', 'quoted'].includes(b.status)
}

export type QuotationCheck = { commissionRate: number; clashStart: string | null; clashEnd: string | null }

/** CamCare's fee on a quotation, the way the backend takes it: on everything except parts and materials. */
export function quotationFee(lines: { kind: LineKind; amount: number }[], ratePercent: number) {
  const cents = lines.reduce((sum, l) => sum + (l.kind === 'material' ? 0 : Math.round(l.amount * 100)), 0)
  return Math.round((cents * ratePercent) / 100 + 1e-7) / 100
}

/** When the current waiting period ends, if there is one: answering a request, the customer paying, confirming. */
export function deadline(b: Booking): Date | null {
  const from = (iso: string, ms: number) => new Date(new Date(iso).getTime() + ms)
  switch (b.status) {
    case 'requested':
      return b.respondBy ? new Date(b.respondBy) : from(b.createdAt, responseTimeMs)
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

export type JobState = 'askComing' | 'coming' | 'late' | 'over'

/**
 * What the provider of a paid job has to know now: say that they are coming, that it is said, that they are late, or that
 * the time is over and they may have forgotten to start it. Null while there is nothing to say.
 */
export function jobState(b: Booking, now = new Date()): JobState | null {
  const past = (iso?: string | null) => !!iso && now >= new Date(iso)
  if (b.status !== 'paid') return null
  if (past(b.scheduledEnd)) return 'over'
  if (past(b.lateFrom)) return 'late'
  if (past(b.confirmFrom)) return 'askComing'
  return b.providerConfirmedAt ? 'coming' : null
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

/** The status shown on a pill: "New price asked" when the customer wants another one. */
export function statusKey(b: Booking) {
  if (b.choseAnother) return 'status.closed'
  return revisionAsked(b) ? 'status.revision_requested' : `status.${b.status}`
}

/** Google Maps with directions to the job: opens the app on a phone, the website on a computer. */
export function mapsLink(latitude: number, longitude: number) {
  return `https://www.google.com/maps/dir/?api=1&destination=${latitude},${longitude}`
}
