import { api } from './api'

/** One alert in the bell: what happened, and the booking or chat it is about. */
export type Alert = {
  id: string
  kind: string
  title: string
  body: string | null
  bookingId: string | null
  conversationId: string | null
  createdAt: string
  read: boolean
}

export type AlertPage = { items: Alert[]; total: number; unread: number; page: number; pageSize: number }

/** Telegram alerts: whether the server has a bot, and whether this person's Telegram is connected. */
export type TelegramStatus = { available: boolean; linked: boolean; linkedAt: string | null; botUsername: string | null }
export type TelegramLink = { url: string; expiresAt: string }

export const alertsKey = ['alerts'] as const
export const telegramKey = ['telegram'] as const

export const alertsApi = {
  list: () => api<AlertPage>('notifications', { query: { page: 1, pageSize: 30 } }),
  read: (id: string) => api<AlertPage>(`notifications/${id}/read`, { method: 'POST' }),
  readAll: () => api<AlertPage>('notifications/read-all', { method: 'POST' }),
  telegram: () => api<TelegramStatus>('me/telegram'),
  link: () => api<TelegramLink>('me/telegram/link', { method: 'POST' }),
  unlink: () => api<TelegramStatus>('me/telegram', { method: 'DELETE' }),
}

/** Where an alert leads in the provider website. */
export function alertTarget(a: Alert): string | null {
  if (a.conversationId) return `/provider/chat/${a.conversationId}`
  if (a.kind === 'payout_sent') return '/provider/earnings'
  if (a.kind === 'provider_paused' || a.kind === 'provider_shown') return '/provider'
  if (a.bookingId) return `/provider/bookings/${a.bookingId}`
  return null
}
