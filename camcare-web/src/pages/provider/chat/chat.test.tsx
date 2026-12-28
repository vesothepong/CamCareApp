import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, MemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { mergeMessages, noteText, previewOf, previewText, type ChatEvent, type ChatMessage, type ConversationSummary } from '@/lib/chat'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'
import { booking } from '@/test/bookingData'
import { PriceMessage, priceState } from './cards'
import { relativeDay } from './ChatPage'

afterEach(() => vi.unstubAllGlobals())

const me = sampleMe(['customer', 'provider'])
const customerId = '0193b7a2-0000-7000-8000-0000000000c1'
const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: ['c-ac'], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }

const summary = (extra: Partial<ConversationSummary> = {}): ConversationSummary => ({
  id: 'conv-1', bookingId: 'b1', bookingCode: 'CC-1001', customerId, providerId: me.id, otherPartyName: 'Dara',
  lastMessage: 'Is 3pm OK?', lastMessageAt: new Date().toISOString(), unread: 2, createdAt: '2026-12-10T00:00:00Z', ...extra,
})

const message = (id: string, extra: Partial<ChatMessage> = {}): ChatMessage => ({
  id, conversationId: 'conv-1', senderId: customerId, kind: 'text', body: `message ${id}`, photoUrl: null, quotation: null,
  sentAt: '2026-12-15T07:00:00Z', readAt: null, ...extra,
})

function provider(routes: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: me }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/bookings': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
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

describe('chat helpers', () => {
  it('merges messages without duplicates, oldest first, keeping the newest copy', () => {
    const a = message('a', { sentAt: '2026-12-15T07:00:00Z' })
    const b = message('b', { sentAt: '2026-12-15T07:05:00Z' })
    const fresher = { ...a, photoUrl: 'https://files/new' }
    expect(mergeMessages([b], [a]).map((m) => m.id)).toEqual(['a', 'b'])
    expect(mergeMessages([a, b], [fresher])[0].photoUrl).toBe('https://files/new')
  })

  it('previews photos and quotations in words', () => {
    const words = { photo: 'Photo', quotation: 'Quotation' }
    expect(previewOf(message('p', { kind: 'photo', body: null }), words)).toBe('Photo')
    expect(previewOf(message('q', { kind: 'quotation' }), words)).toBe('Quotation')
    expect(previewOf(message('t'), words)).toBe('message t')
  })

  it('puts the backend\'s notes in the person\'s words, and leaves people\'s own words alone', () => {
    const t = (key: string, v?: { value: string }) => `${key}:${v?.value}`
    expect(noteText('Accepted the price: $15.00.', t)).toBe('chat.notes.accepted:$15.00')
    expect(noteText("Can't do this job: No tools", t)).toBe('chat.notes.cantDo:No tools')
    expect(noteText('Paid me in cash', t)).toBe('Paid me in cash')
    expect(previewText('New price: $10.00', t)).toBe('chat.notes.priceAgain:$10.00')
    expect(previewText('Accepted the price: $15.00.', t)).toBe('chat.notes.accepted:$15.00')
    expect(previewText('Price: is it negotiable?', t)).toBe('Price: is it negotiable?')
  })

  it('says "Yesterday" in Cambodia time', () => {
    const now = new Date('2026-12-16T03:00:00Z') // 10:00 in Phnom Penh
    const t = (k: string) => (k === 'chat.yesterday' ? 'Yesterday' : k)
    expect(relativeDay('2026-12-15T16:00:00Z', 'en', t, now)).toBe('Yesterday') // 23:00 on the 15th there
    expect(relativeDay('2026-12-15T17:30:00Z', 'en', t, now)).not.toBe('Yesterday') // 00:30 on the 16th: today
  })
})

