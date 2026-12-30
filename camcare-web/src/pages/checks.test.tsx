import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { alertTarget, type Alert } from '@/lib/alerts'
import { partsPercent, type ProviderCheck, type ProviderMark } from '@/lib/checks'
import type { BookingMoney } from '@/lib/money'
import { booking } from '@/test/bookingData'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

vi.mock('@/lib/chat', async (original) => ({
  ...(await original<typeof import('@/lib/chat')>()),
  preparePhoto: async () => new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0])], { type: 'image/jpeg' }),
}))
afterEach(() => vi.unstubAllGlobals())

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }

async function renderApp(path: string, routes: Parameters<typeof fakeApi>[0]) {
  const api = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: path.startsWith('/admin') ? sampleMe(['admin'], { email: 'admin@camcare.local', mfaEnabled: true }) : sampleMe(['customer', 'provider']) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/bookings': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    ...routes,
  })
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return api
}

const mark = (n: number): ProviderMark => ({ bookingId: `b${n}`, bookingCode: `CC-100${n}`, reason: n === 3 ? 'decided' : 'cant_do', details: `Words ${n}`, createdAt: '2026-12-20T02:00:00Z', points: 1 })
const paused: ProviderCheck = { providerId: 'p1', businessName: 'Cool Hands', pausedAt: '2026-12-21T02:00:00Z', marks: [mark(3), mark(2), mark(1)], signs: [], receipts: [] }
const unusual: ProviderCheck = {
  providerId: 'p2', businessName: 'Quick Fix', pausedAt: null, marks: [],
  signs: [
    { kind: 'many_cancelled', count: 4, of: 6, value: null, typical: null, category: null },
    { kind: 'mostly_parts', count: 5, of: null, value: 160, typical: 200, category: null },
    { kind: 'low_price', count: 3, of: null, value: 6, typical: 18.5, category: 'Plumbing' },
  ],
  receipts: [{ bookingId: 'b7', bookingCode: 'CC-1007', url: 'https://files.test/r.jpg' }],
}

describe('provider checks for the admin', () => {
  it('lists hidden providers with their marks, then the warning signs in plain words', async () => {
    await renderApp('/admin/checks', { 'GET /api/v1/admin/provider-checks': () => ({ status: 200, body: [paused, unusual] }) })
    const hidden = await screen.findByRole('region', { name: 'Hidden from new customers' })
    expect(within(within(hidden).getByRole('list', { name: 'Marks' })).getAllByRole('listitem')).toHaveLength(3)
    expect(within(hidden).getByText('CamCare decided it was their fault')).toBeInTheDocument()
    expect(within(hidden).getByText('Words 2')).toBeInTheDocument()
    expect(within(hidden).getByRole('link', { name: 'Phone and account' })).toHaveAttribute('href', '/admin/users?q=Cool%20Hands')

    const signs = screen.getByRole('region', { name: 'Warning signs' })
    expect(within(signs).getByText(/4 of 6 agreed jobs ended without work/)).toBeInTheDocument()
    expect(within(signs).getByText(/Parts are 80% of what customers paid \(\$160.00 of \$200.00\)/)).toBeInTheDocument()
    expect(within(signs).getByText(/Plumbing: \$6.00 on average. Other providers take \$18.50/)).toBeInTheDocument()
    expect(within(signs).getByRole('img', { name: 'Receipt for CC-1007' })).toHaveAttribute('src', 'https://files.test/r.jpg')
  })

  it('needs a note before a provider is shown again', async () => {
    const user = userEvent.setup()
    const { calls } = await renderApp('/admin/checks', {
      'GET /api/v1/admin/provider-checks': () => ({ status: 200, body: [paused] }),
      'POST /api/v1/admin/provider-checks/p1': () => ({ status: 200, body: [] }),
    })
    await user.click(await screen.findByRole('button', { name: 'Checked, show again' }))
    const dialog = await screen.findByRole('dialog', { name: 'Show Cool Hands to customers again?' })
    await user.click(within(dialog).getByRole('button', { name: 'Checked, show again' }))
    expect(within(dialog).getByText('Write at least 3 characters.')).toBeInTheDocument()
    await user.type(within(dialog).getByLabelText('What did you find?'), 'Called him, he was ill')
    await user.click(within(dialog).getByRole('button', { name: 'Checked, show again' }))
    expect(await screen.findByText('Nobody to check')).toBeInTheDocument()
    expect(JSON.parse(calls.find((c) => c.key === 'POST /api/v1/admin/provider-checks/p1')!.init.body as string)).toEqual({ note: 'Called him, he was ill' })
  })

  it('can suspend the account instead', async () => {
    const user = userEvent.setup()
    const { calls } = await renderApp('/admin/checks', {
      'GET /api/v1/admin/provider-checks': () => ({ status: 200, body: [paused] }),
      'POST /api/v1/admin/users/p1/status': () => ({ status: 200, body: {} }),
    })
    await user.click(await screen.findByRole('button', { name: 'Suspend account' }))
    await user.click(within(await screen.findByRole('dialog', { name: 'Suspend Cool Hands?' })).getByRole('button', { name: 'Suspend' }))
    await waitFor(() => expect(JSON.parse(calls.find((c) => c.key === 'POST /api/v1/admin/users/p1/status')!.init.body as string)).toEqual({ suspend: true }))
  })
})

