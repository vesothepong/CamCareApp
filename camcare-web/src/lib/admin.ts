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
  application: (providerId: string) => api<ApplicationReview>(`admin/provider-applications/${providerId}`),
  decide: (providerId: string, approve: boolean, reason?: string) =>
    api<{ providerId: string; status: ProviderStatus }>(`admin/provider-applications/${providerId}/decision`, { method: 'POST', body: { approve, reason } }),
  categories: () => api<AdminCategory[]>('admin/categories'),
  createCategory: (body: CategoryBody) => api<AdminCategory>('admin/categories', { method: 'POST', body }),
  updateCategory: (id: string, body: CategoryBody) => api<AdminCategory>(`admin/categories/${id}`, { method: 'PUT', body }),
  setCategoryActive: (id: string, active: boolean) => api<AdminCategory>(`admin/categories/${id}/${active ? 'restore' : 'retire'}`, { method: 'POST' }),
}

export const pendingKey = ['admin', 'applications'] as const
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