describe('provider chat', () => {
  it('lists chats with the unread count, also on the Chat tab', async () => {
    provider({ 'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary(), summary({ id: 'conv-2', bookingId: null, bookingCode: null, otherPartyName: 'Vanna', unread: 0, lastMessage: null })], total: 2, page: 1, pageSize: 50 } }) })
    await renderApp('/provider/chat')
    const list = await screen.findByRole('region', { name: 'Chat' })
    expect(await within(list).findByText('Dara')).toBeInTheDocument()
    expect(within(list).getByText('Is 3pm OK?')).toBeInTheDocument()
    expect(within(list).getByText('Question before booking')).toBeInTheDocument()
    expect(screen.getAllByText('2 unread').length).toBeGreaterThan(0)
  })

  it('shows the conversation, marks it read, and sends a message with Enter', async () => {
    const sent: unknown[] = []
    const { calls } = provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary()], total: 1, page: 1, pageSize: 50 } }),
      'POST /api/v1/bookings/b1/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b1', customerId, providerId: me.id, canWrite: true, createdAt: '2026-12-10T00:00:00Z' } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [
        message('m2', { senderId: me.id, body: 'Yes, 3pm works', sentAt: '2026-12-15T07:05:00Z', readAt: '2026-12-15T07:06:00Z' }),
        message('m1', { body: 'Is 3pm OK?' }),
      ] }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: ['m1'], readAt: '2026-12-15T07:10:00Z' } }),
      'POST /api/v1/conversations/conv-1/messages': (init) => {
        sent.push(JSON.parse(String(init.body)))
        return { status: 200, body: message('m3', { senderId: me.id, body: 'See you soon', sentAt: '2026-12-15T07:11:00Z' }) }
      },
    })
    await renderApp('/provider/chat/conv-1')
    const log = await screen.findByRole('log')
    expect(await within(log).findByText('Is 3pm OK?')).toBeInTheDocument()
    expect(within(log).getByText(/Seen/)).toBeInTheDocument()
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/conversations/conv-1/read')).toBe(true))

    await userEvent.type(screen.getByLabelText('Write a message'), 'See you soon{Enter}')
    expect(await within(log).findByText('See you soon')).toBeInTheDocument()
    expect(sent).toEqual([{ body: 'See you soon' }])
    expect(screen.getByLabelText('Write a message')).toHaveValue('')
  })

  it('shows a price request with its photos, and answers it from the chat', async () => {
    const card = {
      bookingId: 'b1', bookingCode: 'CC-1001', status: 'requested' as const, serviceTitle: 'AC repair', serviceTitleKm: null, problem: 'Water drips from the AC', askedProviders: 3,
      district: 'Sen Sok', distanceKm: 4, start: '2030-01-15T07:00:00Z', end: '2030-01-15T09:00:00Z', respondBy: null,
    }
    let price: ChatMessage[] = []
    const asked = booking({ bookingType: 'quote_based', total: null, otherPartyName: 'Dara', scheduledStart: card.start, scheduledEnd: card.end })
    provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary()], total: 1, page: 1, pageSize: 50 } }),
      'POST /api/v1/bookings/b1/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b1', customerId, providerId: me.id, canWrite: true, createdAt: '' } }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '' } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [
        ...price,
        message('m2', { kind: 'photo', body: null, bookingId: 'b1', photoUrl: 'https://files/leak.jpg', sentAt: '2026-12-15T07:00:02Z' }),
        message('m1', { kind: 'system', body: 'Asked for a price: Water drips from the AC', bookingId: 'b1', request: price.length ? { ...card, status: 'quoted' } : card }),
      ] }),
      'GET /api/v1/bookings/b1': () => ({ status: 200, body: price.length ? { ...asked, status: 'quoted', quotationStatus: 'pending' } : asked }),
      'GET /api/v1/bookings/b1/quotation': () => ({ status: 404, body: { code: 'quotation.not_found' } }),
      'POST /api/v1/bookings/b1/quotation': () => {
        price = [message('m3', { kind: 'quotation', senderId: me.id, body: 'Price: $15.00', sentAt: '2026-12-15T07:10:00Z', quotation: {
          versionId: 'v1', bookingId: 'b1', versionNo: 1, total: 15, currency: 'USD', status: 'pending', validUntil: card.start,
          lines: [{ kind: 'labor', description: 'AC repair', quantity: 1, unitPrice: 15, amount: 15 }], jobStart: card.start, jobEnd: card.end, bookingStatus: 'quoted' } })]
        return { status: 200, body: { id: 'q1', bookingId: 'b1', status: 'pending', versions: [] } }
      },
    })
    await renderApp('/provider/chat/conv-1')
    const request = await screen.findByRole('region', { name: 'Price request' })
    expect(within(request).getByText('Water drips from the AC')).toBeInTheDocument()
    expect(within(request).getByText('Sen Sok, about 4 km away')).toBeInTheDocument()
    expect(within(request).getByText('Dara asked 3 providers. A fast, fair price helps you get this job.')).toBeInTheDocument()
    expect(within(request).getByText('You see the exact address after Dara pays.')).toBeInTheDocument()
    expect(screen.getAllByRole('img', { name: 'Photo 1 of the problem' })).toHaveLength(1)
    expect(await screen.findByRole('button', { name: "Can't do this job" })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Send price' }))
    const form = await screen.findByRole('dialog')
    await userEvent.type(await within(form).findByLabelText('Price (USD)'), '15')
    await userEvent.click(within(form).getByRole('button', { name: 'Send $15.00 to Dara' }))
    const sent = await screen.findByRole('region', { name: 'Price' })
    expect(within(sent).getByText('Waiting for Dara')).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: 'Send a new price' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Can't do this job" })).not.toBeInTheDocument()
  })

  it.each([
    ['pending', 'quoted', 'waiting'], ['accepted', 'payment_pending', 'paying'], ['accepted', 'paid', 'paid'], ['accepted', 'completed', 'paid'],
    ['accepted', 'expired', 'notPaid'], ['accepted', 'cancelled', 'ended'], ['rejected', 'rejected', 'no'], ['superseded', 'quoted', 'replaced'], ['pending', 'cancelled', 'ended'],
  ] as const)('a price that is %s on a %s booking is "%s"', (status, bookingStatus, state) => {
    expect(priceState({ versionId: 'v', bookingId: 'b', versionNo: 1, total: 1, currency: 'USD', status, validUntil: '', lines: [], jobStart: null, jobEnd: null, bookingStatus })).toBe(state)
  })

  it('opens the new booking from the top of the chat as soon as a new request arrives, not the old one', async () => {
    let current = summary()
    provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [current], total: 1, page: 1, pageSize: 50 } }),
      'POST /api/v1/bookings/b1/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b1', customerId, providerId: me.id, canWrite: true, createdAt: '' } }),
      'POST /api/v1/bookings/b2/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b2', customerId, providerId: me.id, canWrite: true, createdAt: '' } }),
      'GET /api/v1/bookings/b2': () => ({ status: 200, body: booking({ id: 'b2', bookingType: 'quote_based', total: null }) }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '' } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [message('m1')] }),
    })
    await renderApp('/provider/chat/conv-1')
    const top = (await screen.findByRole('heading', { level: 1, name: 'Dara' })).closest('header')!
    expect(within(top).getByRole('link', { name: 'Open the booking' })).toHaveAttribute('href', '/provider/bookings/b1')
    const { liveChat } = await import('@/lib/chat')
    current = summary({ bookingId: 'b2', bookingCode: 'CC-1002' })
    act(() => (liveChat as unknown as { emit: (e: ChatEvent) => void }).emit({ type: 'message', message: message('m2', { kind: 'system', body: 'Asked for a price: Leak', bookingId: 'b2', request: {
      bookingId: 'b2', bookingCode: 'CC-1002', status: 'requested', serviceTitle: 'AC inspection', serviceTitleKm: null, problem: 'Leak', askedProviders: 1,
      district: 'Toul Kork', distanceKm: 1, start: null, end: null, respondBy: null } }) }))
    expect(await within(top).findByText('Booking CC-1002')).toBeInTheDocument()
    expect(within(top).getByRole('link', { name: 'Open the booking' })).toHaveAttribute('href', '/provider/bookings/b2')
  })

  it('shows a new time large, with the old one crossed out', () => {
    const price = { versionId: 'v2', bookingId: 'b1', versionNo: 2, total: 11, currency: 'USD', status: 'pending' as const, validUntil: '', lines: [],
      jobStart: '2030-01-15T01:30:00Z', jobEnd: null, bookingStatus: 'quoted' as const, previousStart: '2030-01-15T01:00:00Z', samePrice: true }
    const { rerender } = render(<MemoryRouter><PriceMessage price={price} name="Dara" sentAt="2026-12-28T15:18:00Z" /></MemoryRouter>)
    expect(screen.getByRole('heading', { name: 'New time' })).toBeInTheDocument()
    expect(screen.getByText(/8:00.AM/).tagName).toBe('S')
    expect(screen.getByText(/8:30.AM/)).toBeInTheDocument()
    expect(screen.getByText('You changed the time. Dara has to accept it.')).toBeInTheDocument()
    rerender(<MemoryRouter><PriceMessage price={{ ...price, samePrice: false }} name="Dara" sentAt="2026-12-28T15:18:00Z" /></MemoryRouter>)
    expect(screen.getByRole('heading', { name: 'Price' })).toBeInTheDocument()
    expect(screen.getByText(/8:00.AM/)).toBeInTheDocument()
  })

  it('keeps a failed message with a way to try again', async () => {
    let fail = true
    provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary({ bookingId: null, bookingCode: null })], total: 1, page: 1, pageSize: 50 } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [] }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '2026-12-15T07:10:00Z' } }),
      'POST /api/v1/conversations/conv-1/messages': () => fail
        ? { status: 503, body: { title: 'Try again in a moment.', code: 'server.busy' } }
        : { status: 200, body: message('m9', { senderId: me.id, body: 'Hello' }) },
    })
    await renderApp('/provider/chat/conv-1')
    expect(await screen.findByText('Say hello')).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Write a message'), 'Hello')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    expect(await screen.findByText(/Not sent/)).toBeInTheDocument()
    fail = false
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))
    await waitFor(() => expect(screen.queryByText(/Not sent/)).not.toBeInTheDocument())
    expect(within(screen.getByRole('log')).getByText('Hello')).toBeInTheDocument()
  })

  it('reads a closed booking chat without a composer', async () => {
    provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary()], total: 1, page: 1, pageSize: 50 } }),
      'POST /api/v1/bookings/b1/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b1', customerId, providerId: me.id, canWrite: false, createdAt: '2026-12-10T00:00:00Z' } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [message('m1', { kind: 'quotation', body: null, quotation: { versionId: 'v1', bookingId: 'b1', versionNo: 2, total: 45, currency: 'USD', status: 'accepted', validUntil: '2026-12-20', lines: [], jobStart: null, jobEnd: null, bookingStatus: 'completed' } })] }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '2026-12-15T07:10:00Z' } }),
    })
    await renderApp('/provider/chat/conv-1')
    expect(await screen.findByRole('region', { name: 'Price' })).toBeInTheDocument()
    expect(screen.getByText('$45.00')).toBeInTheDocument()
    expect(await screen.findByText(/This chat is closed/)).toBeInTheDocument()
    expect(screen.queryByLabelText('Write a message')).not.toBeInTheDocument()
  })

  it('makes a refused price easy to see: a tag in the list and a closed box in the chat', async () => {
    const request = { bookingId: 'b1', bookingCode: 'CC-1001', status: 'rejected' as const, serviceTitle: 'AC inspection', serviceTitleKm: null, problem: 'Leak',
      district: 'Toul Kork', distanceKm: 1, start: null, end: null, respondBy: null }
    provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary({ lastMessage: 'Said no to the price: $15.00.', unread: 0 })], total: 1, page: 1, pageSize: 50 } }),
      'POST /api/v1/bookings/b1/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b1', customerId, providerId: me.id, canWrite: true, createdAt: '' } }),
      'GET /api/v1/bookings/b1': () => ({ status: 200, body: booking({ bookingType: 'quote_based', status: 'rejected' }) }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '' } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [
        message('m3', { kind: 'system', body: 'Said no to the price: $15.00.', sentAt: '2026-12-15T07:20:00Z' }),
        message('m2', { kind: 'quotation', senderId: me.id, body: null, sentAt: '2026-12-15T07:10:00Z', quotation: { versionId: 'v1', bookingId: 'b1', versionNo: 1, total: 15, currency: 'USD', status: 'rejected', validUntil: '', lines: [], jobStart: null, jobEnd: null, bookingStatus: 'rejected' } }),
        message('m1', { kind: 'system', body: 'Asked for a price: Leak', bookingId: 'b1', request }),
      ] }),
    })
    await renderApp('/provider/chat/conv-1')
    expect(await screen.findByText('Dara said no to $15.00')).toBeInTheDocument()
    expect(screen.getByText('This request is closed. Dara must ask again to get a new price.')).toBeInTheDocument()
    expect(screen.getByText('Said no')).toBeInTheDocument()
    const { liveChat } = await import('@/lib/chat')
    act(() => (liveChat as unknown as { emit: (e: ChatEvent) => void }).emit({ type: 'message', message: message('m4', { kind: 'system', body: 'Asked for a price: Again', bookingId: 'b2', sentAt: '2026-12-15T08:00:00Z',
      request: { ...request, bookingId: 'b2', bookingCode: 'CC-1002', status: 'requested' } }) }))
    await waitFor(() => expect(screen.queryByText('Dara said no to $15.00')).not.toBeInTheDocument())
  })

  it('tells the provider on another page at once, until they close it or open the chat', async () => {
    provider({
      'GET /api/v1/conversations': () => ({ status: 200, body: { items: [summary()], total: 1, page: 1, pageSize: 50 } }),
      'POST /api/v1/bookings/b1/conversation': () => ({ status: 200, body: { id: 'conv-1', bookingId: 'b1', customerId, providerId: me.id, canWrite: true, createdAt: '' } }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '' } }),
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [] }),
    })
    const memory = await renderApp('/provider/chat')
    await screen.findByText('Is 3pm OK?')
    const { liveChat } = await import('@/lib/chat')
    const emit = (extra: Partial<ChatMessage>) => act(() => (liveChat as unknown as { emit: (e: ChatEvent) => void }).emit({ type: 'message', message: message('n1', { body: 'Said no to the price: $15.00.', ...extra }) }))
    emit({ kind: 'text' }) // someone typed the same words
    expect(screen.queryByText('Dara said no to $15.00')).not.toBeInTheDocument()
    emit({ kind: 'system' })
    expect(screen.getByText('Dara said no to $15.00')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Close' }))
    expect(screen.queryByText('Dara said no to $15.00')).not.toBeInTheDocument()
    emit({ kind: 'system' })
    await userEvent.click(screen.getByRole('link', { name: 'Open chat' }))
    expect(memory.state.location.pathname).toBe('/provider/chat/conv-1')
    await waitFor(() => expect(screen.queryByText('Dara said no to $15.00')).not.toBeInTheDocument())
  })
})
