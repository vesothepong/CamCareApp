import { lazy, Suspense } from 'react'
import { Navigate, useLocation } from 'react-router'
import { SessionCheck } from './SessionCheck'
import { hasRole, homeFor, useSession } from '@/lib/session'

// Only an admin's very first sign-in needs it (and its QR code drawing).
const SetupAuthenticator = lazy(async () => ({ default: (await import('@/pages/auth/SetupAuthenticator')).SetupAuthenticator }))

/**
 * Lets a page through only for the right person:
 * providers for /provider, admins (who signed in with their authenticator) for /admin.
 * Anyone else goes to the matching sign-in page, which brings them back here afterwards.
 */
export function RequireArea({ area, children }: { area: 'provider' | 'admin'; children: React.ReactNode }) {
  const state = useSession()
  const location = useLocation()
  const signIn = area === 'admin' ? '/admin/sign-in' : '/sign-in'

  if (state.status === 'checking') return <SessionCheck failed={state.failed} />
  if (state.status === 'signedOut') {
    return <Navigate to={signIn} replace state={{ from: location.pathname + location.search, expired: state.reason === 'expired', ended: state.reason }} />
  }

  const { me } = state
  if (area === 'admin') {
    if (!hasRole(me, 'admin')) return <Navigate to={homeFor(me)} replace />
    if (!me.mfaEnabled) return <Suspense fallback={<SessionCheck />}><SetupAuthenticator /></Suspense>
    return children
  }

  if (!hasRole(me, 'provider')) return <Navigate to={hasRole(me, 'admin') ? '/admin' : '/join'} replace />
  return children
}

/** The start page and the sign-in pages: someone already signed in goes straight to their area. */
export function StartRedirect() {
  const state = useSession()
  if (state.status === 'checking') return <SessionCheck failed={state.failed} />
  if (state.status === 'signedOut') return <Navigate to="/sign-in" replace />
  return <Navigate to={homeFor(state.me)} replace />
}

export function RedirectIfSignedIn({ children }: { children: React.ReactNode }) {
  const state = useSession()
  const location = useLocation()
  if (state.status === 'checking') return <SessionCheck failed={state.failed} />
  if (state.status === 'signedIn') {
    const from = (location.state as { from?: string } | null)?.from
    return <Navigate to={from ?? homeFor(state.me)} replace />
  }
  return children
}
