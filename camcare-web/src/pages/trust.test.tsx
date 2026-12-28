import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import type { Booking } from '@/lib/bookings'
import type { BookingMoney } from '@/lib/money'
import type { AdminReport, AdminReview, MyPhotos } from '@/lib/trust'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

// jsdom cannot draw images, so the photo is "prepared" as a small JPEG blob.
vi.mock('@/lib/chat', async (original) => ({
  ...(await original<typeof import('@/lib/chat')>()),
  preparePhoto: async () => new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0])], { type: 'image/jpeg' }),
}))

afterEach(() => vi.unstubAllGlobals())

const me = sampleMe(['customer', 'provider'])
const application = { providerId: me.id, status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }
const body = (init: RequestInit) => JSON.parse(String(init.body)) as Record<string, unknown>

async function renderApp(path: string, routes: Parameters<typeof fakeApi>[0], roles = ['customer', 'provider'], extra: Record<string, unknown> = {}) {
  const api = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(roles, extra) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: application }),
    'GET /api/v1/conversations': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/notifications': () => ({ status: 200, body: { items: [], total: 0, unread: 0, page: 1, pageSize: 30 } }),
    'GET /api/v1/me/telegram': () => ({ status: 200, body: { available: false, linked: false, linkedAt: null, botUsername: null } }),
    'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
    'GET /api/v1/reports/mine': () => ({ status: 200, body: [] }),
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

const photo = (id: string, kind: 'profile' | 'work', caption: string | null = null) => ({ id, kind, url: `/api/v1/files/${id}.jpg`, caption, createdAt: '2026-12-20T00:00:00Z' })

describe('provider photos', () => {
  it('adds a profile photo and a captioned work photo, and removes one', async () => {
    const user = userEvent.setup()
    let mine: MyPhotos = { profile: null, work: [], maxWork: 8 }
    const { calls } = await renderApp('/provider/settings', {
      'GET /api/v1/provider/photos': () => ({ status: 200, body: mine }),
      'POST /api/v1/provider/photos': (init) => {
        const form = init.body as FormData
        mine = form.get('kind') === 'profile'
          ? { ...mine, profile: photo('p1', 'profile') }
          : { ...mine, work: [...mine.work, photo(`w${mine.work.length + 1}`, 'work', (form.get('caption') as string | null) ?? null)] }
        return { status: 200, body: mine }
      },
      'DELETE /api/v1/provider/photos/w1': () => { mine = { ...mine, work: [] }; return { status: 200, body: mine } },
    })

    const card = (await screen.findByRole('heading', { name: 'Photos' })).closest('div')!
    expect(within(card).getByText('No work photos yet. Photos of finished jobs help customers choose you.')).toBeInTheDocument()
    await user.upload(within(card).getByLabelText('Add a profile photo'), new File(['x'], 'me.jpg', { type: 'image/jpeg' }))
    expect(await within(card).findByRole('img', { name: 'Profile photo' })).toHaveAttribute('src', '/api/v1/files/p1.jpg')
    expect(within(card).getByRole('button', { name: 'Change photo' })).toBeInTheDocument()

    await user.type(within(card).getByLabelText('Caption (optional)'), 'Indoor unit, before and after')
    await user.upload(within(card).getByLabelText('Add a work photo'), new File(['x'], 'job.jpg', { type: 'image/jpeg' }))
    expect(await within(card).findByRole('img', { name: 'Indoor unit, before and after' })).toBeInTheDocument()
    expect(within(card).getByText('1 of 8')).toBeInTheDocument()
    expect(within(card).getByLabelText('Caption (optional)')).toHaveValue('')
    const posted = calls.filter((c) => c.key === 'POST /api/v1/provider/photos').map((c) => c.init.body as FormData)
    expect(posted.map((f) => f.get('kind'))).toEqual(['profile', 'work'])
    expect(posted[1].get('caption')).toBe('Indoor unit, before and after')

    await user.click(within(card).getByRole('button', { name: 'Remove work photo 1' }))
    expect(await within(card).findByText('0 of 8')).toBeInTheDocument()
  })

  it('stops at 8 work photos and says how to add another', async () => {
    const full: MyPhotos = { profile: photo('p1', 'profile'), work: Array.from({ length: 8 }, (_, i) => photo(`w${i}`, 'work')), maxWork: 8 }
    await renderApp('/provider/settings', { 'GET /api/v1/provider/photos': () => ({ status: 200, body: full }) })
    expect(await screen.findByText('You have 8 work photos. Remove one to add another.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Add a work photo' })).not.toBeInTheDocument()
  })
})

