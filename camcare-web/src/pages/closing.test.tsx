import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import type { DeletionCheck, PlatformSettings } from '@/lib/account'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => vi.unstubAllGlobals())

const me = sampleMe(['customer', 'provider'], { email: 'sokha@gmail.com' })
const application = { providerId: me.id, status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: [], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }
const body = (init: RequestInit) => JSON.parse(String(init.body)) as Record<string, unknown>
const support = { available: true, telegram: 'CamCareSupport', telegramUrl: 'https://t.me/CamCareSupport', email: 'help@camcare.example', hours: 'Every day, 8:00 to 20:00' }

async function renderApp(path: string, routes: Parameters<typeof fakeApi>[0], roles = ['customer', 'provider'], extra: Record<string, unknown> = { email: 'sokha@gmail.com' }) {
  const api = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'POST /api/v1/auth/logout': () => ({ status: 204 }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(roles, extra) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: application }),
    'GET /api/v1/provider/photos': () => ({ status: 200, body: { profile: null, work: [], maxWork: 8 } }),
    'GET /api/v1/conversations': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/notifications': () => ({ status: 200, body: { items: [], total: 0, unread: 0, page: 1, pageSize: 30 } }),
    'GET /api/v1/me/telegram': () => ({ status: 200, body: { available: false, linked: false, linkedAt: null, botUsername: null } }),
    'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
    'GET /api/v1/support': () => ({ status: 200, body: support }),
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

const asAdmin = (path: string, routes: Parameters<typeof fakeApi>[0]) => renderApp(path, routes, ['admin'], { email: 'admin@camcare.local', mfaEnabled: true })

describe('policy pages', () => {
  it('shows the privacy policy to anyone, in the chosen language, and links to the terms', async () => {
    const user = userEvent.setup()
    const { calls } = await renderApp('/privacy', {
      'POST /api/v1/auth/refresh': () => ({ status: 401, body: { code: 'auth.refresh_invalid' } }),
      'GET /api/v1/legal/privacy': () => ({ status: 200, body: { kind: 'privacy', language: 'en', title: 'Privacy policy', updated: '2026-12-22', sections: [{ heading: 'What we collect', body: 'Your name and phone.\nYour bookings.' }] } }),
      'GET /api/v1/legal/terms': () => ({ status: 200, body: { kind: 'terms', language: 'en', title: 'Terms of use', updated: '2026-12-22', sections: [{ heading: 'Cancelling', body: 'Free until 3 hours before.' }] } }),
    })
    expect(await screen.findByRole('heading', { level: 1, name: 'Privacy policy' })).toBeInTheDocument()
    expect(screen.getByText('Last updated 22 December 2026')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'What we collect' })).toBeInTheDocument()
    expect(screen.getByText('Your bookings.')).toBeInTheDocument()
    expect(calls.find((c) => c.key === 'GET /api/v1/legal/privacy')?.init.headers).not.toHaveProperty('Authorization')
    await user.click(screen.getByRole('link', { name: 'Terms of use' }))
    expect(await screen.findByText('Free until 3 hours before.')).toBeInTheDocument()
  })

  it('links to both policies from the sign-in page', async () => {
    await renderApp('/sign-in', { 'POST /api/v1/auth/refresh': () => ({ status: 401, body: {} }) })
    expect(await screen.findByRole('link', { name: 'Privacy policy' })).toHaveAttribute('href', '/privacy')
    expect(screen.getByRole('link', { name: 'Terms of use' })).toHaveAttribute('href', '/terms')
  })
})

