import { vi } from 'vitest'

type Handler = (init: RequestInit, url: string) => { status: number; body?: unknown }

/** A tiny stand-in for the backend: maps "METHOD /path" to an answer, and records the calls. */
export function fakeApi(routes: Record<string, Handler>) {
  const calls: { key: string; init: RequestInit }[] = []
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const path = String(input).split('?')[0]
    const key = `${init.method ?? 'GET'} ${path}`
    calls.push({ key, init })
    const handler = routes[key]
    if (!handler) return new Response(JSON.stringify({ title: 'not faked', code: 'test.missing' }), { status: 404 })
    const { status, body } = handler(init, String(input))
    return new Response(body === undefined ? null : JSON.stringify(body), { status })
  })
  vi.stubGlobal('fetch', fetchMock)
  return { calls }
}

export const sampleMe = (roles: string[], extra: Record<string, unknown> = {}) => ({
  id: '0193b7a2-0000-7000-8000-000000000001',
  displayName: 'Sokha Cool Air',
  phone: '+85512345678',
  email: null,
  roles,
  language: 'en',
  mfaEnabled: false,
  ...extra,
})

export const tokens = { accessToken: 'access-1', tokenType: 'Bearer', expiresInSeconds: 900, refreshToken: null, refreshTokenExpiresAt: '2027-01-15T00:00:00Z' }
