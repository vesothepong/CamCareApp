import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { mergeMessages, previewOf, type ChatMessage, type ConversationSummary } from '@/lib/chat'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'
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
      'GET /api/v1/conversations/conv-1/messages': () => ({ status: 200, body: [message('m1', { kind: 'quotation', body: null, quotation: { versionId: 'v1', bookingId: 'b1', versionNo: 2, total: 45, currency: 'USD', status: 'accepted', validUntil: '2026-12-20' } })] }),
      'POST /api/v1/conversations/conv-1/read': () => ({ status: 200, body: { conversationId: 'conv-1', readerId: me.id, messageIds: [], readAt: '2026-12-15T07:10:00Z' } }),
    })
    await renderApp('/provider/chat/conv-1')
    expect(await screen.findByText('Quotation, version 2')).toBeInTheDocument()
    expect(screen.getByText('$45.00')).toBeInTheDocument()
    expect(await screen.findByText(/This chat is closed/)).toBeInTheDocument()
    expect(screen.queryByLabelText('Write a message')).not.toBeInTheDocument()
  })
})