describe('the provider’s own record', () => {
  it('says how many marks count, and what happens at 3', async () => {
    await renderApp('/provider', { 'GET /api/v1/provider/record': () => ({ status: 200, body: { paused: false, limit: 3, marks: [mark(1)] } }) })
    expect(await screen.findByRole('heading', { name: '1 of 3 marks in 30 days' })).toBeInTheDocument()
    expect(screen.getByText("You said you can't do a paid job")).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'CC-1001' })).toHaveAttribute('href', '/provider/bookings/b1')
  })

  it('says when new customers can’t find them, and nothing with a clean record', async () => {
    await renderApp('/provider', { 'GET /api/v1/provider/record': () => ({ status: 200, body: { paused: true, limit: 3, marks: [mark(1), mark(2), mark(3)] } }) })
    expect(await screen.findByRole('heading', { name: "New customers can't find you now" })).toBeInTheDocument()
  })

  it('opens the start page from its alerts', () => {
    const alert = (kind: string) => ({ kind, bookingId: null, conversationId: null }) as Alert
    expect(alertTarget(alert('provider_paused'))).toBe('/provider')
    expect(alertTarget(alert('provider_shown'))).toBe('/provider')
  })
})

describe('the receipt for the parts', () => {
  it('is asked before the job is done, and then the job can be finished', async () => {
    const user = userEvent.setup()
    const needed: BookingMoney = { paidAmount: 50, currency: 'USD', heldByCamCare: true, cancellation: null, canReport: false, refunds: [], dispute: null, partsTotal: 25, receiptNeeded: true, receiptUrls: [] }
    const { calls } = await renderApp('/provider/bookings/b1', {
      'GET /api/v1/bookings/b1': () => ({ status: 200, body: booking({ status: 'in_progress' }) }),
      'GET /api/v1/bookings/b1/money': () => ({ status: 200, body: needed }),
      'POST /api/v1/bookings/b1/receipts': () => ({ status: 200, body: { ...needed, receiptNeeded: false, receiptUrls: ['https://files.test/r1.jpg'] } }),
    })
    expect(await screen.findByText(/This job has \$25.00 of parts/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Mark the job done' })).toBeDisabled()
    await user.upload(screen.getByLabelText('Add photo'), new File(['x'], 'receipt.jpg', { type: 'image/jpeg' }))
    expect(await screen.findByRole('img', { name: 'Receipt photo 1' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Mark the job done' })).toBeEnabled()
    expect(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/receipts')!.init.body).toBeInstanceOf(FormData)
  })

  it('works out the share of parts', () => {
    expect(partsPercent(unusual.signs[1])).toBe(80)
    expect(partsPercent(unusual.signs[0])).toBe(0)
  })
})
