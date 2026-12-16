import { api } from './api'
import type { BookingStatus } from './bookings'
import { cambodiaZone, type Language } from './format'

export type EarningState = 'earned' | 'on_hold' | 'under_review' | 'refunded'

export type EarningsBalance = { currency: string; earned: number; onHold: number; underReview: number }
export type EarningsMonth = { month: string; currency: string; earnings: number; commission: number; jobs: number }
export type EarningsItem = {
  bookingId: string
  bookingCode: string
  serviceTitle: string
  customerName: string
  state: EarningState
  bookingStatus: BookingStatus
  total: number
  commission: number
  earnings: number
  currency: string
  paidAt: string
}
export type Earnings = { month: string; balances: EarningsBalance[]; months: EarningsMonth[]; items: EarningsItem[] }

export const earningsApi = {
  get: (month: string | undefined, lang: Language) => api<Earnings>('provider/earnings', { query: { month, lang } }),
}

/** "2026-12" for a moment, in Cambodia time. */
export function monthKey(date: Date = new Date()) {
  return new Intl.DateTimeFormat('en-CA', { timeZone: cambodiaZone, year: 'numeric', month: '2-digit' }).format(date).slice(0, 7)
}

/** The month before or after "2026-12". */
export function shiftMonth(month: string, by: number) {
  const [y, m] = month.split('-').map(Number)
  const d = new Date(Date.UTC(y, m - 1 + by, 1))
  return `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, '0')}`
}

/** "December 2026" or the Khmer month name; `short` gives "Dec". */
export function monthLabel(month: string, language: Language, short = false) {
  const [y, m] = month.split('-').map(Number)
  const options: Intl.DateTimeFormatOptions = short ? { month: 'short', timeZone: 'UTC' } : { month: 'long', year: 'numeric', timeZone: 'UTC' }
  return new Intl.DateTimeFormat(language === 'km' ? 'km-KH' : 'en-GB', options).format(new Date(Date.UTC(y, m - 1, 15)))
}

/** The currency the chart and the month summary use: USD when the provider has it, otherwise the first one. */
export function mainCurrency(earnings: Earnings) {
  const all = [...new Set([...earnings.balances.map((b) => b.currency), ...earnings.months.map((m) => m.currency)])]
  return all.includes('USD') ? 'USD' : (all[0] ?? 'USD')
}

export const stateKind = { earned: 'done', on_hold: 'waiting', under_review: 'problem', refunded: 'ended' } as const
