import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { docTypeFallback, waitingDays, type AdminCategory, type ApplicationReview } from '@/lib/admin'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'
import { categoryErrors } from './categories/CategoryDialog'

afterEach(() => vi.unstubAllGlobals())

const ac: AdminCategory = { id: 'c-ac', nameEn: 'AC repair', nameKm: 'ជួសជុលម៉ាស៊ីនត្រជាក់', iconKey: 'snowflake', defaultBookingType: 'quote_based', commissionOverride: null, isActive: true, sortOrder: 10, requiredDocuments: ['certificate_or_reference', 'national_id'] }
const cleaning: AdminCategory = { id: 'c-clean', nameEn: 'Cleaning', nameKm: null, iconKey: null, defaultBookingType: 'fixed_price', commissionOverride: 15, isActive: false, sortOrder: 20, requiredDocuments: ['national_id'] }

const review = (extra: Partial<ApplicationReview> = {}): ApplicationReview => ({
  providerId: 'p1', status: 'pending', businessName: 'Dara Water Pumps', type: 'individual', bio: 'Ten years fixing pumps.',
  applicantName: 'Dara', phone: '+85512345678', email: null, categoryIds: ['c-ac'], submittedAt: new Date().toISOString(),
  documents: [
    { id: 'd1', docType: 'national_id', status: 'pending', rejectReason: null, uploadedAt: new Date().toISOString(), isPdf: false, url: 'https://files.test/id.jpg', current: true },
    { id: 'd2', docType: 'certificate_or_reference', status: 'pending', rejectReason: null, uploadedAt: new Date().toISOString(), isPdf: true, url: 'https://files.test/c.pdf', current: true },
    { id: 'd0', docType: 'national_id', status: 'rejected', rejectReason: 'Blurry.', uploadedAt: '2026-12-01T00:00:00Z', isPdf: false, url: 'https://files.test/old.jpg', current: false },
  ],
  history: [{ status: 'pending', note: null, submittedAt: new Date().toISOString(), decidedAt: null }, { status: 'rejected', note: 'Blurry.', submittedAt: '2026-12-01T00:00:00Z', decidedAt: '2026-12-02T00:00:00Z' }],
  changedAt: null, version: 'v1',
  ...extra,
})

function admin(routes: Parameters<typeof fakeApi>[0]) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['admin'], { email: 'admin@camcare.local', mfaEnabled: true }) }),
    'GET /api/v1/admin/categories': () => ({ status: 200, body: [ac, cleaning] }),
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

describe('admin helpers', () => {
  it('counts waiting days and names unknown documents', () => {
    expect(waitingDays('2026-12-14T03:00:00Z', new Date('2026-12-16T04:00:00Z'))).toBe(2)
    expect(docTypeFallback('tax_card')).toBe('Tax card')
  })

  it('checks the category form like the backend', () => {
    const t = (k: string) => k
    const ok = { nameEn: 'Plumbing', nameKm: '', sortOrder: '30', commission: '', documents: ['national_id'] }
    expect(categoryErrors(ok, t)).toEqual({})
    expect(Object.keys(categoryErrors({ ...ok, nameEn: ' ', sortOrder: '1.5', commission: '101', documents: [] }, t)).sort()).toEqual(['commission', 'documents', 'nameEn', 'sortOrder'])
    expect(categoryErrors({ ...ok, commission: '12.5' }, t)).toEqual({})
  })
})

