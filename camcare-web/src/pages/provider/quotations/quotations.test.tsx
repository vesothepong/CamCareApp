import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { quotationFee, type Booking, type Quotation } from '@/lib/bookings'
import { booking } from '@/test/bookingData'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'
import { groupBookings } from '@/pages/provider/bookings/BookingsPage'
import { lineErrors } from './QuotationBuilderPage'

afterEach(() => vi.unstubAllGlobals())

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }
const inFuture = (days: number) => new Date(Date.now() + days * 864e5).toISOString()

const sent: Quotation = {
  id: 'q1', bookingId: 'b1', status: 'revision_requested',
  versions: [{
    id: 'v1', versionNo: 1, status: 'revision_requested', total: 85, currency: 'USD', validUntil: inFuture(3), note: 'Includes gas refill',
    proposedStart: inFuture(4), proposedEnd: inFuture(4), createdAt: inFuture(-1),
    lines: [
      { kind: 'labor', description: 'Labour', quantity: 1.5, unitPrice: 30, amount: 45 },
      { kind: 'material', description: 'Drain pipe', quantity: 1, unitPrice: 30, amount: 30 },
      { kind: 'inspection', description: 'Inspection fee', quantity: 1, unitPrice: 10, amount: 10 },
    ],
  }],
}

