import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => vi.unstubAllGlobals())

const categories = [
  { id: 'c-ac', name: 'AC repair and service', defaultBookingType: 'quote_based' },
  { id: 'c-clean', name: 'Home cleaning', defaultBookingType: 'fixed_price' },
]

const application = (status: string, extra: Record<string, unknown> = {}) => ({
  providerId: 'p1', status, businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: ['c-ac'],
  documents: [
    { docType: 'certificate_or_reference', status: status === 'rejected' ? 'rejected' : 'pending', rejectReason: null, uploadedAt: '2026-12-16T03:00:00Z' },
    { docType: 'national_id', status: status === 'rejected' ? 'rejected' : 'pending', rejectReason: null, uploadedAt: '2026-12-16T03:00:00Z' },
  ],
  decisionNote: null, submittedAt: '2026-12-16T03:00:00Z', verifiedAt: null, ...extra,
})

async function renderApp(path: string) {
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={memory} />
    </QueryClientProvider>,
  )
  await session.restore()
  return memory
}

describe('applying to become a provider', () => {
  it('asks for exactly the documents the chosen work needs, uploads them, and sends the application', async () => {
    let me = sampleMe(['customer'])
    let mine: unknown = null
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: me }),
      'GET /api/v1/provider/application': () => (mine ? { status: 200, body: mine } : { status: 404, body: { code: 'provider.no_application' } }),
      'GET /api/v1/categories': () => ({ status: 200, body: categories }),
      'GET /api/v1/provider/required-documents': () => ({ status: 200, body: ['certificate_or_reference', 'national_id'] }),
      'POST /api/v1/provider/documents': (init) => {
        const docType = (init.body as FormData).get('docType')
        return { status: 200, body: { fileKey: `provider-docs/abc/${docType}.jpg`, docType, contentType: 'image/jpeg', size: 1000 } }
      },
      'POST /api/v1/provider/application': () => {
        me = sampleMe(['customer', 'provider'])
        mine = application('pending')
        return { status: 200, body: { providerId: 'p1', status: 'pending' } }
      },
    })
    const memory = await renderApp('/join')

    await userEvent.click(await screen.findByRole('button', { name: 'Send application' }))
    expect(await screen.findByText('Some details need your attention. Check the marked fields.')).toBeInTheDocument()
    expect(screen.getByText('Enter the name customers will see.')).toBeInTheDocument()

    await userEvent.type(screen.getByLabelText('Business or trading name'), 'Sokha Cool Air')
    await userEvent.click(screen.getByLabelText(/A company/))
    await userEvent.click(screen.getByLabelText('AC repair and service'))
    expect(await screen.findByText('National ID card')).toBeInTheDocument()
    expect(screen.getByText('Certificate or client reference')).toBeInTheDocument()

    const photo = new File([new Uint8Array([0xff, 0xd8, 0xff, 0xe0])], 'id.jpg', { type: 'image/jpeg' })
    const inputs = document.querySelectorAll<HTMLInputElement>('input[type=file]')
    await userEvent.upload(inputs[0], photo)
    await userEvent.upload(inputs[1], photo)
    await waitFor(() => expect(screen.getAllByText(/^Uploaded/)).toHaveLength(2))

    await userEvent.click(screen.getByRole('button', { name: 'Send application' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider'))
    expect(await screen.findByRole('heading', { name: "We're checking your application" })).toBeInTheDocument()

    const sent = JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/provider/application')!.init.body))
    expect(sent).toEqual({
      businessName: 'Sokha Cool Air', type: 'company', bio: null, categoryIds: ['c-ac'],
      documents: [
        { docType: 'certificate_or_reference', fileKey: 'provider-docs/abc/certificate_or_reference.jpg' },
        { docType: 'national_id', fileKey: 'provider-docs/abc/national_id.jpg' },
      ],
    })
  })

  it('refuses a file that is not a photo or PDF before uploading it', async () => {
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer']) }),
      'GET /api/v1/provider/application': () => ({ status: 404, body: { code: 'provider.no_application' } }),
      'GET /api/v1/categories': () => ({ status: 200, body: categories }),
      'GET /api/v1/provider/required-documents': () => ({ status: 200, body: ['national_id'] }),
    })
    await renderApp('/join')
    await userEvent.click(await screen.findByLabelText('Home cleaning'))
    await screen.findByText('National ID card')
    const input = document.querySelector<HTMLInputElement>('input[type=file]')!
    await userEvent.upload(input, new File(['MZ'], 'tool.exe', { type: 'application/x-msdownload' }), { applyAccept: false })
    expect(await screen.findByText('Choose a photo (JPEG or PNG) or a PDF.')).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/v1/provider/documents')).toBe(false)
  })
})

