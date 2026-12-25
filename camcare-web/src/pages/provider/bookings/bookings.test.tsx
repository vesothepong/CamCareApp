import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import type { Booking } from '@/lib/bookings'
import { booking } from '@/test/bookingData'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => { vi.unstubAllGlobals(); vi.useRealTimers() })

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }

function provider(list: Booking[], routes: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/bookings': () => ({ status: 200, body: { items: list, total: list.length, page: 1, pageSize: 50 } }),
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

  it('hides the exact address until the request is accepted', async () => {
    provider([booking()])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText(/The exact address appears once you accept/)).toBeInTheDocument()
  })

  it('links to the place on the map once the address is shown', async () => {
    provider([booking({ status: 'paid', addressLine: 'House 13', latitude: 11.57, longitude: 104.9 })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByRole('link', { name: 'Open in Google Maps' })).toHaveAttribute('href', 'https://www.google.com/maps/dir/?api=1&destination=11.57,104.9')
  })

  it('asks the customer when the visit is at another time than theirs, and needs a reason to move a booked one', async () => {
    const visit = booking({ status: 'inspection_scheduled', bookingType: 'quote_based', addressLine: 'House 12', scheduledStart: '2030-01-15T02:00:00Z', scheduledEnd: '2030-01-15T03:00:00Z' })
    const { calls } = provider([visit], {
      'POST /api/v1/bookings/b1/inspection': () => ({ status: 200, body: { ...visit, proposedVisitStart: '2030-01-15T08:00:00Z', proposedVisitEnd: '2030-01-15T09:00:00Z', proposedVisitReason: 'Running late' } }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Ask for a new time' }))
    expect(screen.getByText(/It stays at that time until the customer accepts/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Ask the customer' }))
    expect(screen.getByText('The visit is already at that time. Choose another time.')).toBeInTheDocument()
    expect(screen.getByText('Tell the customer why.')).toBeInTheDocument()
    await userEvent.click(screen.getByLabelText('Start time'))
    await userEvent.keyboard('300p{Enter}')
    await userEvent.type(screen.getByLabelText('Reason for the customer'), 'Running late')
    await userEvent.click(screen.getByRole('button', { name: 'Ask the customer' }))
    expect(await screen.findByText('Sent. The customer decides about the new time.')).toBeInTheDocument()
    const body = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/inspection')!.init.body))
    expect(body).toMatchObject({ start: '2030-01-15T15:00:00+07:00', reason: 'Running late' })
    expect(screen.getByText("Waiting for the customer's answer")).toBeInTheDocument()
    expect(screen.getByText(/^Now: .*9:00.AM$/)).toBeInTheDocument()
    expect(screen.getByText(/^You asked for: .*3:00.PM$/)).toBeInTheDocument()
  })

  it('books an inspection in Cambodia time for a quote-based request', async () => {
    const accepted = booking({ status: 'accepted', bookingType: 'quote_based', total: null, addressLine: 'House 12, St 51', scheduledStart: null, scheduledEnd: null })
    const { calls } = provider([accepted], {
      'POST /api/v1/bookings/b1/inspection': () => ({ status: 200, body: { ...accepted, status: 'inspection_scheduled' } }),
    })
    await renderApp('/provider/bookings/b1')
    await userEvent.click(await screen.findByRole('button', { name: 'Book an inspection' }))
    const date = screen.getByLabelText('Date')
    await userEvent.clear(date)
    await userEvent.type(date, '2026-12-20')
    const start = screen.getByLabelText('Start time')
    await userEvent.click(start)
    await userEvent.click(screen.getByRole('option', { name: '2:00\u00a0PM' }))
    await userEvent.click(screen.getByRole('button', { name: '90 min' }))
    await userEvent.click(screen.getByRole('button', { name: 'Book inspection' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b1/inspection')).toBe(true))
    const body = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/bookings/b1/inspection')!.init.body))
    expect(body).toEqual({ start: '2026-12-20T14:00:00+07:00', end: '2026-12-20T15:30:00+07:00', reason: null })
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

  it('explains a request that CamCare closed because the time was taken', async () => {
    provider([booking({ status: 'declined', cancelReason: 'The provider took another booking for this time.' })])
    await renderApp('/provider/bookings/b1')
    expect(await screen.findByText('Reason: You took another booking for this time.')).toBeInTheDocument()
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
})
