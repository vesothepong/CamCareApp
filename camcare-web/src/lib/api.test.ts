import { afterEach, describe, expect, it, vi } from 'vitest'
import { api, ApiError, buildUrl, configureApi } from './api'

afterEach(() => {
  vi.unstubAllGlobals()
  configureApi({ accessToken: async () => null, onUnauthorized: () => {} })
})

describe('api', () => {
  it('builds /api/v1 paths and drops empty query values', () => {
    expect(buildUrl('bookings', { page: 1, status: undefined, as: 'provider', q: '' })).toBe('/api/v1/bookings?page=1&as=provider')
    expect(buildUrl('/hubs/chat')).toBe('/hubs/chat')
  })

  it('sends the access token and parses JSON', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ ok: true }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)
    configureApi({ accessToken: async () => 'token-1' })

    await expect(api<{ ok: boolean }>('me')).resolves.toEqual({ ok: true })
    const init = (fetchMock.mock.calls[0] as unknown as [string, RequestInit])[1]
    expect((init.headers as Record<string, string>).Authorization).toBe('Bearer token-1')
  })

  it('turns ProblemDetails into an ApiError with the backend code and field messages', async () => {
    const body = { title: 'Invalid', status: 400, code: 'validation', errors: { DisplayName: ['Use 2 to 60 characters.'] } }
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(body), { status: 400 })))

    const error = await api('me', { method: 'PATCH', body: {} }).catch((e: unknown) => e)
    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).code).toBe('validation')
    expect((error as ApiError).fields.displayName).toEqual(['Use 2 to 60 characters.'])
    expect((error as ApiError).message).toBe('Use 2 to 60 characters.')
  })

  it('reports a session that ended (401) and a network failure as offline', async () => {
    const ended = vi.fn()
    configureApi({ onUnauthorized: ended })
    vi.stubGlobal('fetch', vi.fn(async () => new Response('', { status: 401 })))
    await expect(api('me')).rejects.toMatchObject({ status: 401 })
    expect(ended).toHaveBeenCalledOnce()

    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('Failed to fetch') }))
    await expect(api('me')).rejects.toMatchObject({ code: 'network.offline' })
  })
})
