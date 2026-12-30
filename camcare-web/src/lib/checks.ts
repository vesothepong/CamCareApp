import { api } from './api'

/** One mark that counts on a provider's record: the job, why, and the words that go with it. */
export type ProviderMark = { bookingId: string; bookingCode: string; reason: 'cant_do' | 'decided' | 'no_show'; details: string | null; createdAt: string; /** Not coming counts 2. */ points: number }

export const markPoints = (marks: ProviderMark[]) => marks.reduce((sum, m) => sum + m.points, 0)

/** The provider's own record. `paused`: new customers can't find or book them until CamCare has checked. */
export type ProviderRecord = { paused: boolean; limit: number; marks: ProviderMark[] }

export type WarningKind = 'many_cancelled' | 'mostly_parts' | 'low_price' | 'paid_outside' | 'price_complaints'

/** Something to look at, never a proof. `count` of `of` jobs; `value` next to `typical`, in USD, or parts of the total. */
export type WarningSign = { kind: WarningKind; count: number; of: number | null; value: number | null; typical: number | null; category: string | null }

export type ProviderCheck = {
  providerId: string
  businessName: string
  pausedAt: string | null
  marks: ProviderMark[]
  signs: WarningSign[]
  receipts: { bookingId: string; bookingCode: string; url: string }[]
}

export const minCheckNote = 3
export const maxCheckNote = 300
export const maxReceipts = 3

export const checksKey = ['admin', 'provider-checks'] as const
export const recordKey = ['provider-record'] as const

export const checksApi = {
  mine: () => api<ProviderRecord>('provider/record'),
  list: () => api<ProviderCheck[]>('admin/provider-checks'),
  /** The admin looked and wrote what they found: the provider is shown again, and everything counts from now. */
  checked: (providerId: string, note: string) => api<ProviderCheck[]>(`admin/provider-checks/${providerId}`, { method: 'POST', body: { note } }),
}

/** How much of the paid total was written as parts, in whole percent. */
export function partsPercent(sign: WarningSign) {
  return sign.value && sign.typical ? Math.round((sign.value / sign.typical) * 100) : 0
}
