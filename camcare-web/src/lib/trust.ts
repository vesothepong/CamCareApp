import { api } from './api'
import type { Page } from './admin'

// ---------- Photos ----------

export type PhotoKind = 'profile' | 'work'

export type Photo = { id: string; kind: PhotoKind; url: string; caption: string | null; createdAt: string }

/** A provider's own photos. Links expire after an hour, so the page fetches them fresh. */
export type MyPhotos = { profile: Photo | null; work: Photo[]; maxWork: number }

export const maxCaption = 120

// ---------- Reports ----------

export type ReportReason = 'no_show' | 'late' | 'rude' | 'unsafe' | 'unfair_price' | 'pay_outside' | 'fake_review' | 'abusive_review' | 'other'

/** What a provider can report a customer for, in the order the form shows them (safety first). */
export const providerReasons: ReportReason[] = ['unsafe', 'rude', 'no_show', 'late', 'pay_outside', 'other']

/** What a provider can report a review for. */
export const reviewReasons: ReportReason[] = ['abusive_review', 'fake_review', 'other']

export const minOtherDetails = 10
export const maxDetails = 1000

export type ReportStatus = 'open' | 'closed'
export type ReportOutcome = 'no_action' | 'warned' | 'suspended' | 'review_hidden'

export type MyReport = {
  id: string
  bookingId: string
  bookingCode: string
  reviewId: string | null
  reason: ReportReason
  status: ReportStatus
  createdAt: string
  closedAt: string | null
}

export type AdminReport = {
  id: string
  reason: ReportReason
  details: string | null
  status: ReportStatus
  outcome: ReportOutcome | null
  decisionNote: string | null
  createdAt: string
  decidedAt: string | null
  bookingId: string
  bookingCode: string
  reporterId: string
  reporterName: string
  reporterIsProvider: boolean
  reportedUserId: string
  reportedName: string
  reportedStatus: string
  reviewId: string | null
  reviewRating: number | null
  reviewComment: string | null
  reviewHidden: boolean | null
  /** Other reports about the same person, open or closed. */
  otherReportsAgainst: number
  /** Earlier warnings, suspensions and hidden reviews for the same person. */
  actionsAgainst: number
}

// ---------- Reviews ----------

/** What went wrong, for 1 to 3 stars. */
export type ReviewReason = 'late' | 'poor_work' | 'rude' | 'mess' | 'price' | 'other'

/** A review as the provider page shows it (the public list). */
export type PublicReview = { id: string; authorName: string; rating: number; reasons?: ReviewReason[]; comment: string | null; serviceTitle: string; createdAt: string }

export type ReviewFilter = 'all' | 'visible' | 'reported' | 'hidden'

export type AdminReview = {
  id: string
  rating: number
  reasons?: ReviewReason[]
  comment: string | null
  createdAt: string
  authorId: string
  authorName: string
  providerId: string
  providerName: string
  bookingId: string
  bookingCode: string
  hidden: boolean
  hiddenReason: string | null
  hiddenAt: string | null
  openReports: number
}

export const photosKey = ['provider', 'photos'] as const
export const myReportsKey = ['reports', 'mine'] as const

export type TrustFilter = { q?: string; status?: string; page?: number }

export const trustApi = {
  myPhotos: () => api<MyPhotos>('provider/photos'),
  addPhoto: (kind: PhotoKind, photo: Blob, caption?: string) => {
    const form = new FormData()
    form.append('photo', photo, 'photo.jpg')
    form.append('kind', kind)
    if (caption) form.append('caption', caption)
    return api<MyPhotos>('provider/photos', { method: 'POST', body: form })
  },
  deletePhoto: (id: string) => api<MyPhotos>(`provider/photos/${id}`, { method: 'DELETE' }),

  myReviews: (providerId: string, page = 1) =>
    api<{ items: PublicReview[]; total: number; page: number; pageSize: number }>(`providers/${providerId}/reviews`, { query: { page, pageSize: 20 }, auth: false }),

  report: (body: { bookingId?: string; reviewId?: string; reason: ReportReason; details?: string }) => api<MyReport>('reports', { method: 'POST', body }),
  myReports: () => api<MyReport[]>('reports/mine'),

  adminReports: (f: TrustFilter) =>
    api<Page<AdminReport>>('admin/reports', { query: { status: f.status || undefined, q: f.q || undefined, page: f.page && f.page > 1 ? f.page : undefined, pageSize: 25 } }),
  decide: (id: string, outcome: ReportOutcome, note: string) => api<AdminReport>(`admin/reports/${id}/decision`, { method: 'POST', body: { outcome, note } }),

  adminReviews: (f: TrustFilter) =>
    api<Page<AdminReview>>('admin/reviews', { query: { filter: f.status || undefined, q: f.q || undefined, page: f.page && f.page > 1 ? f.page : undefined, pageSize: 25 } }),
  hideReview: (id: string, reason: string) => api<AdminReview>(`admin/reviews/${id}/hide`, { method: 'POST', body: { reason } }),
  showReview: (id: string) => api<AdminReview>(`admin/reviews/${id}/show`, { method: 'POST' }),

  providerPhotos: (providerId: string) => api<MyPhotos>(`admin/providers/${providerId}/photos`),
  removeProviderPhoto: (providerId: string, photoId: string) => api<MyPhotos>(`admin/providers/${providerId}/photos/${photoId}`, { method: 'DELETE' }),
}

/** A report needs details when the reason is "other", and never more than 1000 characters. */
export function detailsProblem(reason: ReportReason | null, details: string): 'needed' | 'tooLong' | null {
  const text = details.trim()
  if (text.length > maxDetails) return 'tooLong'
  if (reason === 'other' && text.length < minOtherDetails) return 'needed'
  return null
}
