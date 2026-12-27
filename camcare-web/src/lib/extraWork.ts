import { api } from './api'

export type ExtraWorkStatus = 'asked' | 'paid' | 'declined' | 'withdrawn'

/** Another problem found during a job, with its own price. The customer pays it in the app, or keeps only the first job. */
export type ExtraWork = {
  id: string
  bookingId: string
  description: string
  labor: number
  parts: number
  amount: number
  currency: string
  status: ExtraWorkStatus
  createdAt: string
}

export type ExtraWorkList = { items: ExtraWork[]; commissionRate: number | null }

// The backend's rules (ExtraWork.cs).
export const maxExtraWork = 3
export const minDescription = 5
export const maxDescription = 300

export const extraWorkApi = {
  list: (bookingId: string) => api<ExtraWorkList>(`bookings/${bookingId}/extra-work`),
  ask: (bookingId: string, body: { description: string; labor: number; parts: number }) =>
    api<ExtraWork>(`bookings/${bookingId}/extra-work`, { method: 'POST', body }),
  withdraw: (id: string) => api<ExtraWork>(`extra-work/${id}/withdraw`, { method: 'POST' }),
}

export const waitingExtra = (list: ExtraWorkList | undefined) => list?.items.find((e) => e.status === 'asked')

/** One more question fits when none is waiting, and the job has not had three already (taken-back ones don't count). */
export function canAskExtra(list: ExtraWorkList) {
  return !waitingExtra(list) && list.items.filter((e) => e.status !== 'withdrawn').length < maxExtraWork
}
