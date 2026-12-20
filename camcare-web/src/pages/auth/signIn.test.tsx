import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => vi.unstubAllGlobals())

async function renderApp(path: string) {
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<RouterProvider router={memory} />)
  await session.restore()
  return memory
}

describe('signing in', () => {
  it('sends someone who is signed out from a provider page to sign-in', async () => {
    fakeApi({ 'POST /api/v1/auth/refresh': () => ({ status: 401 }) })
    const memory = await renderApp('/provider/bookings')
    await waitFor(() => expect(memory.state.location.pathname).toBe('/sign-in'))
    expect(await screen.findByRole('heading', { name: 'CamCare for providers' })).toBeInTheDocument()
  })

  it('signs a provider in with email and password and opens the provider area', async () => {
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 401 }),
      'POST /api/v1/auth/login': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    })
    const memory = await renderApp('/sign-in')
    await userEvent.type(await screen.findByLabelText('Email'), 'sokha@gmail.com')
    await userEvent.type(screen.getByLabelText('Password'), 'Cool-air-2026')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider'))
    const sent = calls.find((c) => c.key === 'POST /api/v1/auth/login')!
    expect(JSON.parse(String(sent.init.body))).toMatchObject({ email: 'sokha@gmail.com', password: 'Cool-air-2026' })
  })

  it('shows the reason when the email or password is wrong', async () => {
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 401 }),
      'POST /api/v1/auth/login': () => ({ status: 401, body: { code: 'auth.invalid_credentials', title: 'The email or password is not correct.' } }),
    })
    await renderApp('/sign-in')
    await userEvent.type(await screen.findByLabelText('Email'), 'sokha@gmail.com')
    await userEvent.type(screen.getByLabelText('Password'), 'wrong-pass')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('not correct')
  })

  it('creates an account with name, email, phone and password, then opens the application page', async () => {
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 401 }),
      'POST /api/v1/auth/register': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer']) }),
    })
    const memory = await renderApp('/sign-in')
    await userEvent.click(await screen.findByRole('button', { name: 'Create an account' }))
    await userEvent.type(screen.getByLabelText('Your name'), 'Sokha')
    await userEvent.type(screen.getByLabelText('Email'), 'sokha@gmail.com')
    await userEvent.type(screen.getByLabelText('Your phone number'), '012 345 678')
    await userEvent.type(screen.getByLabelText('Password'), 'Cool-air-2026')
    await userEvent.click(screen.getByRole('button', { name: 'Create account' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/join'))
    const sent = calls.find((c) => c.key === 'POST /api/v1/auth/register')!
    expect(JSON.parse(String(sent.init.body))).toMatchObject({ displayName: 'Sokha', email: 'sokha@gmail.com', phone: '+85512345678' })
  })

  it('checks the phone number before creating an account', async () => {
    const { calls } = fakeApi({ 'POST /api/v1/auth/refresh': () => ({ status: 401 }) })
    await renderApp('/sign-in')
    await userEvent.click(await screen.findByRole('button', { name: 'Create an account' }))
    await userEvent.type(screen.getByLabelText('Your name'), 'Sokha')
    await userEvent.type(screen.getByLabelText('Email'), 'sokha@gmail.com')
    await userEvent.type(screen.getByLabelText('Your phone number'), '123')
    await userEvent.type(screen.getByLabelText('Password'), 'Cool-air-2026')
    await userEvent.click(screen.getByRole('button', { name: 'Create account' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Enter a Cambodian mobile number')
    expect(calls.some((c) => c.key === 'POST /api/v1/auth/register')).toBe(false)
  })

  it('resets a forgotten password with the code from the email', async () => {
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 401 }),
      'POST /api/v1/auth/password/forgot': () => ({ status: 202, body: { expiresInSeconds: 900 } }),
      'POST /api/v1/auth/password/reset': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    })
    const memory = await renderApp('/sign-in')
    await userEvent.click(await screen.findByRole('button', { name: 'Forgot password?' }))
    await userEvent.type(screen.getByLabelText('Email'), 'sokha@gmail.com')
    await userEvent.click(screen.getByRole('button', { name: 'Send code' }))
    await userEvent.type(await screen.findByLabelText('6-digit code'), '123456')
    await userEvent.type(screen.getByLabelText('New password'), 'New-pass-2026')
    await userEvent.click(screen.getByRole('button', { name: 'Set new password' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider'))
    const sent = calls.find((c) => c.key === 'POST /api/v1/auth/password/reset')!
    expect(JSON.parse(String(sent.init.body))).toEqual({ email: 'sokha@gmail.com', code: '123456', newPassword: 'New-pass-2026' })
  })

  it('sends an account that is not a provider yet to the join page', async () => {
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer']) }),
    })
    const memory = await renderApp('/provider')
    await waitFor(() => expect(memory.state.location.pathname).toBe('/join'))
  })

  it('asks an admin for the authenticator code when the backend wants it', async () => {
    let attempts = 0
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 401 }),
      'POST /api/v1/auth/login': (init) => {
        attempts += 1
        const body = JSON.parse(String(init.body))
        return body.totpCode
          ? { status: 200, body: tokens }
          : { status: 401, body: { code: 'auth.mfa_required', detail: 'Enter the code from your authenticator app.' } }
      },
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['admin'], { email: 'admin@camcare.local', mfaEnabled: true }) }),
    })
    const memory = await renderApp('/admin/sign-in')
    await userEvent.type(await screen.findByLabelText('Email'), 'admin@camcare.local')
    await userEvent.type(screen.getByLabelText('Password'), 'Phnom-Penh-2026!')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    await userEvent.type(await screen.findByLabelText('Code from your authenticator app'), '654321')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    await waitFor(() => expect(memory.state.location.pathname).toBe('/admin'))
    expect(attempts).toBe(2)
  })

  it('shows authenticator setup to an admin who has none yet', async () => {
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['admin'], { mfaEnabled: false }) }),
    })
    await renderApp('/admin')
    expect(await screen.findByRole('heading', { name: 'Set up your authenticator' })).toBeInTheDocument()
  })

  it('keeps a provider out of the admin area', async () => {
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['provider']) }),
    })
    const memory = await renderApp('/admin/categories')
    await waitFor(() => expect(memory.state.location.pathname).toBe('/provider'))
  })
})