describe('provider applications', () => {
  it('lists waiting applications oldest first, with a badge on the menu', async () => {
    admin({ 'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [
      { providerId: 'p1', businessName: 'Dara Water Pumps', type: 'individual', submittedAt: new Date(Date.now() - 3 * 864e5).toISOString(), documentCount: 2 },
      { providerId: 'p2', businessName: 'Bright Home Cleaning', type: 'company', submittedAt: new Date().toISOString(), documentCount: 3 },
    ] }) })
    await renderApp('/admin/applications')
    expect(await screen.findByText('2 applications waiting, oldest first')).toBeInTheDocument()
    const links = screen.getAllByRole('link').filter((l) => l.getAttribute('href')?.startsWith('/admin/applications/'))
    expect(links.map((l) => l.getAttribute('href'))).toEqual(['/admin/applications/p1', '/admin/applications/p2'])
    expect(within(links[0]).getByText('3 days')).toBeInTheDocument()
    expect(within(links[1]).getByText('Today')).toBeInTheDocument()
    expect(screen.getAllByText('2 waiting').length).toBeGreaterThan(0)
  })

  it('keeps decided applications in the Approved and Rejected tabs', async () => {
    const { calls } = admin({
      'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
      'GET /api/v1/admin/provider-applications/decided': () => ({ status: 200, body: { total: 1, page: 1, pageSize: 25, items: [
        { providerId: 'p1', businessName: 'Tow truck', type: 'company', status: 'rejected', submittedAt: '2026-12-24T14:34:00Z', decidedAt: '2026-12-24T14:52:00Z', decidedBy: 'Sokha', note: 'The ID photo is blurry.' },
      ] } }),
    })
    const memory = await renderApp('/admin/applications')
    expect(await screen.findByText('All caught up')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('tab', { name: 'Rejected' }))
    const row = await screen.findByRole('link', { name: /Tow truck/ })
    expect(row).toHaveAttribute('href', '/admin/applications/p1')
    expect(within(row).getByText('Thursday 24 December, by Sokha')).toBeInTheDocument()
    expect(within(row).getByText('The ID photo is blurry.')).toBeInTheDocument()
    expect(memory.state.location.search).toBe('?status=rejected')
    expect(calls.some((c) => c.key === 'GET /api/v1/admin/provider-applications/decided')).toBe(true)
  })

  it('shows the documents to check, keeps older ones as history, and approves', async () => {
    const decisions: unknown[] = []
    let current = review()
    admin({
      'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
      'GET /api/v1/admin/provider-applications/p1': () => ({ status: 200, body: current }),
      'POST /api/v1/admin/provider-applications/p1/decision': (init) => {
        decisions.push(JSON.parse(String(init.body)))
        current = review({ status: 'verified' })
        return { status: 200, body: { providerId: 'p1', status: 'verified' } }
      },
    })
    await renderApp('/admin/applications/p1')
    expect(await screen.findByRole('heading', { name: 'Dara Water Pumps' })).toBeInTheDocument()
    expect(await screen.findByText('AC repair')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: '012 345 678' })).toHaveAttribute('href', 'tel:+85512345678')
    const docs = screen.getByRole('region', { name: 'Documents to check' })
    expect(within(docs).getAllByRole('link', { name: 'Open National ID card full size' })[0]).toHaveAttribute('href', 'https://files.test/id.jpg')
    expect(within(docs).getByText('PDF file')).toBeInTheDocument()
    expect(within(docs).getByText('Show 1 earlier document')).toBeInTheDocument()
    expect(screen.getByText('Blurry.')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog', { name: 'Approve Dara Water Pumps?' })
    await userEvent.click(within(dialog).getByRole('button', { name: 'Approve' }))
    expect(await screen.findByText('Dara Water Pumps is approved.')).toBeInTheDocument()
    expect(decisions).toEqual([{ approve: true, version: 'v1' }])
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument())
  })

  it('asks to check again when the applicant changed it, and does not approve the unread version', async () => {
    const versions: unknown[] = []
    let current = review()
    admin({
      'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
      'GET /api/v1/admin/provider-applications/p1': () => ({ status: 200, body: current }),
      'POST /api/v1/admin/provider-applications/p1/decision': (init) => {
        versions.push(JSON.parse(String(init.body)).version)
        current = review({ businessName: 'Dara Pumps', version: 'v2', changedAt: new Date().toISOString() })
        return { status: 409, body: { title: 'Changed', code: 'provider.changed' } }
      },
    })
    await renderApp('/admin/applications/p1')
    await userEvent.click(await screen.findByRole('button', { name: 'Approve' }))
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Approve' }))
    expect(await screen.findByText(/changed this application while you had it open/)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Dara Pumps' })).toBeInTheDocument()
    expect(versions).toEqual(['v1'])
    expect(screen.getByRole('button', { name: 'Approve' })).toBeDisabled()
    await userEvent.click(screen.getByRole('button', { name: 'I will check it' }))
    expect(screen.getByRole('button', { name: 'Approve' })).toBeEnabled()
  })

  it('needs a reason to reject, and offers common ones', async () => {
    const decisions: unknown[] = []
    admin({
      'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
      'GET /api/v1/admin/provider-applications/p1': () => ({ status: 200, body: review() }),
      'POST /api/v1/admin/provider-applications/p1/decision': (init) => {
        decisions.push(JSON.parse(String(init.body)))
        return { status: 200, body: { providerId: 'p1', status: 'rejected' } }
      },
    })
    await renderApp('/admin/applications/p1')
    await userEvent.click(await screen.findByRole('button', { name: 'Reject' }))
    const dialog = await screen.findByRole('dialog', { name: 'Reject Dara Water Pumps?' })
    await userEvent.click(within(dialog).getByRole('button', { name: 'Reject' }))
    expect(within(dialog).getByText('Write a reason so they know what to fix.')).toBeInTheDocument()
    expect(decisions).toEqual([])
    await userEvent.click(within(dialog).getByRole('button', { name: 'A document photo is blurry or cut off.' }))
    await userEvent.click(within(dialog).getByRole('button', { name: 'A required document is missing or is the wrong one.' }))
    await userEvent.click(within(dialog).getByRole('button', { name: 'The name on the documents does not match the application.' }))
    // Pressing a reason again takes it out.
    await userEvent.click(within(dialog).getByRole('button', { name: 'A required document is missing or is the wrong one.' }))
    await userEvent.click(within(dialog).getByRole('button', { name: 'Reject' }))
    expect(await screen.findByText('Dara Water Pumps was rejected and can see your reason.')).toBeInTheDocument()
    expect(decisions).toEqual([{ approve: false, reason: 'A document photo is blurry or cut off.\nThe name on the documents does not match the application.', version: 'v1' }])
  })
})

