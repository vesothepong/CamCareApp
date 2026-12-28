import i18n from '@/i18n'

/**
 * Talks to the CamCare backend. Every page goes through here, so errors look the same everywhere.
 *
 * The browser calls the API on its own address (/api/...): in development Vite passes it to the backend, in production
 * the reverse proxy does (Phase 12). Sign-in (step 10.2) keeps the access token in memory only, never in storage.
 */

/** An error the page can show. `code` is the backend's stable code (for example "otp.expired"). */
export class ApiError extends Error {
  readonly status: number
  readonly code: string
  /** Per-field messages from a validation problem, keyed by the field name in camelCase. */
  readonly fields: Record<string, string[]>

  constructor(status: number, code: string, message: string, fields: Record<string, string[]> = {}) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.code = code
    this.fields = fields
  }
}

export const offlineError = () => new ApiError(0, 'network.offline', i18n.t('common.offline'))

type Options = {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  body?: unknown
  query?: Record<string, string | number | boolean | undefined | null>
  signal?: AbortSignal
  /** Send the access token (default). Sign-in routes pass false. */
  auth?: boolean
}

type Hooks = {
  /** Returns a valid access token, or null when nobody is signed in. Set by the session in step 10.2. */
  accessToken: () => Promise<string | null>
  /** Called when a signed-in call gets 401: the session has ended. */
  /** The API said the session is no longer valid; the code says why (auth.account_suspended, auth.account_deleted, …). */
  onUnauthorized: (code: string) => void
}

const hooks: Hooks = {
  accessToken: async () => null,
  onUnauthorized: () => {},
}

/** A valid access token for connections that are not plain requests (the live chat). */
export function currentAccessToken() {
  return hooks.accessToken()
}

export function configureApi(next: Partial<Hooks>) {
  Object.assign(hooks, next)
}

export function buildUrl(path: string, query?: Options['query']): string {
  const url = new URL(path.startsWith('/') ? path : `/api/v1/${path}`, window.location.origin)
  for (const [key, value] of Object.entries(query ?? {})) {
    if (value !== undefined && value !== null && value !== '') url.searchParams.set(key, String(value))
  }
  return url.pathname + url.search
}

export async function api<T>(path: string, options: Options = {}): Promise<T> {
  const { method = 'GET', body, query, signal, auth = true } = options
  // Tells the backend this is the web app, so sign-in keeps the refresh token in an HttpOnly cookie (step 10.2).
  const headers: Record<string, string> = { Accept: 'application/json', 'X-CamCare-Client': 'web', 'Accept-Language': i18n.language === 'km' ? 'km' : 'en' }
  let payload: BodyInit | undefined

  if (body instanceof FormData) {
    payload = body
  } else if (body !== undefined) {
    headers['Content-Type'] = 'application/json'
    payload = JSON.stringify(body)
  }

  if (auth) {
    const token = await hooks.accessToken()
    if (token) headers.Authorization = `Bearer ${token}`
  }

  let response: Response
  try {
    response = await fetch(buildUrl(path, query), { method, headers, body: payload, signal, credentials: 'same-origin' })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw offlineError()
  }

  if (!response.ok) {
    const error = await problem(response)
    if (response.status === 401 && auth) hooks.onUnauthorized(error.code)
    throw error
  }

  if (response.status === 204) return undefined as T
  const text = await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

/** The backend answers errors as ProblemDetails: { title, status, detail, code, errors }. */
export async function problem(response: Response): Promise<ApiError> {
  type Problem = { title?: string; detail?: string; code?: string; errors?: Record<string, string[]> }
  let body: Problem = {}
  try {
    body = (await response.json()) as Problem
  } catch {
    // Not JSON (a proxy error page, for example): fall back to a general message.
  }

  const fields = Object.fromEntries(
    Object.entries(body.errors ?? {}).map(([key, value]) => [key.charAt(0).toLowerCase() + key.slice(1), value]),
  )
  const firstField = Object.values(fields)[0]?.[0]
  const message = body.detail ?? firstField ?? body.title ?? i18n.t('common.failed', { status: response.status })
  return new ApiError(response.status, body.code ?? `http.${response.status}`, message, fields)
}