const paidBooking: Booking = {
  id: 'b9', code: 'CC-1009', status: 'completed', bookingType: 'fixed_price', serviceId: 's', customerId: 'c', providerId: me.id,
  addressLine: 'Street 63', addressDistrict: 'Chamkar Mon', latitude: null, longitude: null, problemDescription: null, scheduledStart: '2026-12-20T02:00:00Z', scheduledEnd: '2026-12-20T04:00:00Z',
  total: 40, currency: 'USD', commissionAmount: 4.8, providerEarnings: 35.2, cancelReason: null, createdAt: '2026-12-18T00:00:00Z', statusChangedAt: '2026-12-20T05:00:00Z',
  serviceTitle: 'Deep clean', otherPartyName: 'Srey Pov', quotationStatus: null,
}
const noMoney: BookingMoney = { paidAmount: 40, currency: 'USD', heldByCamCare: false, cancellation: null, canReport: false, refunds: [], dispute: null }

describe('reporting a customer', () => {
  it('needs a reason, warns to call 117 for a safety worry, and then shows the report is with an admin', async () => {
    const user = userEvent.setup()
    const sent = { id: 'r1', bookingId: 'b9', bookingCode: 'CC-1009', reviewId: null, reason: 'unsafe', status: 'open', createdAt: '2026-12-21T00:00:00Z', closedAt: null }
    let mine: typeof sent[] = []
    const { calls } = await renderApp('/provider/bookings/b9', {
      'GET /api/v1/bookings/b9': () => ({ status: 200, body: paidBooking }),
      'GET /api/v1/bookings/b9/money': () => ({ status: 200, body: noMoney }),
      'GET /api/v1/reports/mine': () => ({ status: 200, body: mine }),
      'POST /api/v1/reports': () => { mine = [sent]; return { status: 200, body: sent } },
    })
    await user.click(await screen.findByRole('button', { name: 'Report the customer' }))
    const dialog = await screen.findByRole('dialog', { name: 'Report Srey Pov' })
    expect(within(dialog).getByText('An admin will look at it. The customer is not told who reported them or what you wrote.')).toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(within(dialog).getByText('Choose what happened.')).toBeInTheDocument()

    await user.click(within(dialog).getByRole('radio', { name: 'I felt unsafe' }))
    expect(within(dialog).getByText('If you are in danger, call 117 first.')).toBeInTheDocument()
    await user.type(within(dialog).getByLabelText('Details'), 'He shouted at me and blocked the door.')
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))

    expect(await screen.findByText('You reported this booking. An admin will look at it and let you know.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Report the customer' })).not.toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/reports')!.init)).toEqual({ bookingId: 'b9', reason: 'unsafe', details: 'He shouted at me and blocked the door.' })
  })

  it('asks for a sentence when the reason is "something else"', async () => {
    const user = userEvent.setup()
    await renderApp('/provider/bookings/b9', {
      'GET /api/v1/bookings/b9': () => ({ status: 200, body: paidBooking }),
      'GET /api/v1/bookings/b9/money': () => ({ status: 200, body: noMoney }),
    })
    await user.click(await screen.findByRole('button', { name: 'Report the customer' }))
    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('radio', { name: 'Something else' }))
    await user.type(within(dialog).getByLabelText('Details'), 'Bad')
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(within(dialog).getAllByText('Tell us in a sentence what happened.').length).toBeGreaterThan(0)
  })
})

