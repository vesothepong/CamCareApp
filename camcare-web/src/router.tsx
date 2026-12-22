import { createBrowserRouter } from 'react-router'
import { RedirectIfSignedIn, RequireArea, StartRedirect } from '@/components/auth/guards'
import { AppShell } from '@/components/layout/AppShell'
import { AdminSignIn } from '@/pages/auth/AdminSignIn'
import { ProviderSignIn } from '@/pages/auth/ProviderSignIn'
import { ApplyPage } from '@/pages/provider/application/ApplyPage'
import { BookingDetailPage } from '@/pages/provider/bookings/BookingDetailPage'
import { BookingsPage } from '@/pages/provider/bookings/BookingsPage'
import { OverviewPage } from '@/pages/provider/OverviewPage'
import { AdminBookingsPage } from '@/pages/admin/console/BookingsPage'
import { AdminOverviewPage } from '@/pages/admin/console/OverviewPage'
import { AdminPaymentsPage } from '@/pages/admin/console/PaymentsPage'
import { AdminMoneyPage } from '@/pages/admin/money/MoneyPage'
import { AdminUsersPage } from '@/pages/admin/console/UsersPage'
import { ApplicationsPage } from '@/pages/admin/applications/ApplicationsPage'
import { ReviewPage } from '@/pages/admin/applications/ReviewPage'
import { CategoriesPage } from '@/pages/admin/categories/CategoriesPage'
import { SettingsPage } from '@/pages/provider/settings/SettingsPage'
import { EarningsPage } from '@/pages/provider/earnings/EarningsPage'
import { ChatPage } from '@/pages/provider/chat/ChatPage'
import { ConversationPage } from '@/pages/provider/chat/ConversationPage'
import { QuotationBuilderPage } from '@/pages/provider/quotations/QuotationBuilderPage'
import { SetupPage } from '@/pages/provider/setup/SetupPage'
import { ProviderGate } from '@/pages/provider/application/ProviderGate'
import { NotFound } from '@/pages/NotFound'
import { ProviderReviewsPage } from './pages/provider/reviews/ReviewsPage'
import { AdminReportsPage } from './pages/admin/trust/ReportsPage'
import { AdminReviewsPage } from './pages/admin/trust/ReviewsPage'
import { AdminSettingsPage } from './pages/admin/settings/SettingsPage'
import { AdminExportsPage } from './pages/admin/settings/ExportsPage'
import { LegalPage } from './pages/legal/LegalPage'

/**
 * Every page of the web platform. /provider is for providers, /admin for admins who signed in with their
 * authenticator; everyone else is sent to the matching sign-in page. Placeholders name the step that builds them.
 */
export const router = createBrowserRouter([
  { path: '/', element: <StartRedirect /> },
  { path: '/sign-in', element: <RedirectIfSignedIn><ProviderSignIn /></RedirectIfSignedIn> },
  { path: '/admin/sign-in', element: <RedirectIfSignedIn><AdminSignIn /></RedirectIfSignedIn> },
  { path: '/join', element: <ApplyPage /> },
  { path: '/privacy', element: <LegalPage kind="privacy" /> },
  { path: '/terms', element: <LegalPage kind="terms" /> },
  {
    path: '/provider',
    element: <RequireArea area="provider"><ProviderGate><AppShell area="provider" /></ProviderGate></RequireArea>,
    children: [
      { index: true, element: <OverviewPage /> },
      { path: 'bookings', element: <BookingsPage /> },
      { path: 'bookings/:id', element: <BookingDetailPage /> },
      { path: 'bookings/:id/quotation', element: <QuotationBuilderPage /> },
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
      { path: 'reports', element: <AdminReportsPage /> },
      { path: 'reviews', element: <AdminReviewsPage /> },
      { path: 'settings', element: <AdminSettingsPage /> },
      { path: 'exports', element: <AdminExportsPage /> },
    ],
  },
  { path: '*', element: <NotFound /> },
])
