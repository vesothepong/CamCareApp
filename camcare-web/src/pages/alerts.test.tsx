import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import i18n from '@/i18n'
import { deadline } from '@/lib/bookings'
import { countdownText } from '@/pages/provider/bookings/BookingCard'
import { booking } from '@/test/bookingData'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => {
  vi.unstubAllGlobals()
  void i18n.changeLanguage('en')
})

const me = sampleMe(['customer', 'provider'])
const application = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }

const alert = (id: string, extra: Record<string, unknown> = {}) => ({
  id, kind: 'booking_requested', title: 'New request: AC cleaning', body: 'Toul Kork, Tue 22 Dec, 09:00. Accept by Mon 21 Dec, 11:00, or it expires.',
  bookingId: 'b-1', conversationId: null, createdAt: '2026-12-21T02:00:00Z', read: false, ...extra,
})
const page = (items: ReturnType<typeof alert>[]) => ({ items, total: items.length, unread: items.filter((a) => !a.read).length, page: 1, pageSize: 30 })

async function renderAt(path: string, routes: Parameters<typeof fakeApi>[0] = {}) {
  const api = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: me }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: application }),
    'GET /api/v1/conversations': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/categories': () => ({ status: 200, body: [] }),
    'GET /api/v1/provider/bookings': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/provider/overview': () => ({ status: 404, body: { title: 'x', code: 'x' } }),
    ...routes,
  })
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return { ...api, memory }
}

describe('the alert bell', () => {
  it('shows the unread count and opens the booking an alert is about, marking it read', async () => {
    let items = [alert('a1'), alert('a2', { kind: 'booking_paid', title: 'Paid: AC cleaning', read: true })]
    const { calls, memory } = await renderAt('/provider/settings', {
      'GET /api/v1/notifications': () => ({ status: 200, body: page(items) }),
      'POST /api/v1/notifications/a1/read': () => { items = items.map((a) => ({ ...a, read: true })); return { status: 200, body: page(items) } },
    })
    const bells = await screen.findAllByRole('button', { name: 'Alerts, 1 unread' })
    await userEvent.click(bells[0])
    const panel = await screen.findByRole('dialog', { name: 'Alerts' })
    expect(within(panel).getByText('Paid: AC cleaning')).toBeInTheDocument()
    await userEvent.click(within(panel).getByRole('button', { name: /New request: AC cleaning/ }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider/bookings/b-1'))
    expect(calls.some((c) => c.key === 'POST /api/v1/notifications/a1/read')).toBe(true)
    expect(await screen.findAllByRole('button', { name: 'Alerts' })).not.toHaveLength(0)
  })

  it('marks everything read at once, and a chat alert opens the chat', async () => {
    let items = [alert('a1'), alert('m1', { kind: 'message', title: 'New message from Dara', body: 'Open CamCare to read and reply.', bookingId: 'b-1', conversationId: 'c-9' })]
    const { memory } = await renderAt('/provider/settings', {
      'GET /api/v1/notifications': () => ({ status: 200, body: page(items) }),
      'POST /api/v1/notifications/read-all': () => { items = items.map((a) => ({ ...a, read: true })); return { status: 200, body: page(items) } },
      'POST /api/v1/notifications/m1/read': () => ({ status: 200, body: page(items) }),
      'GET /api/v1/conversations/c-9': () => ({ status: 404, body: { title: 'x', code: 'x' } }),
      'GET /api/v1/conversations/c-9/messages': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    })
    await userEvent.click((await screen.findAllByRole('button', { name: 'Alerts, 2 unread' }))[0])
    const panel = await screen.findByRole('dialog', { name: 'Alerts' })
    await userEvent.click(within(panel).getByRole('button', { name: 'Mark all as read' }))
    await waitFor(() => expect(within(panel).queryByRole('button', { name: 'Mark all as read' })).not.toBeInTheDocument())
    await userEvent.click(within(panel).getByRole('button', { name: /New message from Dara/ }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider/chat/c-9'))
  })

  it('says what will show up when there are no alerts yet', async () => {
    await renderAt('/provider/settings', { 'GET /api/v1/notifications': () => ({ status: 200, body: page([]) }) })
    await userEvent.click((await screen.findAllByRole('button', { name: 'Alerts' }))[0])
    expect(await screen.findByText('No alerts yet')).toBeInTheDocument()
  })
})

describe('Telegram alerts in settings', () => {
  const off = { available: true, linked: false, linkedAt: null, botUsername: 'camcare_bot' }

  it('connects with a one-time link that opens the CamCare bot', async () => {
    const { calls } = await renderAt('/provider/settings', {
      'GET /api/v1/notifications': () => ({ status: 200, body: page([]) }),
      'GET /api/v1/me/telegram': () => ({ status: 200, body: off }),
      'POST /api/v1/me/telegram/link': () => ({ status: 200, body: { url: 'https://t.me/camcare_bot?start=abc123', expiresAt: '2099-01-01T00:00:00Z' } }),
    })
    expect(await screen.findByText(/Get new requests and reminders on your phone/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Connect Telegram' }))
    const open = await screen.findByRole('link', { name: 'Open Telegram' })
    expect(open).toHaveAttribute('href', 'https://t.me/camcare_bot?start=abc123')
    expect(open).toHaveAttribute('target', '_blank')
    expect(screen.getByText('Press Start in the chat with @camcare_bot.')).toBeInTheDocument()
    expect(screen.getByText('The link works once, for 10 minutes.')).toBeInTheDocument()
    expect(calls.filter((c) => c.key === 'POST /api/v1/me/telegram/link')).toHaveLength(1)
  })

  it('shows a connected Telegram and turns it off', async () => {
    let status: { available: boolean; linked: boolean; linkedAt: string | null; botUsername: string } = { ...off, linked: true, linkedAt: '2026-12-20T02:00:00Z' }
    await renderAt('/provider/settings', {
      'GET /api/v1/notifications': () => ({ status: 200, body: page([]) }),
      'GET /api/v1/me/telegram': () => ({ status: 200, body: status }),
      'DELETE /api/v1/me/telegram': () => { status = { ...off }; return { status: 200, body: status } },
    })
    expect(await screen.findByText('Connected')).toBeInTheDocument()
    expect(screen.getByText(/never include the customer's address/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Turn off' }))
    expect(await screen.findByRole('button', { name: 'Connect Telegram' })).toBeInTheDocument()
  })

  it('explains when the server has no Telegram bot', async () => {
    await renderAt('/provider/settings', {
      'GET /api/v1/notifications': () => ({ status: 200, body: page([]) }),
      'GET /api/v1/me/telegram': () => ({ status: 200, body: { available: false, linked: false, linkedAt: null, botUsername: null } }),
    })
    expect(await screen.findByText(/not switched on for this CamCare server yet/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Connect Telegram' })).not.toBeInTheDocument()
  })
})

describe('the answer-by time', () => {
  it('uses the time the server gives, which pauses overnight', () => {
    expect(deadline(booking({ respondBy: '2026-12-17T01:00:00Z' }))!.toISOString()).toBe('2026-12-17T01:00:00.000Z')
  })

  it('shows a long overnight wait as the clock time it ends', () => {
    const t = i18n.getFixedT('en')
    expect(countdownText(booking({ respondBy: '2026-12-17T01:00:00Z' }), 600, t)).toBe('Answer by 17 Dec, 8:00\u00a0AM')
    expect(countdownText(booking({ respondBy: '2026-12-17T01:00:00Z' }), 75, t)).toBe('Answer within 1 h 15 min')
  })
})
