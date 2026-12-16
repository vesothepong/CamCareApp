import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { describe, expect, it } from 'vitest'
import '@/i18n'
import { AppShell } from './AppShell'

function renderShell(path: string) {
  const router = createMemoryRouter(
    [{ path: '/provider', element: <AppShell area="provider" />, children: [{ index: true, element: <p>Overview page</p> }, { path: 'bookings', element: <p>Bookings page</p> }] }],
    { initialEntries: [path] },
  )
  return render(<QueryClientProvider client={new QueryClient()}><RouterProvider router={router} /></QueryClientProvider>)
}

describe('AppShell', () => {
  it('marks the current page in the navigation', () => {
    renderShell('/provider/bookings')
    const current = screen.getAllByRole('link', { name: 'Bookings' }).filter((link) => link.getAttribute('aria-current') === 'page')
    expect(current.length).toBeGreaterThan(0)
    expect(screen.getByText('Bookings page')).toBeInTheDocument()
  })

  it('switches the whole interface to Khmer', async () => {
    renderShell('/provider')
    await userEvent.click(screen.getAllByRole('button', { name: 'ខ្មែរ' })[0])
    expect(document.documentElement.lang).toBe('km')
    expect(screen.getAllByRole('link', { name: 'ការកក់' }).length).toBeGreaterThan(0)
    await userEvent.click(screen.getAllByRole('button', { name: 'English' })[0])
  })
})
