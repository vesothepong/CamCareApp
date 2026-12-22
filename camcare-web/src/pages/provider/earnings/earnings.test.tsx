import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { mainCurrency, monthKey, monthLabel, shiftMonth, type Earnings } from '@/lib/earnings'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => vi.unstubAllGlobals())

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: ['c-ac'], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }
const now = monthKey()
const months = (values: number[]) => values.map((v, i) => ({ month: shiftMonth(now, i - 5), currency: 'USD', earnings: v, commission: v / 10, jobs: v > 0 ? 2 : 0 }))

const sample: Earnings = {
  month: now,
  balances: [{ currency: 'USD', earned: 310, onHold: 52.8, underReview: 0 }],
  months: months([0, 40, 120, 0, 90, 106.8]),
  items: [
    { bookingId: 'b1', bookingCode: 'CC-1001', serviceTitle: 'AC cleaning', customerName: 'Dara', state: 'on_hold', bookingStatus: 'in_progress', total: 60, commission: 7.2, earnings: 52.8, currency: 'USD', paidAt: new Date().toISOString() },
    { bookingId: 'b2', bookingCode: 'CC-1002', serviceTitle: 'Fix a leaking pipe', customerName: 'Vanna', state: 'earned', bookingStatus: 'completed', total: 61, commission: 7, earnings: 54, currency: 'USD', paidAt: new Date().toISOString() },
  ],
}

async function renderApp(path: string, earnings: (month: string | null) => Earnings) {
  const { calls } = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/conversations': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/provider/earnings': () => ({ status: 200, body: earnings(lastMonthAsked()) }),
    'GET /api/v1/provider/earnings/statement.csv': () => ({ status: 200, body: 'csv' }),
  })
  function lastMonthAsked() {
    const fetchMock = vi.mocked(fetch)
    const url = String(fetchMock.mock.calls.filter((c) => String(c[0]).includes('provider/earnings')).at(-1)?.[0] ?? '')
    return new URL(url, 'http://x').searchParams.get('month')
  }
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return { memory, calls }
}

describe('earnings helpers', () => {
  it('moves between months across the year end', () => {
    expect(shiftMonth('2026-12', 1)).toBe('2027-01')
    expect(shiftMonth('2026-01', -1)).toBe('2025-12')
    expect(shiftMonth('2026-07', -5)).toBe('2026-02')
  })

  it('names months', () => {
    expect(monthLabel('2026-12', 'en')).toBe('December 2026')
    expect(monthLabel('2026-12', 'en', true)).toBe('Dec')
  })

  it('counts months in Cambodia time', () => {
    expect(monthKey(new Date('2026-11-30T18:00:00Z'))).toBe('2026-12') // 01:00 on 1 Dec in Phnom Penh
  })

  it('charts dollars when there are any', () => {
    expect(mainCurrency({ ...sample, balances: [{ currency: 'KHR', earned: 1, onHold: 0, underReview: 0 }, ...sample.balances] })).toBe('USD')
    expect(mainCurrency({ ...sample, balances: [{ currency: 'KHR', earned: 1, onHold: 0, underReview: 0 }], months: [] })).toBe('KHR')
  })
})

describe('earnings page', () => {
  it('shows earned and on-hold money, the six months, and each paid job with the fee', async () => {
    await renderApp('/provider/earnings', () => sample)
    const money = await screen.findByRole('region', { name: 'Your money' })
    expect(within(money).getByText('$310.00')).toBeInTheDocument()
    expect(within(money).getByText('$52.80')).toBeInTheDocument()
    expect(within(money).queryByText('Under review')).not.toBeInTheDocument()

    const chart = screen.getByRole('list', { name: 'Earnings per month, in USD' })
    const bars = within(chart).getAllByRole('button')
    expect(bars).toHaveLength(6)
    expect(bars[5]).toHaveAttribute('aria-pressed', 'true')
    expect(bars[5]).toHaveAccessibleName(`${monthLabel(now, 'en')}:$107${monthLabel(now, 'en', true)}, $106.80, 2 jobs`)

    const jobs = screen.getByRole('region', { name: 'Paid jobs this month' })
    expect(within(jobs).getByText('AC cleaning')).toBeInTheDocument()
    expect(within(jobs).getByText('fee $7.20')).toBeInTheDocument()
    expect(within(jobs).getByText('of $60.00 paid')).toBeInTheDocument()
    expect(within(jobs).getByText('On hold')).toBeInTheDocument()
    expect(within(jobs).getByRole('link', { name: /AC cleaning/ })).toHaveAttribute('href', '/provider/bookings/b1')
    expect(screen.getByRole('button', { name: 'Next month' })).toBeDisabled()
  })

  it('downloads the statement of the month on screen, with the sign-in token', async () => {
    const { calls } = await renderApp('/provider/earnings', () => sample)
    await userEvent.click(await screen.findByRole('button', { name: 'Download statement' }))
    expect(await screen.findByText(`Saved camcare-earnings-${now}.csv`)).toBeInTheDocument()
    const sent = calls.find((c) => c.key === 'GET /api/v1/provider/earnings/statement.csv')!
    expect((sent.init.headers as Record<string, string>).Authorization).toBe(`Bearer ${tokens.accessToken}`)
    const url = vi.mocked(fetch).mock.calls.map((c) => String(c[0])).find((u) => u.includes('statement.csv'))
    expect(url).toContain(`month=${now}`)
  })

  it('opens the previous month, and says when it had no paid jobs', async () => {
    const before = shiftMonth(now, -1)
    const { memory } = await renderApp('/provider/earnings', (month) =>
      month === before ? { ...sample, month: before, balances: sample.balances, months: months([0, 0, 40, 120, 0, 90]), items: [] } : sample)
    await screen.findByText('AC cleaning')
    await userEvent.click(screen.getByRole('button', { name: 'Previous month' }))
    expect(await screen.findByText('No paid jobs this month')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Download statement' })).not.toBeInTheDocument()
    expect(screen.getByRole('heading', { name: monthLabel(before, 'en') })).toBeInTheDocument()
    expect(memory.state.location.search).toBe(`?month=${before}`)
    await userEvent.click(screen.getByRole('button', { name: 'Next month' }))
    await waitFor(() => expect(memory.state.location.search).toBe(''))
  })

  it('shows money under review only when there is some', async () => {
    await renderApp('/provider/earnings', () => ({ ...sample, balances: [{ currency: 'USD', earned: 10, onHold: 0, underReview: 25 }] }))
    const money = await screen.findByRole('region', { name: 'Your money' })
    expect(within(money).getByText('Under review')).toBeInTheDocument()
    expect(within(money).getByText('$25.00')).toBeInTheDocument()
  })
})
