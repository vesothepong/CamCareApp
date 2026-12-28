import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import i18n from '@/i18n'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => {
  vi.unstubAllGlobals()
  void i18n.changeLanguage('en')
})

const me = { ...sampleMe(['customer', 'provider']), phone: '+85512345678', language: 'en' }
const application = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: 'AC work.', categoryIds: ['c-ac'], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }

async function renderSettings(routes: Parameters<typeof fakeApi>[0] = {}) {
  const api = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: me }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: application }),
    'GET /api/v1/conversations': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/categories': () => ({ status: 200, body: [{ id: 'c-ac', name: 'AC repair', iconKey: null, defaultBookingType: 'quote_based' }] }),
    ...routes,
  })
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: ['/provider/settings'] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return { ...api, memory }
}

describe('provider settings', () => {
  it('shows the checked business details read-only and saves a new description', async () => {
    const sent: unknown[] = []
    await renderSettings({
      'PATCH /api/v1/provider/profile': (init) => {
        const body = JSON.parse(String(init.body)); sent.push(body)
        return { status: 200, body: { ...application, bio: body.bio } }
      },
    })
    expect(await within(await screen.findByRole('main')).findByText('Sokha Cool Air')).toBeInTheDocument()
    expect(await screen.findByText('AC repair')).toBeInTheDocument()
    const bio = screen.getByLabelText('Description customers read')
    const save = screen.getByRole('button', { name: 'Save description' })
    expect(save).toBeDisabled()
    await userEvent.clear(bio)
    await userEvent.type(bio, '  Split AC cleaning and gas refills in Toul Kork.  ')
    await userEvent.click(save)
    expect(await screen.findByText('Saved')).toBeInTheDocument()
    expect(sent).toEqual([{ bio: 'Split AC cleaning and gas refills in Toul Kork.' }])
  })

  it('says how the provider really signs in: email and password', async () => {
    await renderSettings()
    expect(await screen.findByText(/You sign in with your email and password/)).toBeInTheDocument()
    expect(screen.queryByText(/code sent to this number/)).not.toBeInTheDocument()
  })

  it('saves the language on the account and switches the page', async () => {
    const sent: unknown[] = []
    await renderSettings({
      'PATCH /api/v1/me': (init) => { const b = JSON.parse(String(init.body)); sent.push(b); return { status: 200, body: { ...me, ...b } } },
    })
    const group = await within(await screen.findByRole('main')).findByRole('group', { name: 'Language' })
    await userEvent.click(within(group).getByLabelText('ខ្មែរ'))
    await waitFor(() => expect(sent).toContainEqual({ language: 'km' }))
    expect(await screen.findByRole('heading', { name: 'ការកំណត់' })).toBeInTheDocument()
  })

  it('asks before signing out on all devices, then goes to sign-in', async () => {
    const { calls, memory } = await renderSettings({
      'POST /api/v1/auth/logout-all': () => ({ status: 204 }),
      'POST /api/v1/auth/logout': () => ({ status: 204 }),
    })
    expect(await within(await screen.findByRole('main')).findByText('012 345 678')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Sign out on all devices' }))
    const dialog = await screen.findByRole('dialog', { name: 'Sign out on all devices?' })
    await userEvent.click(within(dialog).getByRole('button', { name: 'Sign out on all devices' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/sign-in'))
    expect(calls.map((c) => c.key)).toContain('POST /api/v1/auth/logout-all')
  })
})
