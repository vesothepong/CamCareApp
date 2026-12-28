import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { priceValidUntil, quotationFee, type Booking, type Quotation } from '@/lib/bookings'
import { booking } from '@/test/bookingData'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'
import { groupBookings } from '@/pages/provider/bookings/BookingsPage'
import { lineErrors } from './SendPriceDialog'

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

describe('price lines', () => {
  it('follow the backend rules', () => {
    const line = { description: 'Labour', price: '30' }
    expect(lineErrors(line)).toEqual({ description: false, price: false })
    expect(lineErrors({ ...line, price: '1.555' }).price).toBe(true)
    expect(lineErrors({ ...line, price: '-1' }).price).toBe(true)
    expect(lineErrors({ ...line, price: '' }).price).toBe(true)
    expect(lineErrors({ ...line, description: '  ' }).description).toBe(true)
  })

  it('stay open for 3 days, but never past the start of the job', () => {
    const now = Date.parse('2026-12-20T00:00:00Z')
    expect(priceValidUntil(Date.parse('2026-12-21T02:00:00Z'), now)).toBe('2026-12-21T02:00:00.000Z')
    expect(priceValidUntil(Date.parse('2026-12-28T02:00:00Z'), now)).toBe('2026-12-23T00:00:00.000Z')
  })
})

describe('the fee on a price', () => {
  it('is taken on everything except parts, rounded to cents', () => {
    expect(quotationFee([{ kind: 'labor', amount: 10 }, { kind: 'material', amount: 5 }], 12)).toBe(1.2)
    expect(quotationFee([{ kind: 'labor', amount: 0.04 }], 12)).toBe(0)
    expect(quotationFee([{ kind: 'inspection', amount: 4.38 }, { kind: 'extra', amount: 1 }], 12)).toBe(0.65)
  })
})

