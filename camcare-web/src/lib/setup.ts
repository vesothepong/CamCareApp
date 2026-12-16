import { api } from './api'

/** A provider's own service, as GET /provider/services returns it. */
export type Service = {
  id: string
  providerId: string
  categoryId: string
  title: string
  titleEn: string
  titleKm: string | null
  description: string | null
  bookingType: 'fixed_price' | 'quote_based'
  basePrice: number | null
  currency: 'USD' | 'KHR'
  durationMinutes: number | null
  isActive: boolean
}

export type ServiceBody = Omit<Service, 'id' | 'providerId' | 'title' | 'isActive'>

export type Weekday = 'monday' | 'tuesday' | 'wednesday' | 'thursday' | 'friday' | 'saturday' | 'sunday'
export const weekdays: Weekday[] = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday']

/** One block of working hours: "08:00:00" to "12:00:00" on a weekday. */
export type HoursBlock = { weekday: Weekday; start: string; end: string }
export type TimeOff = { id: string; startsAt: string; endsAt: string; reason: string | null }
export type Schedule = { workingHours: HoursBlock[]; timeOff: TimeOff[]; districts: string[] }

// The backend's limits (ProviderService.cs, Scheduling.cs, CatalogHandlers.cs).
export const maxServices = 30
export const maxBlocksPerDay = 4
export const minBlockMinutes = 30
export const maxTimeOffDays = 90
export const durationOptions = Array.from({ length: (480 - 30) / 15 + 1 }, (_, i) => 30 + i * 15)

/** Phnom Penh's districts (khans), spelled as in the customer app's search filter. */
export const phnomPenhDistricts = [
  'Boeng Keng Kang', 'Chamkar Mon', 'Chbar Ampov', 'Chroy Changvar', 'Dangkao', 'Daun Penh',
  'Kambol', 'Mean Chey', 'Pou Senchey', 'Prampir Makara', 'Prek Pnov', 'Russey Keo', 'Sen Sok', 'Toul Kork',
]

export const setupApi = {
  services: () => api<Service[]>('provider/services'),
  createService: (body: ServiceBody) => api<Service>('provider/services', { method: 'POST', body }),
  updateService: (id: string, body: ServiceBody) => api<Service>(`provider/services/${id}`, { method: 'PUT', body }),
  setActive: (id: string, active: boolean) => api<Service>(`provider/services/${id}/${active ? 'activate' : 'deactivate'}`, { method: 'POST' }),
  schedule: () => api<Schedule>('provider/schedule'),
  setHours: (blocks: HoursBlock[]) => api<Schedule>('provider/schedule/hours', { method: 'PUT', body: { blocks } }),
  setDistricts: (districts: string[]) => api<Schedule>('provider/schedule/districts', { method: 'PUT', body: { districts } }),
  /** Answers with the new entry only (not the whole schedule, unlike hours and districts). */
  addTimeOff: (startsAt: string, endsAt: string, reason: string | null) =>
    api<TimeOff>('provider/schedule/time-off', { method: 'POST', body: { startsAt, endsAt, reason } }),
  removeTimeOff: (id: string) => api<void>(`provider/schedule/time-off/${id}`, { method: 'DELETE' }),
}

/** "08:00:00" or "08:00" as minutes since midnight. */
export function toMinutes(time: string) {
  const [h, m] = time.split(':').map(Number)
  return h * 60 + m
}

/** The problems with one day's blocks, the way the backend checks them; null when the day is fine. */
export function dayProblem(blocks: { start: string; end: string }[]): 'order' | 'short' | 'overlap' | 'many' | null {
  if (blocks.length > maxBlocksPerDay) return 'many'
  for (const b of blocks) {
    if (toMinutes(b.end) <= toMinutes(b.start)) return 'order'
    if (toMinutes(b.end) - toMinutes(b.start) < minBlockMinutes) return 'short'
  }
  const sorted = [...blocks].sort((a, b) => toMinutes(a.start) - toMinutes(b.start))
  for (let i = 1; i < sorted.length; i++) {
    if (toMinutes(sorted[i].start) < toMinutes(sorted[i - 1].end)) return 'overlap'
  }
  return null
}

/** "2 h 30 min" style, in the page's language through the given words. */
export function durationText(minutes: number, words: { h: string; min: string }) {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  return [h > 0 ? `${h} ${words.h}` : '', m > 0 ? `${m} ${words.min}` : ''].filter(Boolean).join(' ')
}