describe('categories', () => {
  it('lists active categories first with their fee and documents', async () => {
    admin({ 'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }) })
    await renderApp('/admin/categories')
    const items = (await screen.findAllByRole('heading', { level: 2 })).map((h) => h.textContent)
    expect(items).toEqual(['AC repair', 'Cleaning'])
    expect(screen.getByText('Standard CamCare fee')).toBeInTheDocument()
    expect(screen.getByText('15% CamCare fee')).toBeInTheDocument()
    expect(screen.getByText('Retired')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Restore Cleaning' })).toBeInTheDocument()
  })

  it('creates a category, and shows a duplicate name next to the field', async () => {
    const sent: unknown[] = []
    let duplicate = true
    admin({
      'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
      'POST /api/v1/admin/categories': (init) => {
        sent.push(JSON.parse(String(init.body)))
        return duplicate
          ? { status: 409, body: { title: 'A category with this name already exists.', code: 'category.duplicate' } }
          : { status: 201, body: { ...ac, id: 'c-new', nameEn: 'Plumbing', nameKm: null, requiredDocuments: ['national_id', 'plumbing_license'], sortOrder: 30 } }
      },
    })
    await renderApp('/admin/categories')
    await userEvent.click(await screen.findByRole('button', { name: 'New category' }))
    const dialog = await screen.findByRole('dialog', { name: 'New category' })
    await userEvent.click(within(dialog).getByRole('button', { name: 'Create category' }))
    expect(within(dialog).getByText('Give an English name of up to 100 characters.')).toBeInTheDocument()
    expect(sent).toEqual([])

    await userEvent.type(within(dialog).getByLabelText('Name in English'), 'AC repair')
    await userEvent.type(within(dialog).getByLabelText('Another document'), 'Plumbing licence{Enter}')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Create category' }))
    expect(await within(dialog).findByText('A category with this name already exists.')).toBeInTheDocument()

    duplicate = false
    const name = within(dialog).getByLabelText('Name in English')
    await userEvent.clear(name)
    await userEvent.type(name, 'Plumbing')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Create category' }))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(sent[1]).toEqual({ nameEn: 'Plumbing', nameKm: null, iconKey: null, defaultBookingType: 'quote_based', sortOrder: 30, commissionOverride: null, requiredDocuments: ['national_id', 'plumbing_licence'] })
    expect(await screen.findByRole('heading', { name: 'Plumbing' })).toBeInTheDocument()
  })

  it('asks before retiring a category', async () => {
    let posted = ''
    admin({
      'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
      'POST /api/v1/admin/categories/c-ac/retire': () => { posted = 'retire'; return { status: 200, body: { ...ac, isActive: false } } },
    })
    await renderApp('/admin/categories')
    await userEvent.click(await screen.findByRole('button', { name: 'Retire AC repair' }))
    const dialog = await screen.findByRole('dialog', { name: 'Retire AC repair?' })
    await userEvent.click(within(dialog).getByRole('button', { name: 'Retire' }))
    await waitFor(() => expect(posted).toBe('retire'))
    expect(await screen.findByRole('button', { name: 'Restore AC repair' })).toBeInTheDocument()
  })
})