describe('sending a price', () => {
  const asked = (extra: Partial<Booking> = {}) => booking({ bookingType: 'quote_based', total: null, serviceTitle: 'AC repair', scheduledStart: '2030-01-15T07:00:00Z', scheduledEnd: '2030-01-15T09:00:00Z', ...extra })

  it('shows what the customer pays, what the provider receives, the promise, and another job at that time', async () => {
    provider(asked(), null, {
      'GET /api/v1/bookings/b1/quotation/check': () => ({ status: 200, body: { commissionRate: 12, clashStart: '2030-01-15T07:00:00Z', clashEnd: '2030-01-15T09:00:00Z' } }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Send price' }))
    const form = await screen.findByRole('dialog', { name: 'Send a price to Dara Sok' })
    await userEvent.type(await within(form).findByLabelText('Price (USD)'), '10')
    expect(within(form).getByText('Dara Sok pays')).toBeInTheDocument()
    expect(await within(form).findByText('$8.80')).toBeInTheDocument()
    expect(within(form).getByText(/you promise to do this job for \$10\.00/)).toBeInTheDocument()
    expect(within(form).getByText(/You already have a job on .*2:00.PM–4:00.PM/)).toBeInTheDocument()
    expect(within(form).getByRole('button', { name: 'Send $10.00 to Dara Sok' })).toBeDisabled()
  })

  it('sends the work, the parts and the time the customer asked for', async () => {
    const { calls } = provider(asked(), null, {
      'POST /api/v1/bookings/b1/quotation': () => ({ status: 200, body: { ...sent, status: 'pending', versions: [{ ...sent.versions[0], status: 'pending' }] } }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Send price' }))
    const form = await screen.findByRole('dialog')
    const work = await within(form).findByRole('listitem', { name: 'Work 1' })
    expect(within(work).getByLabelText('What you do')).toHaveValue('AC repair')
    await userEvent.type(within(work).getByLabelText('Price (USD)'), '10')
    await userEvent.click(within(form).getByRole('button', { name: 'Add a part' }))
    const part = within(form).getByRole('listitem', { name: 'Part 1' })
    await userEvent.type(within(part).getByLabelText('Price (USD)'), '5')
    await userEvent.click(within(form).getByRole('button', { name: 'Send $15.00 to Dara Sok' }))
    expect(await within(part).findByText('Say what this is.')).toBeInTheDocument()
    await userEvent.type(within(part).getByLabelText('What you buy'), 'Drain pipe')
    await userEvent.click(within(form).getByRole('button', { name: 'Send $15.00 to Dara Sok' }))

    expect(await screen.findByText('Price sent. Dara Sok has been told.')).toBeInTheDocument()
    const body = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/quotation')!.init.body))
    expect(body.lines).toEqual([
      { kind: 'labor', description: 'AC repair', quantity: 1, unitPrice: 10 },
      { kind: 'material', description: 'Drain pipe', quantity: 1, unitPrice: 5 },
    ])
    expect(body.proposedStart).toBe('2030-01-15T14:00:00+07:00')
    expect(new Date(body.proposedEnd).toISOString()).toBe('2030-01-15T09:00:00.000Z')
  })

  it('lets the provider choose another time in Cambodia time', async () => {
    const { calls } = provider(asked(), null, {
      'POST /api/v1/bookings/b1/quotation': () => ({ status: 200, body: sent }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Send price' }))
    const form = await screen.findByRole('dialog')
    await userEvent.type(await within(form).findByLabelText('Price (USD)'), '10')
    await userEvent.click(within(form).getByRole('button', { name: 'Change' }))
    const start = within(form).getByLabelText('Start time')
    await userEvent.click(start)
    await userEvent.keyboard('330p{Enter}')
    await userEvent.selectOptions(within(form).getByLabelText('How long'), '3 h')
    await userEvent.click(within(form).getByRole('button', { name: /^Send \$10/ }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/quotation')).toBe(true))
    const body = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/quotation')!.init.body))
    expect(body.proposedStart).toBe('2030-01-15T15:30:00+07:00')
    expect(new Date(body.proposedEnd).toISOString()).toBe('2030-01-15T11:30:00.000Z')
  })

  it('changes only the time, and keeps the price and its lines', async () => {
    const start = '2030-01-15T07:00:00Z' // 2:00 PM in Phnom Penh
    const waiting: Quotation = { ...sent, status: 'pending', versions: [{ ...sent.versions[0], status: 'pending', proposedStart: start, proposedEnd: '2030-01-15T09:00:00Z' }] }
    const { calls } = provider(asked({ status: 'quoted', quotationStatus: 'pending' }), waiting, {
      'POST /api/v1/bookings/b1/quotation': () => ({ status: 200, body: waiting }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Change time' }))
    const form = await screen.findByRole('dialog', { name: 'Change the time' })
    expect(await within(form).findByText('The price stays $85.00.')).toBeInTheDocument()
    await userEvent.click(within(form).getByRole('button', { name: 'Send the new time to Dara Sok' }))
    expect(await within(form).findByText('This is the time it has now. Choose another start time.')).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/quotation')).toBe(false)
    await userEvent.click(within(form).getByLabelText('Start time'))
    await userEvent.keyboard('230p{Enter}')
    await userEvent.click(within(form).getByRole('button', { name: 'Send the new time to Dara Sok' }))
    expect(await screen.findByText('New time sent. Dara Sok has been told.')).toBeInTheDocument()
    const body = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/quotation')!.init.body))
    expect(body.proposedStart).toBe('2030-01-15T14:30:00+07:00')
    expect(body.note).toBe('Includes gas refill')
    expect(body.lines).toEqual(waiting.versions[0].lines.map(({ kind, description, quantity, unitPrice }) => ({ kind, description, quantity, unitPrice })))
  })

  it('has no Change time while the customer waits for a first or a new price', async () => {
    provider(asked({ status: 'quoted', quotationStatus: 'revision_requested' }), sent)
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByRole('button', { name: 'Send a new price' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Change time' })).not.toBeInTheDocument()
  })

  it('fills in the last price when the provider sends a new one', async () => {
    provider(asked({ status: 'quoted', quotationStatus: 'revision_requested' }), sent)
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/The customer asked for a new price/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Send a new price' }))
    const form = await screen.findByRole('dialog')
    expect(await within(form).findByDisplayValue('45')).toBeInTheDocument()
    expect(within(form).getAllByRole('listitem', { name: /^Work \d/ })).toHaveLength(2)
    expect(within(form).getAllByRole('listitem', { name: /^Part \d/ })).toHaveLength(1)
    expect(within(form).getByRole('button', { name: 'Send $85.00 to Dara Sok' })).toBeEnabled()
  })

  it('puts a booking whose customer asked for a new price under "To do"', () => {
    const groups = groupBookings([booking({ status: 'quoted', bookingType: 'quote_based', quotationStatus: 'revision_requested' }),
      booking({ id: 'b2', status: 'quoted', bookingType: 'quote_based', quotationStatus: 'pending' })])
    expect(groups.action.map((b) => b.id)).toEqual(['b1'])
    expect(groups.waiting.map((b) => b.id)).toEqual(['b2'])
  })
})