function provider(b: Booking, quotation: Quotation | null, routes: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    [`GET /api/v1/bookings/${b.id}`]: () => ({ status: 200, body: b }),
    [`GET /api/v1/bookings/${b.id}/quotation`]: () => (quotation ? { status: 200, body: quotation } : { status: 404, body: { code: 'quotation.not_found' } }),
    'GET /api/v1/bookings': () => ({ status: 200, body: { items: [b], total: 1, page: 1, pageSize: 50 } }),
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

describe('quotation lines', () => {
  it('follow the backend rules for quantities and prices', () => {
    const line = { key: 1, kind: 'labor' as const, description: 'Labour', quantity: '1.5', unitPrice: '30' }
    expect(lineErrors(line)).toEqual({ description: false, quantity: false, unitPrice: false })
    expect(lineErrors({ ...line, quantity: '0' }).quantity).toBe(true)
    expect(lineErrors({ ...line, quantity: '1.555' }).quantity).toBe(true)
    expect(lineErrors({ ...line, unitPrice: '-1' }).unitPrice).toBe(true)
    expect(lineErrors({ ...line, unitPrice: '0' }).unitPrice).toBe(false)
    expect(lineErrors({ ...line, description: '  ' }).description).toBe(true)
  })
})

describe('the fee on a quotation', () => {
  it('is taken on everything except parts, rounded to cents', () => {
    expect(quotationFee([{ kind: 'labor', amount: 10 }, { kind: 'material', amount: 5 }], 12)).toBe(1.2)
    expect(quotationFee([{ kind: 'labor', amount: 0.04 }], 12)).toBe(0)
    expect(quotationFee([{ kind: 'inspection', amount: 4.38 }, { kind: 'extra', amount: 1 }], 12)).toBe(0.65)
  })
})

describe('sending a quotation', () => {
  it('shows what the provider receives, and warns about another job at that time', async () => {
    const b = booking({ status: 'accepted', bookingType: 'quote_based', total: null, addressLine: 'House 12' })
    provider(b, null, {
      'GET /api/v1/bookings/b1/quotation/check': () => ({ status: 200, body: { commissionRate: 12, clashStart: '2026-12-18T02:00:00Z', clashEnd: '2026-12-18T04:00:00Z' } }),
    })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('I need to see the problem first')).toBeInTheDocument()
    expect(screen.getByText('I already know the price')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('link', { name: 'Send a quotation' }))
    await userEvent.type(await screen.findByLabelText('Price each (USD)'), '10')
    expect(await screen.findByText('You receive')).toBeInTheDocument()
    expect(screen.getByText('$8.80')).toBeInTheDocument()
    expect(screen.getByText(/You already have a job on .*9:00 AM–11:00 AM/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Send quotation' })).toBeEnabled()
  })

  it('builds a quotation line by line, totals it, and sends it in Cambodia time', async () => {
    const b = booking({ status: 'inspection_scheduled', bookingType: 'quote_based', total: null, serviceTitle: 'AC check and quote', addressLine: 'House 12' })
    const { calls } = provider(b, null, {
      'POST /api/v1/bookings/b1/quotation': () => ({ status: 200, body: { ...sent, status: 'pending', versions: [{ ...sent.versions[0], status: 'pending' }] } }),
    })
    const memory = await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('link', { name: 'Send a quotation' }))
    expect(await screen.findByRole('heading', { name: 'Quotation for AC check and quote' })).toBeInTheDocument()

    const first = screen.getByRole('listitem', { name: 'Line 1' })
    expect(within(first).getByLabelText('Description')).toHaveValue('AC check and quote')
    await userEvent.type(within(first).getByLabelText('Price each (USD)'), '30')
    await userEvent.clear(within(first).getByLabelText('Quantity'))
    await userEvent.type(within(first).getByLabelText('Quantity'), '1.5')

    await userEvent.click(screen.getByRole('button', { name: 'Add a line' }))
    const second = screen.getByRole('listitem', { name: 'Line 2' })
    await userEvent.click(screen.getByRole('button', { name: 'Send quotation' }))
    expect(await within(second).findByText('Describe this line.')).toBeInTheDocument()
    await userEvent.type(within(second).getByLabelText('Description'), 'Drain pipe')
    await userEvent.type(within(second).getByLabelText('Price each (USD)'), '30')
    expect(screen.getByText('$75.00')).toBeInTheDocument()

    const date = screen.getByLabelText('Date')
    await userEvent.clear(date)
    await userEvent.type(date, '2030-01-15')
    const start = screen.getByLabelText('Start time')
    await userEvent.click(start)
    await userEvent.keyboard('130{Enter}')
    expect(start).toHaveTextContent('1:30 PM')
    await userEvent.selectOptions(screen.getByLabelText('How long'), '3')
    await userEvent.click(screen.getByRole('button', { name: '7 days' }))
    await userEvent.click(screen.getByRole('button', { name: 'Send quotation' }))

    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider/bookings/b1'))
    expect(await screen.findByText('Quotation sent. The customer has been told.')).toBeInTheDocument()
    const body = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/quotation')!.init.body))
    expect(body.lines).toEqual([
      { kind: 'labor', description: 'AC check and quote', quantity: 1.5, unitPrice: 30 },
      { kind: 'material', description: 'Drain pipe', quantity: 1, unitPrice: 30 },
    ])
    expect(body.proposedStart).toBe('2030-01-15T13:30:00+07:00')
    expect(new Date(body.proposedEnd).toISOString()).toBe('2030-01-15T09:30:00.000Z')
    const validMs = new Date(body.validUntil).getTime() - Date.now()
    expect(validMs).toBeGreaterThan(6.9 * 864e5)
    expect(validMs).toBeLessThanOrEqual(7 * 864e5)
    expect(body.note).toBeNull()
  })

  it('shows a request for a new price, and prefills version 2 from version 1', async () => {
    const b = booking({ status: 'quoted', bookingType: 'quote_based', quotationStatus: 'revision_requested', total: null, addressLine: 'House 12' })
    provider(b, sent)
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('The customer asked for a new price. Change the quotation and send a new version.')).toBeInTheDocument()
    expect(screen.getAllByText('New price asked').length).toBeGreaterThan(0)
    expect(screen.getByText('$85.00')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('link', { name: 'Send a new version' }))
    expect(await screen.findByRole('button', { name: 'Send version 2' })).toBeInTheDocument()
    expect(screen.getAllByRole('listitem', { name: /Line \d/ })).toHaveLength(3)
    expect(screen.getByDisplayValue('Includes gas refill')).toBeInTheDocument()
  })

  it('puts a booking whose customer asked for a new price under "To do"', () => {
    const groups = groupBookings([booking({ status: 'quoted', bookingType: 'quote_based', quotationStatus: 'revision_requested' }),
      booking({ id: 'b2', status: 'quoted', bookingType: 'quote_based', quotationStatus: 'pending' })])
    expect(groups.action.map((b) => b.id)).toEqual(['b1'])
    expect(groups.waiting.map((b) => b.id)).toEqual(['b2'])
  })
})
