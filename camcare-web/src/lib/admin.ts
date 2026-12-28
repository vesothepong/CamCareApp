import type { BookingStatus } from './bookings'
import { api } from './api'
import type { DocStatus, ProviderStatus, ProviderType } from './provider'

export type BookingType = 'fixed_price' | 'quote_based'

export type PendingApplication = { providerId: string; businessName: string; type: ProviderType; submittedAt: string; documentCount: number }

export type ReviewDocument = {
  id: string
  docType: string
  status: DocStatus
  rejectReason: string | null
  uploadedAt: string
  isPdf: boolean
  /** Private link that stops working after 10 minutes. */
  url: string
  /** Sent with the latest submission (the ones to decide on). */
  current: boolean
}

/** One row of the history: suspended providers were approved once, so they are listed with the approved ones. */
export type DecidedApplication = {
  providerId: string; businessName: string; type: ProviderType; status: ProviderStatus
  submittedAt: string | null; decidedAt: string | null; decidedBy: string | null; note: string | null
}

export type ApplicationReview = {
  providerId: string
  status: ProviderStatus
  businessName: string
  type: ProviderType
  bio: string | null
  applicantName: string
  phone: string | null
  email: string | null
  categoryIds: string[]
  documents: ReviewDocument[]
  history: { status: DocStatus; note: string | null; submittedAt: string; decidedAt: string | null }[]
  submittedAt: string | null
  /** When a waiting application was corrected after it was sent. */
  changedAt: string | null
  /** Sent back with the decision, so an admin only decides on what they have read. */
  version: string
}

export type AdminCategory = {
  id: string
  nameEn: string
  nameKm: string | null
  iconKey: string | null
  defaultBookingType: BookingType
  commissionOverride: number | null
  isActive: boolean
  sortOrder: number
  requiredDocuments: string[]
}

export type CategoryBody = Omit<AdminCategory, 'id' | 'isActive'>

/** Document types the apply form knows how to explain; admins can still type another one. */
export const knownDocTypes = ['national_id', 'certificate_or_reference', 'business_license'] as const

export const adminApi = {
  pendingApplications: () => api<PendingApplication[]>('admin/provider-applications'),
  decidedApplications: (f: ListFilter) => api<Page<DecidedApplication>>('admin/provider-applications/decided', { query: listQuery(f) }),
  application: (providerId: string) => api<ApplicationReview>(`admin/provider-applications/${providerId}`),
  decide: (providerId: string, approve: boolean, version: string, reason?: string) =>
    api<{ providerId: string; status: ProviderStatus }>(`admin/provider-applications/${providerId}/decision`, { method: 'POST', body: { approve, reason, version } }),
  categories: () => api<AdminCategory[]>('admin/categories'),
  createCategory: (body: CategoryBody) => api<AdminCategory>('admin/categories', { method: 'POST', body }),
  updateCategory: (id: string, body: CategoryBody) => api<AdminCategory>(`admin/categories/${id}`, { method: 'PUT', body }),
  setCategoryActive: (id: string, active: boolean) => api<AdminCategory>(`admin/categories/${id}/${active ? 'restore' : 'retire'}`, { method: 'POST' }),
}

export const pendingKey = ['admin', 'applications'] as const
export const decidedKey = ['admin', 'applications-decided'] as const
export const adminCategoriesKey = ['admin', 'categories'] as const

/** How long an application has waited: "today", "1 day", "3 days" (the target is 2 working days). */
export function waitingDays(submittedAt: string, now = new Date()) {
  return Math.max(0, Math.floor((now.getTime() - new Date(submittedAt).getTime()) / 864e5))
}

/** A readable label for a document type the app does not know: "tax_card" → "Tax card". */
export function docTypeFallback(docType: string) {
  const words = docType.replace(/[_-]+/g, ' ').trim()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

// ---------- Admin console (10.10) ----------


export type Page<T> = { items: T[]; total: number; page: number; pageSize: number }
export type PaymentStatus = 'pending' | 'succeeded' | 'failed' | 'refunded' | 'partially_refunded'
export type UserRole = 'customer' | 'provider' | 'admin'
export type UserStatus = 'active' | 'suspended' | 'deleted'

export type AdminBooking = {
  id: string
  code: string
  status: BookingStatus
  bookingType: BookingType
  serviceTitle: string
  customerId: string
  customerName: string
  providerId: string
  providerName: string
  scheduledStart: string | null
  total: number | null
  currency: string
  createdAt: string
}

export type AdminPayment = {
  id: string
  bookingId: string
  bookingCode: string
  method: 'khqr' | 'card'
  status: PaymentStatus
  amount: number
  currency: string
  commission: number | null
  gatewayRef: string | null
  customerName: string
  providerName: string
  createdAt: string
  paidAt: string | null
}

export type AdminUser = {
  id: string
  displayName: string
  phone: string | null
  email: string | null
  roles: UserRole[]
  status: UserStatus
  providerStatus: ProviderStatus | null
  businessName: string | null
  createdAt: string
}

export type AdminOverview = {
  attention: { pendingApplications: number; lateRequests: number; disputes: number; awaitingConfirmation: number; paymentPending: number; openReports: number; payoutsDue: number; providerChecks?: number; refundsToSend?: number }
  bookingsByStatus: Partial<Record<BookingStatus, number>>
  activeBookings: number
  bookingsToday: number
  money: { currency: string; paidToday: number; paid7Days: number; paid30Days: number; commission30Days: number; payments30Days: number }[]
  days: { day: string; currency: string; paid: number; commission: number; bookings: number }[]
  users: { customers: number; verifiedProviders: number; newSince: number }
  generatedAt: string
}

export type ListFilter = { q?: string; status?: string; role?: string; page?: number }

const listQuery = (f: ListFilter) => ({ q: f.q || undefined, status: f.status || undefined, role: f.role || undefined, page: f.page && f.page > 1 ? f.page : undefined, pageSize: 25 })

export const consoleApi = {
  overview: () => api<AdminOverview>('admin/overview'),
  bookings: (f: ListFilter) => api<Page<AdminBooking>>('admin/bookings', { query: listQuery(f) }),
  payments: (f: ListFilter) => api<Page<AdminPayment>>('admin/payments', { query: listQuery(f) }),
  users: (f: ListFilter) => api<Page<AdminUser>>('admin/users', { query: listQuery(f) }),
  setUserStatus: (id: string, suspend: boolean) => api<AdminUser>(`admin/users/${id}/status`, { method: 'POST', body: { suspend } }),
}

export const bookingStatuses: BookingStatus[] = [
  'requested', 'accepted', 'inspection_scheduled', 'quoted', 'payment_pending', 'paid', 'in_progress', 'awaiting_confirmation',
  'completed', 'disputed', 'cancelled', 'declined', 'expired', 'rejected', 'refunded',
]
export const paymentStatuses: PaymentStatus[] = ['succeeded', 'pending', 'failed', 'refunded', 'partially_refunded']
