import { api } from './api'

/** CamCare's rules for a paid booking (the backend's CancellationTerms). */
export const freeCancelHours = 3
export const lateFeePercent = 20

export type RefundState = 'pending' | 'sent'
export type DisputeDecision = 'refund' | 'partial_refund' | 'release'
export type PayoutAccountType = 'bank' | 'wallet'

export type Cancellation = {
  allowed: boolean
  refund: number
  providerKeeps: number
  currency: string
  freeUntil: string | null
  notAllowedReason: string | null
}

export type Refund = { id: string; amount: number; currency: string; state: RefundState; createdAt: string; sentAt: string | null }

export type Dispute = {
  id: string
  reason: string
  isOpen: boolean
  decision: DisputeDecision | null
  refundAmount: number | null
  providerResponse: string | null
  adminNote: string | null
  createdAt: string
  decidedAt: string | null
}

/** The money side of one booking: what was paid, whether CamCare still holds it, cancelling, refunds and a reported problem. */
export type BookingMoney = {
  paidAmount: number | null
  currency: string
  heldByCamCare: boolean
  cancellation: Cancellation | null
  canReport: boolean
  refunds: Refund[]
  dispute: Dispute | null
}

export type PayoutAccount = { type: PayoutAccountType; bankName: string; accountName: string; accountNumberMasked: string; updatedAt: string }
/** `clearing`: from jobs of the last 7 days, held while the customer can still report a problem. `owed`: paid out beyond what is earned now, because a job was refunded or reported afterwards. The next earnings cover it. */
export type PayoutBalance = { currency: string; earned: number; paidOut: number; available: number; clearing: number; owed: number }
export type PayoutItem = { id: string; amount: number; currency: string; reference: string; paidAt: string }
export type ProviderPayouts = { account: PayoutAccount | null; balances: PayoutBalance[]; history: PayoutItem[]; schedule: string; nextPayoutOn: string }
/** Typed in, or read by the server from a KHQR. */
export type PayoutAccountBody = { type: PayoutAccountType; bankName: string; accountName: string; accountNumber: string } | { type: PayoutAccountType; khqr: string }

/** `khqr`: the text of the customer's own KHQR, when they gave it, for the admin to scan. */
export type RefundAccount = { bankName: string; accountName: string; accountNumber: string; updatedAt: string; khqr: string | null }

export type AdminRefund = {
  id: string
  bookingId: string
  bookingCode: string
  customerName: string
  customerPhone: string | null
  customerEmail: string | null
  amount: number
  currency: string
  reason: string | null
  paymentReference: string | null
  createdAt: string
  /** Where the customer wants it sent, in full; null until they tell us in the app. */
  account: RefundAccount | null
  /** A KHQR to that account with the refund's amount inside; null when the account can't be paid by KHQR. */
  payKhqr: string | null
}

export type AdminDispute = {
  id: string
  bookingId: string
  bookingCode: string
  serviceTitle: string
  customerName: string
  providerName: string
  total: number
  currency: string
  reason: string
  providerResponse: string | null
  createdAt: string
}

/** The admin sees the full account number: it is what they send the money to. */
export type FullPayoutAccount = { id: string; type: PayoutAccountType; bankName: string; accountName: string; accountNumber: string; updatedAt: string; khqr: string | null }

export type Payee = {
  providerId: string
  businessName: string
  phone: string | null
  account: FullPayoutAccount | null
  /** A KHQR with the first balance ready to pay inside; null when the account can't be paid by KHQR. */
  payKhqr: string | null
  balances: PayoutBalance[]
  lastPaidAt: string | null
}

export type AdminMoney = { refunds: AdminRefund[]; disputes: AdminDispute[]; payouts: Payee[] }

/** Banks and wallets most providers in Cambodia use; "Other" lets them type another. */
export const payoutBanks = ['ABA', 'ACLEDA', 'Wing', 'Canadia', 'Prince', 'Sathapana', 'Chip Mong', 'TrueMoney'] as const

export const moneyApi = {
  forBooking: (bookingId: string) => api<BookingMoney>(`bookings/${bookingId}/money`),
  respond: (bookingId: string, response: string) =>
    api<BookingMoney>(`bookings/${bookingId}/report/response`, { method: 'POST', body: { response } }),
  payouts: () => api<ProviderPayouts>('provider/payouts'),
  saveAccount: (body: PayoutAccountBody) => api<ProviderPayouts>('provider/payout-account', { method: 'PUT', body }),
  admin: () => api<AdminMoney>('admin/money'),
  markRefundSent: (refundId: string, reference: string) =>
    api<AdminMoney>(`admin/refunds/${refundId}/sent`, { method: 'POST', body: { reference } }),
  decide: (disputeId: string, decision: DisputeDecision, refundAmount: number | null, note: string | null) =>
    api<AdminMoney>(`admin/disputes/${disputeId}/decision`, { method: 'POST', body: { decision, refundAmount, note } }),
  pay: (providerId: string, amount: number, currency: string, reference: string) =>
    api<AdminMoney>('admin/payouts', { method: 'POST', body: { providerId, amount, currency, reference } }),
}

/** How much is waiting for the admin: refunds to send, problems to decide, providers to pay. */
export function attentionCount(money: AdminMoney) {
  return money.refunds.length + money.disputes.length + money.payouts.length
}
