import i18n, { hasSavedLanguage, setLanguage } from '@/i18n'
import { useSyncExternalStore } from 'react'
import { api, ApiError, configureApi } from './api'

/** The signed-in person, as GET /api/v1/me returns them. */
export type Me = {
  id: string
  displayName: string
  phone: string | null
  email: string | null
  roles: string[]
  language: string
  mfaEnabled: boolean
}

/** Why a signed-in person was signed out: the session ran out, an admin suspended the account, or it was deleted. */
export type EndReason = 'expired' | 'suspended' | 'deleted'

/** `failed`: CamCare could not be reached (or was too busy), so nobody knows yet who is signed in. The page offers to try again. */
export type SessionState = { status: 'checking'; failed?: ApiError } | { status: 'signedOut'; reason?: EndReason } | { status: 'signedIn'; me: Me }

type Tokens = { accessToken: string; expiresInSeconds: number; isNewUser?: boolean | null }

/**
 * Who is signed in on this browser.
 * The access token lives only in this module's memory (15 minutes). The refresh token is an HttpOnly cookie set by the
 * backend, so this code never sees it: opening the page or a new tab just asks /auth/refresh, and the cookie answers.
 */
class Session {
  private state: SessionState = { status: 'checking' }
  private listeners = new Set<() => void>()
  private accessToken: string | null = null
  private expiresAt = 0
  private refreshing: Promise<boolean> | null = null
  private retry: ReturnType<typeof setTimeout> | undefined

  constructor() {
    configureApi({
      accessToken: () => this.validAccessToken(),
      onUnauthorized: (code) => this.end(code === 'auth.account_suspended' ? 'suspended' : code === 'auth.account_deleted' ? 'deleted' : 'expired'),
    })
  }

  subscribe = (listener: () => void) => {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }

  snapshot = () => this.state

  /** On page load: is there still a session cookie? */
  async restore() {
    clearTimeout(this.retry)
    try {
      if (await this.refresh()) await this.loadMe()
      else this.set({ status: 'signedOut' })
    } catch (error) {
      this.waitForServer(error as ApiError)
    }
  }

  /** The person may well be signed in: say what is wrong and look again in a few seconds, instead of asking for the password. */
  private waitForServer(error: ApiError) {
    this.set({ status: 'checking', failed: error })
    this.retry = setTimeout(() => void this.restore(), 5_000)
  }

  // Providers (and customers who want to become one) sign in with email and password, as in the iOS app.
  /** Creates a customer account (the start of becoming a provider) and signs in. The phone number is required. */
  async register(details: { displayName: string; email: string; phone: string; password: string }) {
    const language = i18n.language === 'km' ? 'km' : 'en'
    this.keep(await api<Tokens>('auth/register', { method: 'POST', body: { ...details, language }, auth: false }))
    await this.loadMe()
  }

  /** Emails a 6-digit code to reset the password. The answer is the same whether or not the email has an account. */
  async requestPasswordReset(email: string) {
    await api<{ expiresInSeconds: number }>('auth/password/forgot', { method: 'POST', body: { email }, auth: false })
  }

  /** Sets a new password with the emailed code, and signs in. */
  async resetPassword(email: string, code: string, newPassword: string) {
    this.keep(await api<Tokens>('auth/password/reset', { method: 'POST', body: { email, code, newPassword }, auth: false }))
    await this.loadMe()
  }

  /** Email and password. Admins also give the authenticator code when the backend asks for it (auth.mfa_required). */
  async signInWithPassword(email: string, password: string, totpCode?: string) {
    this.keep(await api<Tokens>('auth/login', { method: 'POST', body: { email, password, totpCode: totpCode || null }, auth: false }))
    await this.loadMe()
  }

  async signOut() {
    try {
      await api('auth/logout', { method: 'POST', body: {}, auth: false })
    } catch {
      // Signing out on this browser goes ahead even if the server could not be reached.
    }
    this.end()
  }

  /** After the account was deleted: the server already ended every session, so this only forgets it here. */
  accountDeleted() {
    this.end('deleted')
  }

  async reloadMe() {
    await this.loadMe()
  }

  /** Name and preferred language (used for texts we send); the answer replaces the signed-in person's details. */
  async updateMe(change: { displayName?: string; language?: 'en' | 'km'; phone?: string }) {
    const me = await api<Me>('me', { method: 'PATCH', body: change })
    this.set({ status: 'signedIn', me })
    return me
  }

  /** Ends every session of this account (other phones and computers too), then this one. */
  async signOutEverywhere() {
    await api('auth/logout-all', { method: 'POST' })
    await this.signOut()
  }

  private async loadMe() {
    try {
      const me = await api<Me>('me')
      // A new browser follows the account's language; a choice made on this browser stays.
      if (!hasSavedLanguage() && (me.language === 'en' || me.language === 'km') && i18n.language !== me.language) setLanguage(me.language)
      this.set({ status: 'signedIn', me })
    } catch (error) {
      if (isTemporary(error)) {
        this.waitForServer(error)
        return
      }
      this.end()
    }
  }

  private keep(tokens: Tokens) {
    this.accessToken = tokens.accessToken
    this.expiresAt = Date.now() + tokens.expiresInSeconds * 1000
  }

  /** A token good for at least another 30 seconds, refreshing first if needed. One refresh at a time: the backend
   * treats a refresh token used twice as stolen and ends every session. */
  private async validAccessToken(): Promise<string | null> {
    if (this.accessToken && this.expiresAt - Date.now() > 30_000) return this.accessToken
    if (this.state.status !== 'signedIn' && this.state.status !== 'checking') return null
    return (await this.refresh()) ? this.accessToken : null
  }

  /** False when the session has ended. Throws when that is not known: offline, too many requests, or the server is restarting. */
  private refresh(): Promise<boolean> {
    this.refreshing ??= (async () => {
      try {
        this.keep(await api<Tokens>('auth/refresh', { method: 'POST', body: {}, auth: false }))
        return true
      } catch (error) {
        if (isTemporary(error)) throw error
        this.accessToken = null
        return false
      } finally {
        this.refreshing = null
      }
    })()
    return this.refreshing
  }

  private end(reason?: EndReason) {
    const wasSignedIn = this.state.status === 'signedIn'
    this.accessToken = null
    this.expiresAt = 0
    this.set({ status: 'signedOut', reason: wasSignedIn ? reason : undefined })
  }

  private set(next: SessionState) {
    this.state = next
    this.listeners.forEach((listener) => listener())
  }
}

/** An error that says nothing about the session: it must never sign anyone out. */
function isTemporary(error: unknown): error is ApiError {
  return error instanceof ApiError && (error.status === 0 || error.status === 429 || error.status >= 500)
}

export const session = new Session()

export function useSession(): SessionState {
  return useSyncExternalStore(session.subscribe, session.snapshot)
}

export function hasRole(me: Me, role: 'admin' | 'provider' | 'customer') {
  return me.roles.map((r) => r.toLowerCase()).includes(role)
}

/** Where someone lands after signing in. */
export function homeFor(me: Me): string {
  if (hasRole(me, 'admin')) return '/admin'
  if (hasRole(me, 'provider')) return '/provider'
  return '/join'
}