describe('the provider area before approval', () => {
  function signedInProvider(mine: unknown) {
    return fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
      'GET /api/v1/provider/application': () => ({ status: 200, body: mine }),
      'GET /api/v1/categories': () => ({ status: 200, body: categories }),
      'GET /api/v1/provider/required-documents': () => ({ status: 200, body: ['certificate_or_reference', 'national_id'] }),
    })
  }

  it('shows a pending application and what was sent, instead of the dashboard', async () => {
    signedInProvider(application('pending'))
    await renderApp('/provider/bookings')
    expect(await screen.findByRole('heading', { name: "We're checking your application" })).toBeInTheDocument()
    const docs = screen.getByRole('list')
    expect(within(docs).getAllByText('Waiting for review')).toHaveLength(2)
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
  })

  it('says it checked, when Check again finds it still waiting', async () => {
    const { calls } = signedInProvider(application('pending'))
    await renderApp('/provider')
    await userEvent.click(await screen.findByRole('button', { name: 'Check again' }))
    expect(await screen.findByText(/Still waiting for review. Last checked at \d?\d:\d\d [AP]M\./)).toBeInTheDocument()
    expect(calls.filter((c) => c.key === 'GET /api/v1/provider/application')).toHaveLength(2)
  })

  it('changes a waiting application, keeping the documents already sent', async () => {
    let sent: unknown
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
      'GET /api/v1/provider/application': () => ({ status: 200, body: application('pending') }),
      'GET /api/v1/categories': () => ({ status: 200, body: categories }),
      'GET /api/v1/provider/required-documents': () => ({ status: 200, body: ['certificate_or_reference', 'national_id'] }),
      'PUT /api/v1/provider/application': (init) => { sent = JSON.parse(String(init.body)); return { status: 200, body: { providerId: 'p1', status: 'pending' } } },
    })
    const memory = await renderApp('/provider')
    await userEvent.click(await screen.findByRole('link', { name: 'Change my application' }))
    const name = await screen.findByLabelText('Business or trading name')
    expect(await screen.findAllByText('Already sent. Replace it only if it is wrong.')).toHaveLength(2)
    await userEvent.clear(name)
    await userEvent.type(name, 'Sokha Cooling')
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider'))
    expect(sent).toMatchObject({ businessName: 'Sokha Cooling', documents: [] })
  })

  it('shows why an application was rejected, and opens the form prefilled to fix it', async () => {
    signedInProvider(application('rejected', { decisionNote: 'The ID photo is blurry.' }))
    const memory = await renderApp('/provider')
    expect(await screen.findByText('The ID photo is blurry.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('link', { name: 'Fix and send again' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/join'))
    expect(await screen.findByDisplayValue('Sokha Cool Air')).toBeInTheDocument()
    expect(screen.getByLabelText('AC repair and service')).toBeChecked()
  })

  it('opens the provider area once approved', async () => {
    signedInProvider(application('verified', { verifiedAt: '2026-12-17T03:00:00Z' }))
    await renderApp('/provider')
    expect(await screen.findAllByRole('navigation')).not.toHaveLength(0)
  })
})
