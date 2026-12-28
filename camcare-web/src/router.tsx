import { lazy, Suspense, type ComponentType } from 'react'
import { createBrowserRouter } from 'react-router'
import { RedirectIfSignedIn, RequireArea, StartRedirect } from '@/components/auth/guards'
import { SessionCheck } from '@/components/auth/SessionCheck'
import { AppShell } from '@/components/layout/AppShell'
import { AdminSignIn } from '@/pages/auth/AdminSignIn'
import { ProviderSignIn } from '@/pages/auth/ProviderSignIn'
import { NotFound } from '@/pages/NotFound'

// The two areas are loaded only by the people who use them: a provider on a phone never downloads the admin pages.
const provider = () => import('@/pages/provider/providerArea')
const admin = () => import('@/pages/admin/adminArea')

/** Starts loading the area of this address at once, while the session is still being checked. */
export function preloadArea(path: string) {
  if (path.startsWith('/admin') && path !== '/admin/sign-in') void admin()
  else if (path.startsWith('/provider') || path === '/join' || path === '/') void provider()
}

function page<Pages, Name extends keyof Pages>(area: () => Promise<Pages>, name: Name) {
  return lazy(async () => ({ default: (await area())[name] as ComponentType<{ children?: React.ReactNode }> }))
}

const ProviderGate = page(provider, 'ProviderGate')
const ApplyPage = page(provider, 'ApplyPage')
const OverviewPage = page(provider, 'OverviewPage')
const BookingsPage = page(provider, 'BookingsPage')
const BookingDetailPage = page(provider, 'BookingDetailPage')
const ChatPage = page(provider, 'ChatPage')
const ConversationPage = page(provider, 'ConversationPage')
const SetupPage = page(provider, 'SetupPage')
const EarningsPage = page(provider, 'EarningsPage')
const ProviderReviewsPage = page(provider, 'ProviderReviewsPage')
const SettingsPage = page(provider, 'SettingsPage')

const AdminOverviewPage = page(admin, 'AdminOverviewPage')
const AdminBookingsPage = page(admin, 'AdminBookingsPage')
const AdminPaymentsPage = page(admin, 'AdminPaymentsPage')
const AdminUsersPage = page(admin, 'AdminUsersPage')
const AdminMoneyPage = page(admin, 'AdminMoneyPage')
const ApplicationsPage = page(admin, 'ApplicationsPage')
const ReviewPage = page(admin, 'ReviewPage')
const CategoriesPage = page(admin, 'CategoriesPage')
const ChecksPage = page(admin, 'ChecksPage')
const AdminReportsPage = page(admin, 'AdminReportsPage')
const AdminReviewsPage = page(admin, 'AdminReviewsPage')
const AdminSettingsPage = page(admin, 'AdminSettingsPage')
const AdminExportsPage = page(admin, 'AdminExportsPage')

const LegalPage = lazy(async () => ({ default: (await import('@/pages/legal/LegalPage')).LegalPage }))

/** For pages outside the shell, which shows its own placeholder while a page loads. */
const whole = (element: React.ReactNode) => <Suspense fallback={<SessionCheck />}>{element}</Suspense>

/**
 * Every page of the web platform. /provider is for providers, /admin for admins who signed in with their
 * authenticator; everyone else is sent to the matching sign-in page. Placeholders name the step that builds them.
 */
export const router = createBrowserRouter([
  { path: '/', element: <StartRedirect /> },
  { path: '/sign-in', element: <RedirectIfSignedIn><ProviderSignIn /></RedirectIfSignedIn> },
  { path: '/admin/sign-in', element: <RedirectIfSignedIn><AdminSignIn /></RedirectIfSignedIn> },
  { path: '/join', element: whole(<ApplyPage />) },
  { path: '/privacy', element: whole(<LegalPage kind="privacy" />) },
  { path: '/terms', element: whole(<LegalPage kind="terms" />) },
  {
    path: '/provider',
    element: <RequireArea area="provider">{whole(<ProviderGate><AppShell area="provider" /></ProviderGate>)}</RequireArea>,
    children: [
      { index: true, element: <OverviewPage /> },
      { path: 'bookings', element: <BookingsPage /> },
      { path: 'bookings/:id', element: <BookingDetailPage /> },
      { path: 'chat', element: <ChatPage />, children: [{ path: ':id', element: <ConversationPage /> }] },
      { path: 'services', element: <SetupPage /> },
      { path: 'earnings', element: <EarningsPage /> },
      { path: 'reviews', element: <ProviderReviewsPage /> },
      { path: 'settings', element: <SettingsPage /> },
    ],
  },
  {
    path: '/admin',
    element: <RequireArea area="admin"><AppShell area="admin" /></RequireArea>,
    children: [
      { index: true, element: <AdminOverviewPage /> },
      { path: 'applications', element: <ApplicationsPage /> },
      { path: 'applications/:id', element: <ReviewPage /> },
      { path: 'categories', element: <CategoriesPage /> },
      { path: 'bookings', element: <AdminBookingsPage /> },
      { path: 'payments', element: <AdminPaymentsPage /> },
      { path: 'money', element: <AdminMoneyPage /> },
      { path: 'users', element: <AdminUsersPage /> },
      { path: 'checks', element: <ChecksPage /> },
      { path: 'reports', element: <AdminReportsPage /> },
      { path: 'reviews', element: <AdminReviewsPage /> },
      { path: 'settings', element: <AdminSettingsPage /> },
      { path: 'exports', element: <AdminExportsPage /> },
    ],
  },
  { path: '*', element: <NotFound /> },
])
