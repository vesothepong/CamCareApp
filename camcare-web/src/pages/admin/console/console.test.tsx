import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import type { AdminBooking, AdminOverview, AdminUser } from '@/lib/admin'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => vi.unstubAllGlobals())

const days = Array.from({ length: 14 }, (_, i) => ({ day: `2026-12-${String(i + 3).padStart(2, '0')}`, currency: 'USD', paid: i === 13 ? 80 : i * 5, commission: i, bookings: i % 3 }))
const overview: AdminOverview = {
  attention: { pendingApplications: 2, lateRequests: 1, disputes: 0, awaitingConfirmation: 3, paymentPending: 0, openReports: 1, payoutsDue: 2, refundsToSend: 3 },
  bookingsByStatus: { requested: 4, paid: 2, completed: 10 },
  activeBookings: 6, bookingsToday: 3,
  money: [{ currency: 'USD', paidToday: 80, paid7Days: 300, paid30Days: 1200.5, commission30Days: 144.06, payments30Days: 31 }],
  days, users: { customers: 120, verifiedProviders: 14, newSince: 9 }, generatedAt: new Date().toISOString(),
}
const booking = (n: number): AdminBooking => ({
  id: `b${n}`, code: `CC-${1000 + n}`, status: 'requested', bookingType: 'fixed_price', serviceTitle: 'Deep clean', customerId: 'c', customerName: 'Srey Pov',
  providerId: 'p', providerName: 'Sparkle Cleaners', scheduledStart: null, total: 40, currency: 'USD', createdAt: '2026-12-16T02:00:00Z',
})
const provider: AdminUser = { id: 'u1', displayName: 'Sokha', phone: '+85512600100', email: null, roles: ['customer', 'provider'], status: 'active', providerStatus: 'verified', businessName: 'Sparkle Cleaners', createdAt: '2026-12-01T00:00:00Z' }
const adminUser: AdminUser = { id: 'u0', displayName: 'Admin', phone: null, email: 'admin@camcare.local', roles: ['admin'], status: 'active', providerStatus: null, businessName: null, createdAt: '2026-11-01T00:00:00Z' }

function admin(routes: Parameters<typeof fakeApi>[0]) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['admin'], { email: 'admin@camcare.local', mfaEnabled: true }) }),
    'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
    ...routes,
  })
}

async function renderApp(path: string) {
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return memory
}

const urls = () => vi.mocked(fetch).mock.calls.map((c) => String(c[0]))

describe('admin overview', () => {
  it('leads with what needs attention, then money, the 14 days and bookings in motion', async () => {
    admin({ 'GET /api/v1/admin/overview': () => ({ status: 200, body: overview }) })
    await renderApp('/admin')
    const attention = await screen.findByRole('region', { name: 'Needs attention' })
    expect(within(attention).getByRole('link', { name: /2\s*Provider applications waiting/ })).toHaveAttribute('href', '/admin/applications')
    expect(within(attention).getByRole('link', { name: /1\s*Requests that expire/ })).toHaveAttribute('href', '/admin/bookings?status=requested')
    expect(within(attention).getByRole('link', { name: /2\s*Providers waiting for a payout/ })).toHaveAttribute('href', '/admin/money')
    expect(within(attention).getByRole('link', { name: /3\s*Refunds to send/ })).toHaveAttribute('href', '/admin/money')
    const money = screen.getByRole('region', { name: 'Money paid by customers' })
    expect(within(money).getByText('$1,200.50')).toBeInTheDocument()
    expect(within(money).getByText('$144.06')).toBeInTheDocument()
    expect(within(money).getByText('31 payments')).toBeInTheDocument()
    expect(screen.getAllByRole('listitem').filter((li) => /new booking/.test(li.getAttribute('aria-label') ?? ''))).toHaveLength(14)
    expect(screen.getByRole('link', { name: /New request\s*4/ })).toHaveAttribute('href', '/admin/bookings?status=requested')
    expect(screen.queryByText('Visit booked')).not.toBeInTheDocument()
  })

  it('still counts an old booking that has a visit booked', async () => {
    admin({ 'GET /api/v1/admin/overview': () => ({ status: 200, body: { ...overview, bookingsByStatus: { ...overview.bookingsByStatus, inspection_scheduled: 1 } } }) })
    await renderApp('/admin')
    expect(await screen.findByRole('link', { name: /Visit booked\s*1/ })).toHaveAttribute('href', '/admin/bookings?status=inspection_scheduled')
  })
})

describe('admin lists', () => {
  it('searches bookings by phone, keeps the search in the address, and pages through', async () => {
    admin({ 'GET /api/v1/admin/bookings': (_init, url) => {
      const page = Number(new URL(url, 'http://x').searchParams.get('page') ?? 1)
      return { status: 200, body: { items: [booking(page)], total: 30, page, pageSize: 25 } }
    } })
    const memory = await renderApp('/admin/bookings')
    expect(await screen.findByText('CC-1001')).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Search code, name or phone'), '012600200')
    await waitFor(() => expect(memory.state.location.search).toBe('?q=012600200'))
    await waitFor(() => expect(urls().some((u) => u.includes('q=012600200'))).toBe(true))
    expect(screen.getByText('1–25 of 30')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Next page' }))
    expect(await screen.findByText('CC-1002')).toBeInTheDocument()
    expect(memory.state.location.search).toBe('?q=012600200&page=2')
    await userEvent.selectOptions(screen.getByLabelText('Status'), 'disputed')
    await waitFor(() => expect(memory.state.location.search).toBe('?q=012600200&status=disputed'))
  })

  it('suspends a provider after asking, and never offers it for admins', async () => {
    let posted: unknown = null
    admin({
      'GET /api/v1/admin/users': () => ({ status: 200, body: { items: [posted ? { ...provider, status: 'suspended', providerStatus: 'suspended' } : provider, adminUser], total: 2, page: 1, pageSize: 25 } }),
      'POST /api/v1/admin/users/u1/status': (init) => {
        posted = JSON.parse(String(init.body))
        return { status: 200, body: { ...provider, status: 'suspended', providerStatus: 'suspended' } }
      },
    })
    await renderApp('/admin/users')
    expect(await screen.findByText('Sparkle Cleaners · Approved')).toBeInTheDocument()
    expect(screen.getByText('012 600 100')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Suspend Admin' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Suspend Sokha' }))
    const dialog = await screen.findByRole('dialog', { name: 'Suspend Sokha?' })
    expect(within(dialog).getByText(/disappear from search/)).toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: 'Suspend' }))
    expect(await screen.findByRole('button', { name: 'Reinstate Sokha' })).toBeInTheDocument()
    expect(posted).toEqual({ suspend: true })
  })

  it('filters users by kind of account', async () => {
    const memory = await (admin({ 'GET /api/v1/admin/users': () => ({ status: 200, body: { items: [provider], total: 1, page: 1, pageSize: 25 } }) }), renderApp('/admin/users'))
    await screen.findByText('Sokha')
    await userEvent.click(screen.getByRole('tab', { name: 'Providers' }))
    await waitFor(() => expect(memory.state.location.search).toBe('?role=provider'))
    expect(screen.getByRole('tab', { name: 'Providers' })).toHaveAttribute('aria-selected', 'true')
  })
})
