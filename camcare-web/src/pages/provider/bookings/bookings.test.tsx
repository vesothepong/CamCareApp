import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { isPast, type Booking } from '@/lib/bookings'
import { booking } from '@/test/bookingData'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => { vi.unstubAllGlobals(); vi.useRealTimers() })

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }

/** The backend's list: what goes on or what is over, a page at a time. */
function pageOf(list: Booking[], url: string) {
  const query = new URL(url, 'http://localhost').searchParams
  const [page, pageSize] = [Number(query.get('page') ?? 1), Number(query.get('pageSize'))]
  const found = list.filter((b) => isPast(b) !== (query.get('active') === 'true') && (!query.get('status') || b.status === query.get('status')))
  return { status: 200, body: { items: found.slice((page - 1) * pageSize, page * pageSize), total: found.length, page, pageSize } }
}

function provider(list: Booking[], routes: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/bookings': (_, url) => pageOf(list, url),
    ...Object.fromEntries(list.map((b) => [`GET /api/v1/bookings/${b.id}`, () => ({ status: 200, body: b })])),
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

describe('provider bookings', () => {
  it('shows new requests on the overview, and accepts one with one tap', async () => {
    const request = booking({ createdAt: new Date(Date.now() - 30 * 60_000).toISOString() })
    const { calls } = provider([request], {
      'POST /api/v1/bookings/b1/accept': () => ({ status: 200, body: { ...request, status: 'payment_pending', serviceTitle: null, otherPartyName: null } }),
    })
    await renderApp('/provider')
    expect(await screen.findByRole('heading', { name: 'Standard clean' })).toBeInTheDocument()
    expect(screen.getByText(/Answer within 1 h 30 min/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Accept' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/accept')).toBe(true))
  })

  it('asks for a reason before declining, and sends it', async () => {
    const { calls } = provider([booking()], {
      'POST /api/v1/bookings/b1/decline': () => ({ status: 200, body: booking({ status: 'declined', cancelReason: 'Fully booked that day' }) }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Decline' }))
    await userEvent.click(screen.getByRole('button', { name: 'Decline request' }))
    expect(await screen.findByText('Tell the customer why.')).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Reason for the customer'), 'Fully booked that day')
    await userEvent.click(screen.getByRole('button', { name: 'Decline request' }))
    expect(await screen.findByText('Request declined.')).toBeInTheDocument()
    const sent = calls.find((c) => c.key === 'POST /api/v1/bookings/b1/decline')!
    expect(JSON.parse(String(sent.init.body))).toEqual({ reason: 'Fully booked that day' })
  })

  it('hides the exact address until the customer paid', async () => {
    provider([booking()])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('Daun Penh. You see the exact address after Dara Sok pays.')).toBeInTheDocument()
  })

  it('shows what a fixed-price job pays before the provider accepts', async () => {
    provider([booking({ total: 25, commissionAmount: 3, providerEarnings: 22 })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/^\$22\.00 \(.*\$25\.00.*\$3\.00/)).toBeInTheDocument()
    expect(screen.queryByText('Set by your price')).not.toBeInTheDocument()
  })

  it('says nothing about money on a request that expired without a price', async () => {
    provider([booking({ status: 'expired', total: null })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('CC-1001')).toBeInTheDocument()
    expect(screen.queryByText('You receive')).not.toBeInTheDocument()
  })

  it('links to the place on the map once the address is shown', async () => {
    provider([booking({ status: 'paid', addressLine: 'House 13', latitude: 11.57, longitude: 104.9 })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByRole('link', { name: 'Open in Google Maps' })).toHaveAttribute('href', 'https://www.google.com/maps/dir/?api=1&destination=11.57,104.9')
  })

  it('answers a price request with a price or "Can\'t do this job", never with Accept', async () => {
    const asked = booking({ bookingType: 'quote_based', total: null, distanceKm: 4, photos: ['https://files/p1.jpg'], respondBy: new Date(Date.now() + 5 * 3_600_000).toISOString() })
    const { calls } = provider([asked], {
      'GET /api/v1/bookings/b1/quotation': () => ({ status: 404, body: { code: 'quotation.not_found' } }),
      'POST /api/v1/bookings/b1/decline': () => ({ status: 200, body: { ...asked, status: 'declined', cancelReason: 'No tools' } }),
    })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByRole('button', { name: 'Send price' })).toBeEnabled()
    expect(screen.queryByRole('button', { name: 'Accept' })).not.toBeInTheDocument()
    expect(screen.getByText('Daun Penh. You see the exact address after Dara Sok pays.')).toBeInTheDocument()
    expect(screen.getByText('About 4 km from your base')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open photo 1' })).toHaveAttribute('href', 'https://files/p1.jpg')

    await userEvent.click(screen.getByRole('button', { name: "Can't do this job" }))
    const dialog = await screen.findByRole('dialog')
    await userEvent.type(within(dialog).getByLabelText('Reason for the customer'), 'No tools')
    await userEvent.click(within(dialog).getByRole('button', { name: "Can't do this job" }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/decline')).toBe(true))
  })

  it('leads from the overview to a price request instead of accepting it there', async () => {
    provider([booking({ bookingType: 'quote_based', total: null })])
    await renderApp('/provider')
    expect(await screen.findByRole('link', { name: 'See the request' })).toHaveAttribute('href', '/provider/bookings/b1')
    expect(screen.queryByRole('button', { name: 'Accept' })).not.toBeInTheDocument()
  })

  it('tells the provider to wait for the payment before going', async () => {
    provider([booking({ status: 'payment_pending', bookingType: 'quote_based' })], { 'GET /api/v1/bookings/b1/quotation': () => ({ status: 404, body: { code: 'quotation.not_found' } }) })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/Wait for the payment before you go/)).toBeInTheDocument()
  })

  it('says when several customers want one time, and still lets the provider choose', async () => {
    provider([booking({ othersWaiting: 2 })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/3 customers want this time/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Accept' })).toBeEnabled()
  })

  it('blocks accepting while the time is held for a customer who is paying', async () => {
    provider([booking({ othersWaiting: 1, timeHeld: true })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/You accepted another customer for this time/)).toBeInTheDocument()
    expect(screen.queryByText(/customers want this time/)).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Accept' })).toBeDisabled()
  })

  it.each([[true, 'You cancelled this booking.'], [false, 'The customer cancelled this booking.']])('says who cancelled (provider: %s)', async (cancelledByProvider, text) => {
    provider([booking({ status: 'cancelled', cancelReason: 'Plans changed', cancelledByProvider })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(text)).toBeInTheDocument()
  })

  it('asks for extra work during a job, then waits for the customer', async () => {
    const job = booking({ status: 'in_progress', total: 15, otherPartyName: 'Dara' })
    let items: object[] = []
    const { calls } = provider([job], {
      'GET /api/v1/bookings/b1/extra-work': () => ({ status: 200, body: { items, commissionRate: 12 } }),
      'POST /api/v1/bookings/b1/extra-work': () => {
        items = [{ id: 'x1', bookingId: 'b1', description: 'The fan motor is broken', labor: 3, parts: 5, amount: 8, currency: 'USD', status: 'asked', createdAt: new Date().toISOString() }]
        return { status: 200, body: items[0] }
      },
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Ask for extra work' }))
    const form = await screen.findByRole('dialog')
    await userEvent.click(within(form).getByRole('button', { name: 'Ask for extra work' }))
    expect(within(form).getByText('Say in a few words what else is broken.')).toBeInTheDocument()
    await userEvent.type(within(form).getByLabelText('What else is broken?'), 'The fan motor is broken')
    await userEvent.type(within(form).getByLabelText('Your work (USD)'), '3')
    await userEvent.type(within(form).getByLabelText('Parts to buy (USD)'), '5')
    expect(within(form).getByText('$7.64')).toBeInTheDocument() // 12% of the work only
    await userEvent.click(within(form).getByRole('button', { name: 'Ask Dara for $8.00' }))
    expect(await screen.findByText('Waiting for Dara')).toBeInTheDocument()
    expect(JSON.parse(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/extra-work')!.init.body as string)).toEqual({ description: 'The fan motor is broken', labor: 3, parts: 5 })
    expect(screen.getByRole('button', { name: 'Mark the job done' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Take it back' })).toBeEnabled()
  })

  it('says when the customer asked other providers too', async () => {
    provider([booking({ bookingType: 'quote_based', askedProviders: 3 })], { 'GET /api/v1/bookings/b1/quotation': () => ({ status: 404, body: { code: 'quotation.not_found' } }) })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/asked 3 providers\. A fast, fair price/)).toBeInTheDocument()
  })

  it('explains a request that closed because the customer chose another provider', async () => {
    provider([booking({ status: 'cancelled', bookingType: 'quote_based', askedProviders: 3, choseAnother: true, cancelledByProvider: false, cancelReason: 'The customer chose another provider.' })],
      { 'GET /api/v1/bookings/b1/quotation': () => ({ status: 404, body: { code: 'quotation.not_found' } }) })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/chose another provider\. You don't need to do anything/)).toBeInTheDocument()
    expect(screen.getByText('Closed')).toBeInTheDocument()
    expect(screen.queryByText(/Reason/)).not.toBeInTheDocument()
    expect(screen.queryByText(/asked 3 providers/)).not.toBeInTheDocument()
  })

  it('explains a request that CamCare closed because the time was taken', async () => {
    provider([booking({ status: 'declined', cancelReason: 'The provider took another booking for this time.' })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/another customer paid for this time/)).toBeInTheDocument()
  })

  it('keeps "Start the job" off until an hour before, and says when it opens', async () => {
    const later = new Date(Date.now() + 5 * 60 * 60_000).toISOString()
    provider([booking({ status: 'paid', scheduledStart: later, addressLine: 'House 12' })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByRole('button', { name: 'Start the job' })).toBeDisabled()
    expect(screen.getByText(/You can start from/)).toBeInTheDocument()
  })

  it('sorts bookings into tabs', async () => {
    provider([booking({ id: 'r1' }), booking({ id: 'p1', status: 'payment_pending', serviceTitle: 'Pipe repair' }), booking({ id: 'c1', status: 'completed', serviceTitle: 'Old job' })])
    await renderApp('/provider/bookings')
    expect(await screen.findByRole('heading', { name: 'Standard clean' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Pipe repair' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('tab', { name: /Waiting/ }))
    expect(await screen.findByRole('heading', { name: 'Pipe repair' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('tab', { name: /Past/ }))
    expect(await screen.findByRole('heading', { name: 'Old job' })).toBeInTheDocument()
  })

  it('shows every open job, however many came after it, and older past ones on request', async () => {
    const newer = Array.from({ length: 120 }, (_, i) => booking({ id: `n${i}`, status: 'payment_pending', serviceTitle: `Newer ${i}` }))
    const old = Array.from({ length: 25 }, (_, i) => booking({ id: `o${i}`, status: 'completed', serviceTitle: `Done ${i}` }))
    provider([...newer, booking({ id: 'first', status: 'paid', serviceTitle: 'Asked long ago' }), ...old])
    await renderApp('/provider/bookings')
    expect(await screen.findByRole('heading', { name: 'Asked long ago' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('tab', { name: /Past/ }))
    expect(await screen.findByRole('heading', { name: 'Done 19' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Done 20' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Show more' }))
    expect(await screen.findByRole('heading', { name: 'Done 24' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Show more' })).not.toBeInTheDocument()
  })

  it('tells the provider that the customer was asked about a job nobody closed', async () => {
    provider([booking({ status: 'paid', askDone: true, scheduledStart: '2026-12-01T02:00:00Z', addressLine: 'House 12' })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/We asked .+ if it was done/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Start the job' })).toBeEnabled()
  })

  const minutes = (n: number) => new Date(Date.now() + n * 60_000).toISOString()
  const paidJob = (start: number, extra: Partial<Booking> = {}) => booking({ status: 'paid', otherPartyName: 'Dara', scheduledStart: minutes(start), scheduledEnd: minutes(start + 60),
    providerConfirmedAt: null, confirmFrom: minutes(start - 120), unconfirmedFrom: minutes(start - 60), lateFrom: minutes(start + 15), ...extra })

  it('asks the provider if they are coming, and remembers the answer', async () => {
    const job = paidJob(90)
    const { calls } = provider([job], { 'POST /api/v1/bookings/b1/coming': () => ({ status: 200, body: { ...job, providerConfirmedAt: minutes(0), confirmFrom: null, unconfirmedFrom: null } }) })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/^Are you coming at/)).toBeInTheDocument()
    expect(screen.getByText(/so they don't have to worry/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: "Yes, I'm coming" }))
    expect(await screen.findByText('You said that you are coming. Dara knows it.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Yes, I'm coming" })).not.toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/coming')).toBe(true)
  })

  it('says it when the customer was told, when the provider is late, and offers to finish a forgotten job', async () => {
    provider([paidJob(30)])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/We told Dara that you haven't confirmed/)).toBeInTheDocument()
    cleanup()
    provider([paidJob(-20)])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('You are late. Dara is waiting.')).toBeInTheDocument()
    expect(screen.queryByText(/Go at the booked time/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'I finished this job' })).not.toBeInTheDocument()
    cleanup()
    const { calls } = provider([paidJob(-400)], { 'POST /api/v1/bookings/b1/done': () => ({ status: 200, body: paidJob(-400, { status: 'awaiting_confirmation' }) }) })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('Did you do this job?')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'I finished this job' }))
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: /Mark/ }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/done')).toBe(true))
  })

  it('answers "nobody came": with a few words when they came, and only after a second tap when they did not', async () => {
    const dispute = { id: 'd1', reason: 'Nobody came.', isOpen: true, decision: null, refundAmount: null, providerResponse: null, adminNote: null, createdAt: minutes(-5), decidedAt: null, kind: 'nobody_came', answerBy: minutes(115), refundIfAgreed: 15 }
    const money = { paidAmount: 15, currency: 'USD', heldByCamCare: true, cancellation: null, canReport: false, refunds: [], dispute }
    const { calls } = provider([paidJob(-40, { status: 'disputed', total: 15 })], {
      'GET /api/v1/bookings/b1/money': () => ({ status: 200, body: money }),
      'POST /api/v1/bookings/b1/nobody-came/answer': () => ({ status: 200, body: { ...money, dispute: { ...dispute, providerResponse: 'I did the job, forgot to start' } } }),
    })
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByRole('heading', { name: "Dara says you didn't come" })).toBeInTheDocument()
    expect(screen.getByText(/Without an answer, Dara gets all \$15\.00 back and you get 2 marks/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: "That's right, I didn't come" }))
    expect(screen.getByRole('button', { name: 'Give the money back' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Back' }))
    await userEvent.click(screen.getByRole('button', { name: 'I came' }))
    await userEvent.click(screen.getByRole('button', { name: 'Send answer' }))
    expect(await screen.findByText('Write at least 10 characters.')).toBeInTheDocument()
    expect(calls.some((c) => c.key.includes('nobody-came'))).toBe(false)
    await userEvent.type(screen.getByLabelText('What happened?'), 'I did the job, forgot to start')
    await userEvent.click(screen.getByRole('button', { name: 'Send answer' }))
    expect(await screen.findByText(/CamCare reads both sides and decides/)).toBeInTheDocument()
    const sent = calls.find((c) => c.key === 'POST /api/v1/bookings/b1/nobody-came/answer')!
    expect((sent.init.body as FormData).get('came')).toBe('true')
  })
})