describe('help and deleting an account (provider)', () => {
  it('shows the CamCare Telegram and email from the server', async () => {
    await renderApp('/provider/settings', { 'GET /api/v1/me/deletion': () => ({ status: 200, body: { canDelete: true, needsPassword: true, blockers: [] } }) })
    const card = (await screen.findByRole('heading', { name: 'Help and support' })).closest('div')!
    expect(await within(card).findByRole('link', { name: 'Message @CamCareSupport on Telegram' })).toHaveAttribute('href', 'https://t.me/CamCareSupport')
    expect(within(card).getByRole('link', { name: 'help@camcare.example' })).toHaveAttribute('href', 'mailto:help@camcare.example')
    expect(within(card).getByText('Open Every day, 8:00 to 20:00')).toBeInTheDocument()
  })

  it('lists what must be done first and keeps the button off', async () => {
    const check: DeletionCheck = { canDelete: false, needsPassword: true, blockers: [
      { code: 'open_bookings', message: 'Finish or cancel your open bookings first.', bookingCodes: ['CC-1001', 'CC-1002'] },
      { code: 'unpaid_earnings', message: 'You have earnings CamCare has not paid out yet.', bookingCodes: [] },
    ] }
    await renderApp('/provider/settings', { 'GET /api/v1/me/deletion': () => ({ status: 200, body: check }) })
    const card = (await screen.findByRole('heading', { name: 'Delete account' })).closest('div')!
    expect(await within(card).findByText('Before you can delete the account')).toBeInTheDocument()
    expect(within(card).getByText('CC-1001, CC-1002')).toBeInTheDocument()
    expect(within(card).getByRole('link', { name: 'See earnings' })).toHaveAttribute('href', '/provider/earnings')
    expect(within(card).getByRole('button', { name: 'Delete my account' })).toBeDisabled()
  })

  it('asks for the password and the word, shows a wrong password, then signs out with a note', async () => {
    const user = userEvent.setup()
    let tries = 0
    const { calls } = await renderApp('/provider/settings', {
      'GET /api/v1/me/deletion': () => ({ status: 200, body: { canDelete: true, needsPassword: true, blockers: [] } }),
      'POST /api/v1/me/delete': (init) => (++tries === 1
        ? { status: 422, body: { code: 'account.password', detail: 'That password is not right.' } }
        : (expect(body(init)).toEqual({ password: 'Right-Pass-1', confirm: true }), { status: 204 })),
    })
    await user.click(await screen.findByRole('button', { name: 'Delete my account' }))
    const dialog = await screen.findByRole('dialog', { name: 'Delete your CamCare account?' })
    const confirm = within(dialog).getByRole('button', { name: 'Delete account' })
    await user.type(within(dialog).getByLabelText('Your password'), 'wrong-one')
    expect(confirm).toBeDisabled()
    await user.type(within(dialog).getByLabelText('Type “delete” to confirm'), 'DELETE')
    await user.click(confirm)
    expect(await within(dialog).findByText('That password is not right.')).toBeInTheDocument()
    await user.clear(within(dialog).getByLabelText('Your password'))
    await user.type(within(dialog).getByLabelText('Your password'), 'Right-Pass-1')
    await user.click(confirm)
    expect(await screen.findByText('Your account was deleted. Thank you for using CamCare.')).toBeInTheDocument()
    expect(calls.filter((c) => c.key === 'POST /api/v1/me/delete')).toHaveLength(2)
  })

  it('sends a suspended person to the sign-in page with the reason', async () => {
    await renderApp('/provider/settings', {
      'GET /api/v1/me/deletion': () => ({ status: 401, body: { code: 'auth.account_suspended', detail: 'This account is suspended.' } }),
    })
    expect(await screen.findByText('This account is suspended. If you think this is a mistake, contact CamCare support.')).toBeInTheDocument()
  })
})

const settings = (extra: Partial<PlatformSettings> = {}): PlatformSettings => ({
  commissionRate: 12, commissionSince: null, commissionHistory: [], freeCancelHours: 3, lateCancelFeePercent: 20, payoutSchedule: 'every Monday', payoutHoldDays: 7,
  support: { available: false, telegram: null, telegramUrl: null, email: null, hours: null }, ...extra,
})

