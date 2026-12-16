import { createBrowserRouter, Navigate } from 'react-router'
import { AppShell } from '@/components/layout/AppShell'
import { ComingSoon } from '@/pages/ComingSoon'
import { NotFound } from '@/pages/NotFound'

/**
 * Every page of the web platform. Until sign-in arrives (step 10.2) the start page opens the provider area,
 * and nothing is protected yet; each placeholder names the step that builds it.
 */
export const router = createBrowserRouter([
  { path: '/', element: <Navigate to="/provider" replace /> },
  { path: '/sign-in', element: <ComingSoonPage titleKey="common.signIn" step="10.2" /> },
  {
    path: '/provider',
    element: <AppShell area="provider" />,
    children: [
      { index: true, element: <ComingSoon titleKey="nav.overview" step="10.4" /> },
      { path: 'bookings', element: <ComingSoon titleKey="nav.bookings" step="10.4" /> },
      { path: 'chat', element: <ComingSoon titleKey="nav.chat" step="10.7" /> },
      { path: 'services', element: <ComingSoon titleKey="nav.services" step="10.6" /> },
      { path: 'earnings', element: <ComingSoon titleKey="nav.earnings" step="10.8" /> },
      { path: 'settings', element: <ComingSoon titleKey="nav.settings" step="10.3" /> },
    ],
  },
  {
    path: '/admin',
    element: <AppShell area="admin" />,
    children: [
      { index: true, element: <ComingSoon titleKey="nav.overview" step="10.10" /> },
      { path: 'applications', element: <ComingSoon titleKey="nav.applications" step="10.9" /> },
      { path: 'categories', element: <ComingSoon titleKey="nav.categories" step="10.9" /> },
      { path: 'bookings', element: <ComingSoon titleKey="nav.bookings" step="10.10" /> },
      { path: 'payments', element: <ComingSoon titleKey="nav.payments" step="10.10" /> },
      { path: 'users', element: <ComingSoon titleKey="nav.users" step="10.10" /> },
    ],
  },
  { path: '*', element: <NotFound /> },
])

function ComingSoonPage(props: { titleKey: string; step: string }) {
  return (
    <div className="mx-auto max-w-xl p-6">
      <ComingSoon {...props} />
    </div>
  )
}
