import { useTranslation } from 'react-i18next'
import { Navigate, useLocation } from 'react-router'
import { FullPageSpinner } from '@/components/ui/spinner'
import { hasRole, homeFor, useSession } from '@/lib/session'
import { SetupAuthenticator } from '@/pages/auth/SetupAuthenticator'

/**
 * Lets a page through only for the right person:
 * providers for /provider, admins (who signed in with their authenticator) for /admin.
 * Anyone else goes to the matching sign-in page, which brings them back here afterwards.
 */
export function RequireArea({ area, children }: { area: 'provider' | 'admin'; children: React.ReactNode }) {
  const { t } = useTranslation()
  const state = useSession()
  const location = useLocation()
  const signIn = area === 'admin' ? '/admin/sign-in' : '/sign-in'

  if (state.status === 'checking') return <FullPageSpinner label={t('auth.checking')} />
  if (state.status === 'signedOut') {
    return <Navigate to={signIn} replace state={{ from: location.pathname + location.search, expired: state.reason === 'expired', ended: state.reason }} />
  }

  const { me } = state
  if (area === 'admin') {
    if (!hasRole(me, 'admin')) return <Navigate to={homeFor(me)} replace />
    if (!me.mfaEnabled) return <SetupAuthenticator />
    return children
  }

  if (!hasRole(me, 'provider')) return <Navigate to={hasRole(me, 'admin') ? '/admin' : '/join'} replace />
  return children
}

/** The start page and the sign-in pages: someone already signed in goes straight to their area. */
export function StartRedirect() {
  const { t } = useTranslation()
  const state = useSession()
  if (state.status === 'checking') return <FullPageSpinner label={t('auth.checking')} />
  if (state.status === 'signedOut') return <Navigate to="/sign-in" replace />
  return <Navigate to={homeFor(state.me)} replace />
}

export function RedirectIfSignedIn({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const state = useSession()
  const location = useLocation()
  if (state.status === 'checking') return <FullPageSpinner label={t('auth.checking')} />
  if (state.status === 'signedIn') {
    const from = (location.state as { from?: string } | null)?.from
    return <Navigate to={from ?? homeFor(state.me)} replace />
  }
  return children
}