describe('admin settings', () => {
  it('shows the rate and rules, refuses a bad rate, and keeps a change with its reason', async () => {
    const user = userEvent.setup()
    const { calls } = await asAdmin('/admin/settings', {
      'GET /api/v1/admin/settings': () => ({ status: 200, body: settings() }),
      'PUT /api/v1/admin/settings/commission': (init) => {
        const b = body(init)
        if (Number(b.ratePercent) > 50) return { status: 422, body: { code: 'settings.rate', detail: 'Give a rate from 0 to 50 percent, with at most 2 decimals.' } }
        return { status: 200, body: settings({ commissionRate: 12.5, commissionSince: '2026-12-22T03:00:00Z',
          commissionHistory: [{ ratePercent: 12.5, since: '2026-12-22T03:00:00Z', changedBy: 'Admin Dara', note: String(b.note) }] }) }
      },
    })
    expect(await screen.findByText('12%')).toBeInTheDocument()
    expect(screen.getByText('The launch rate')).toBeInTheDocument()
    expect(screen.getByText('Customers can cancel for free until 3 hours before the start.')).toBeInTheDocument()
    expect(screen.getByText('After that the provider keeps 20% of a paid booking.')).toBeInTheDocument()
    expect(screen.getByText(/held for 7 days after the job/)).toBeInTheDocument()
    expect(screen.getByText(/Not set\. Add SUPPORT_TELEGRAM/)).toBeInTheDocument()

    const change = screen.getByRole('button', { name: 'Change the commission' })
    await user.type(screen.getByLabelText('New rate (%)'), '60')
    expect(change).toBeDisabled()
    await user.type(screen.getByLabelText('Reason'), 'Testing')
    await user.click(change)
    expect(await screen.findByText('Give a rate from 0 to 50 percent, with at most 2 decimals.')).toBeInTheDocument()

    await user.clear(screen.getByLabelText('New rate (%)'))
    await user.type(screen.getByLabelText('New rate (%)'), '12.5')
    await user.clear(screen.getByLabelText('Reason'))
    await user.type(screen.getByLabelText('Reason'), 'Covers the KHQR fee')
    await user.click(change)
    expect(await screen.findByText('12.5%', { selector: 'p' })).toBeInTheDocument()
    expect(screen.getByText('Since 22 December 2026')).toBeInTheDocument()
    expect(screen.getByText('Covers the KHQR fee')).toBeInTheDocument()
    expect(screen.getByText(/by Admin Dara/)).toBeInTheDocument()
    expect(body(calls.filter((c) => c.key === 'PUT /api/v1/admin/settings/commission')[1].init)).toEqual({ ratePercent: 12.5, note: 'Covers the KHQR fee' })
  })
})

describe('admin exports', () => {
  it('downloads with the admin token and the chosen days, and stops an end before the start', async () => {
    const user = userEvent.setup()
    const urls: string[] = []
    const { calls } = await asAdmin('/admin/exports', {
      'GET /api/v1/admin/exports/payouts-due.csv': (_init, url) => { urls.push(url); return { status: 200, body: 'csv' } },
      'GET /api/v1/admin/exports/bookings.csv': (_init, url) => { urls.push(url); return { status: 200, body: 'csv' } },
      'GET /api/v1/admin/exports/payouts.csv': () => ({ status: 422, body: { code: 'export.range', detail: 'Choose at most 366 days.' } }),
    })
    const due = (await screen.findByRole('heading', { name: 'Payouts due' })).closest('div')!
    await user.click(within(due).getByRole('button', { name: 'Download CSV' }))
    expect(await within(due).findByText('Saved camcare-payouts-due.csv')).toBeInTheDocument()
    const sent = calls.find((c) => c.key === 'GET /api/v1/admin/exports/payouts-due.csv')!
    expect((sent.init.headers as Record<string, string>).Authorization).toBe('Bearer access-1')

    const bookings = screen.getByRole('heading', { name: 'Completed bookings' }).closest('div')!
    const from = within(bookings).getByLabelText('From')
    await user.clear(from)
    await user.type(from, '2026-12-01')
    const to = within(bookings).getByLabelText('To')
    await user.clear(to)
    await user.type(to, '2026-11-01')
    expect(within(bookings).getByText('Choose an end day on or after the start day.')).toBeInTheDocument()
    expect(within(bookings).getByRole('button', { name: 'Download CSV' })).toBeDisabled()
    await user.clear(to)
    await user.type(to, '2026-12-15')
    await user.click(within(bookings).getByRole('button', { name: 'Download CSV' }))
    await waitFor(() => expect(urls.at(-1)).toBe('/api/v1/admin/exports/bookings.csv?from=2026-12-01&to=2026-12-15'))

    const payouts = screen.getByRole('heading', { name: 'Payouts made' }).closest('div')!
    await user.click(within(payouts).getByRole('button', { name: 'Download CSV' }))
    expect(await within(payouts).findByText('Choose at most 366 days.')).toBeInTheDocument()
  })
})