describe('the provider’s reviews', () => {
  it('lists reviews with their stars and reports one by its id', async () => {
    const user = userEvent.setup()
    const sent = { id: 'r2', bookingId: 'b9', bookingCode: 'CC-1009', reviewId: 'rv1', reason: 'abusive_review', status: 'open', createdAt: '2026-12-21T00:00:00Z', closedAt: null }
    let mine: typeof sent[] = []
    const { calls } = await renderApp('/provider/reviews', {
      [`GET /api/v1/providers/${me.id}/reviews`]: () => ({ status: 200, body: {
        items: [
          { id: 'rv1', authorName: 'Srey P.', rating: 1, comment: 'Thief. Call me on 012 999 888', serviceTitle: 'AC cleaning', createdAt: '2026-12-20T00:00:00Z' },
          { id: 'rv2', authorName: 'Dara C.', rating: 5, comment: null, serviceTitle: 'AC cleaning', createdAt: '2026-12-19T00:00:00Z' },
        ], total: 2, page: 1, pageSize: 20 } }),
      'GET /api/v1/reports/mine': () => ({ status: 200, body: mine }),
      'POST /api/v1/reports': () => { mine = [sent]; return { status: 200, body: sent } },
    })
    expect(await screen.findByText('2 reviews')).toBeInTheDocument()
    expect(screen.getByRole('img', { name: '1 out of 5 stars' })).toBeInTheDocument()
    expect(screen.getByText('No comment, stars only.')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Report the review by Srey P.' }))
    const dialog = await screen.findByRole('dialog', { name: 'Report this review' })
    await user.click(within(dialog).getByRole('radio', { name: 'Insults or personal details' }))
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(await screen.findByText('Reported, waiting for an admin')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/reports')!.init)).toEqual({ reviewId: 'rv1', reason: 'abusive_review' })
  })

  it('explains that reviews come once the account is verified', async () => {
    await renderApp('/provider/reviews', { [`GET /api/v1/providers/${me.id}/reviews`]: () => ({ status: 404, body: { title: 'x', code: 'provider.not_found' } }) })
    expect(await screen.findByText('Reviews appear here once your account is verified and you have finished jobs.')).toBeInTheDocument()
  })
})

const report = (extra: Partial<AdminReport>): AdminReport => ({
  id: 'r1', reason: 'pay_outside', details: 'Asked for cash next time.', status: 'open', outcome: null, decisionNote: null, createdAt: '2026-12-21T01:00:00Z', decidedAt: null,
  bookingId: 'b9', bookingCode: 'CC-1009', reporterId: 'c', reporterName: 'Srey Pov', reporterIsProvider: false, reportedUserId: 'p', reportedName: 'Sokha Cool Air',
  reportedStatus: 'active', reviewId: null, reviewRating: null, reviewComment: null, reviewHidden: null, otherReportsAgainst: 2, actionsAgainst: 1, ...extra,
})
const adminRoutes = (routes: Parameters<typeof fakeApi>[0]) => routes
const asAdmin = (path: string, routes: Parameters<typeof fakeApi>[0]) => renderApp(path, adminRoutes(routes), ['admin'], { email: 'admin@camcare.local', mfaEnabled: true })

describe('the admin report queue', () => {
  it('shows what went wrong under a low rating, without "stars only" and without "something else"', async () => {
    await renderApp('/provider/reviews', {
      [`GET /api/v1/providers/${me.id}/reviews`]: () => ({ status: 200, body: { items: [
        { id: 'rv3', authorName: 'Dara C.', rating: 3, reasons: ['late', 'other'], comment: null, serviceTitle: 'AC cleaning', createdAt: '2026-12-20T00:00:00Z' },
      ], total: 1, page: 1, pageSize: 20 } }),
      'GET /api/v1/reports/mine': () => ({ status: 200, body: [] }),
    })
    expect(await screen.findByText('Came late')).toBeInTheDocument()
    expect(screen.queryByText('Something else')).not.toBeInTheDocument()
    expect(screen.queryByText('No comment, stars only.')).not.toBeInTheDocument()
  })

  it('shows safety reports first with the history, and closes one with an outcome and a note', async () => {
    const user = userEvent.setup()
    const open = [report({ id: 'r0', reason: 'unsafe', details: 'He threatened me.', otherReportsAgainst: 0, actionsAgainst: 0 }), report({})]
    const { calls } = await asAdmin('/admin/reports', {
      'GET /api/v1/admin/reports': () => ({ status: 200, body: { items: open, total: 2, page: 1, pageSize: 25 } }),
      'POST /api/v1/admin/reports/r1/decision': () => ({ status: 200, body: report({ status: 'closed', outcome: 'warned', decisionNote: 'First warning.' }) }),
    })
    const first = (await screen.findByRole('heading', { name: 'Safety worry' })).closest('li')!
    const cards = [first, screen.getByRole('heading', { name: 'Asked to pay outside CamCare' }).closest('li')!]
    expect(first.compareDocumentPosition(cards[1]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(within(cards[1]).getByText('Customer Srey Pov reported provider Sokha Cool Air')).toBeInTheDocument()
    expect(within(cards[1]).getByText('2 other reports about Sokha Cool Air')).toBeInTheDocument()
    expect(within(cards[1]).getByText('1 earlier action')).toBeInTheDocument()
    expect(within(cards[1]).getByRole('link', { name: 'CC-1009' })).toHaveAttribute('href', '/admin/bookings?q=CC-1009')

    await user.click(within(cards[1]).getByRole('button', { name: 'Decide' }))
    const dialog = await screen.findByRole('dialog', { name: 'Decide on this report' })
    expect(within(dialog).queryByRole('radio', { name: 'Hide the review' })).not.toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Close the report' }))
    expect(within(dialog).getByText('Choose what to do.')).toBeInTheDocument()
    expect(within(dialog).getByText('Write a short note: it is kept with the decision.')).toBeInTheDocument()
    await user.click(within(dialog).getByRole('radio', { name: /Warn Sokha Cool Air/ }))
    await user.type(within(dialog).getByLabelText('Note for the record'), 'First warning.')
    await user.click(within(dialog).getByRole('button', { name: 'Close the report' }))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/reports/r1/decision')!.init)).toEqual({ outcome: 'warned', note: 'First warning.' })
  })

  it('offers "hide the review" only for a report about a review', async () => {
    const user = userEvent.setup()
    await asAdmin('/admin/reports', {
      'GET /api/v1/admin/reports': () => ({ status: 200, body: { items: [report({ reason: 'abusive_review', reviewId: 'rv1', reviewRating: 1, reviewComment: 'Thief.', reporterIsProvider: true, reporterName: 'Sokha Cool Air', reportedName: 'Srey Pov' })], total: 1, page: 1, pageSize: 25 } }),
    })
    expect(await screen.findByText('Provider Sokha Cool Air reported customer Srey Pov')).toBeInTheDocument()
    expect(screen.getByText(/Thief\./)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Decide' }))
    expect(await screen.findByRole('radio', { name: /Hide the review/ })).toBeInTheDocument()
  })

  it('says when there is nothing to look at', async () => {
    await asAdmin('/admin/reports', { 'GET /api/v1/admin/reports': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 25 } }) })
    expect(await screen.findByText('Nothing to look at. New reports appear here.')).toBeInTheDocument()
  })
})

const review = (extra: Partial<AdminReview>): AdminReview => ({
  id: 'rv1', rating: 1, comment: 'Thief. Call me on 012 999 888', createdAt: '2026-12-20T00:00:00Z', authorId: 'c', authorName: 'Srey Pov', providerId: 'p',
  providerName: 'Sokha Cool Air', bookingId: 'b9', bookingCode: 'CC-1009', hidden: false, hiddenReason: null, hiddenAt: null, openReports: 1, ...extra,
})

describe('admin review moderation', () => {
  it('hides a review with a reason and shows a hidden one again', async () => {
    const user = userEvent.setup()
    let items = [review({}), review({ id: 'rv2', rating: 4, comment: 'Fine', hidden: true, hiddenReason: 'Wrong booking', openReports: 0 })]
    const { calls } = await asAdmin('/admin/reviews', {
      'GET /api/v1/admin/reviews': () => ({ status: 200, body: { items, total: items.length, page: 1, pageSize: 25 } }),
      'POST /api/v1/admin/reviews/rv1/hide': () => { items = items.map((r) => (r.id === 'rv1' ? { ...r, hidden: true, hiddenReason: 'A phone number' } : r)); return { status: 200, body: items[0] } },
      'POST /api/v1/admin/reviews/rv2/show': () => { items = items.map((r) => (r.id === 'rv2' ? { ...r, hidden: false, hiddenReason: null } : r)); return { status: 200, body: items[1] } },
    })
    expect(await screen.findByText('1 open report')).toBeInTheDocument()
    expect(screen.getByText('Hidden: Wrong booking')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Hide the review by Srey Pov' }))
    const dialog = await screen.findByRole('dialog', { name: 'Hide this review?' })
    expect(within(dialog).getByText('It leaves the page and rating of Sokha Cool Air. Srey Pov is told it was hidden.')).toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: 'Hide' }))
    expect(within(dialog).getByText('Say why in a few words.')).toBeInTheDocument()
    await user.type(within(dialog).getByLabelText('Reason'), 'A phone number')
    await user.click(within(dialog).getByRole('button', { name: 'Hide' }))
    expect(await screen.findByText('Hidden: A phone number')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/reviews/rv1/hide')!.init)).toEqual({ reason: 'A phone number' })

    await user.click(screen.getAllByRole('button', { name: 'Show again' })[1])
    await waitFor(() => expect(screen.queryByText('Hidden: Wrong booking')).not.toBeInTheDocument())
  })

  it('filters by tab and sends the filter to the server', async () => {
    const user = userEvent.setup()
    await asAdmin('/admin/reviews', { 'GET /api/v1/admin/reviews': () => ({ status: 200, body: { items: [review({})], total: 1, page: 1, pageSize: 25 } }) })
    await screen.findByText('Sokha Cool Air')
    await user.click(await screen.findByRole('tab', { name: 'Reported' }))
    await waitFor(() => expect(vi.mocked(fetch).mock.calls.map((c) => String(c[0])).some((u) => u.includes('/admin/reviews?filter=reported'))).toBe(true))
  })
})

describe('admin photos', () => {
  it('lists a provider’s photos on the application page and removes one', async () => {
    const user = userEvent.setup()
    let photos: MyPhotos = { profile: photo('p1', 'profile'), work: [photo('w1', 'work', 'Before and after')], maxWork: 8 }
    const { calls } = await asAdmin('/admin/applications/p', {
      'GET /api/v1/admin/provider-applications/p': () => ({ status: 200, body: { providerId: 'p', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, applicantName: 'Sokha', phone: null, email: null, categoryIds: [], documents: [], history: [], submittedAt: null } }),
      'GET /api/v1/admin/categories': () => ({ status: 200, body: [] }),
      'GET /api/v1/admin/providers/p/photos': () => ({ status: 200, body: photos }),
      'DELETE /api/v1/admin/providers/p/photos/w1': () => { photos = { ...photos, work: [] }; return { status: 200, body: photos } },
    })
    const section = (await screen.findByRole('heading', { name: 'Photos' })).closest('section')!
    expect(within(section).getByRole('img', { name: 'Before and after' })).toBeInTheDocument()
    await user.click(within(section).getByRole('button', { name: 'Remove photo 2' }))
    await waitFor(() => expect(within(section).queryByRole('img', { name: 'Before and after' })).not.toBeInTheDocument())
    expect(calls.some((c) => c.key === 'DELETE /api/v1/admin/providers/p/photos/w1')).toBe(true)
  })
})
