import { afterEach, describe, expect, it, vi } from 'vitest'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

// A fresh session module per test, since it is a single shared instance.
async function freshSession() {
  vi.resetModules()
  return (await import('./session')).session
}

afterEach(() => vi.unstubAllGlobals())

describe('session', () => {
  it('starts signed out when there is no session cookie', async () => {
    fakeApi({ 'POST /api/v1/auth/refresh': () => ({ status: 401, body: { code: 'auth.refresh_missing' } }) })
    const session = await freshSession()
    await session.restore()
    expect(session.snapshot()).toEqual({ status: 'signedOut' })
  })

  it.each([['offline', null], ['too many requests', 429], ['the server is restarting', 503]])('never signs anyone out for: %s', async (_, status) => {
    vi.useFakeTimers()
    let down = false
    const answer = (good: { status: number; body?: unknown }) => () => {
      if (!down) return good
      if (status === null) throw new TypeError('Failed to fetch')
      return { status, body: { title: 'Busy' } }
    }
    fakeApi({ 'POST /api/v1/auth/refresh': answer({ status: 200, body: { ...tokens, expiresInSeconds: 1 } }), 'GET /api/v1/me': answer({ status: 200, body: sampleMe(['provider']) }) })
    const session = await freshSession()

    down = true
    await session.restore()
    expect(session.snapshot()).toMatchObject({ status: 'checking', failed: { status: status ?? 0 } })
    down = false
    await vi.advanceTimersByTimeAsync(5_100) // it looks again by itself
    expect(session.snapshot().status).toBe('signedIn')

    down = true
    const { api } = await import('./api')
    await expect(api('me')).rejects.toMatchObject({ status: status ?? 0 }) // the page shows this error; the person stays signed in
    expect(session.snapshot().status).toBe('signedIn')
    vi.useRealTimers()
  })

  it('restores a session from the cookie and loads who is signed in', async () => {
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['provider']) }),
    })
    const session = await freshSession()
    await session.restore()
    expect(session.snapshot()).toMatchObject({ status: 'signedIn', me: { roles: ['provider'] } })
    const me = calls.find((c) => c.key === 'GET /api/v1/me')!
    expect((me.init.headers as Record<string, string>).Authorization).toBe('Bearer access-1')
    expect((me.init.headers as Record<string, string>)['X-CamCare-Client']).toBe('web')
  })

  it('signs in with email and password and never stores a token in the browser', async () => {
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 401 }),
      'POST /api/v1/auth/login': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    })
    const session = await freshSession()
    await session.restore()
    await session.signInWithPassword('sokha@gmail.com', 'Cool-air-2026')
    expect(session.snapshot().status).toBe('signedIn')
    expect(JSON.stringify({ ...localStorage })).not.toContain('access-1')
    expect(JSON.stringify({ ...sessionStorage })).not.toContain('access-1')
  })

  it('asks for one refresh at a time, even when many calls need a token together', async () => {
    let refreshes = 0
    fakeApi({
      'POST /api/v1/auth/refresh': () => {
        refreshes += 1
        return { status: 200, body: { ...tokens, expiresInSeconds: 1 } } // expires at once: every call wants a refresh
      },
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['provider']) }),
    })
    const session = await freshSession()
    await session.restore()
    refreshes = 0
    const { api } = await import('./api')
    await Promise.all([api('me'), api('me'), api('me')])
    expect(refreshes).toBe(1)
  })

  it('ends the session when the backend says 401, and says why', async () => {
    let meStatus = 200
    fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => (meStatus === 200 ? { status: 200, body: sampleMe(['provider']) } : { status: 401 }),
    })
    const session = await freshSession()
    await session.restore()
    meStatus = 401
    const { api } = await import('./api')
    await expect(api('me')).rejects.toMatchObject({ status: 401 })
    expect(session.snapshot()).toEqual({ status: 'signedOut', reason: 'expired' })
  })

  it('signs out on the server and in the browser', async () => {
    const { calls } = fakeApi({
      'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
      'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['provider']) }),
      'POST /api/v1/auth/logout': () => ({ status: 204 }),
    })
    const session = await freshSession()
    await session.restore()
    await session.signOut()
    expect(calls.some((c) => c.key === 'POST /api/v1/auth/logout')).toBe(true)
    expect(session.snapshot().status).toBe('signedOut')
  })
})

describe('homeFor', () => {
  it('sends admins, providers and everyone else to the right place', async () => {
    const { homeFor } = await import('./session')
    expect(homeFor(sampleMe(['admin']) as never)).toBe('/admin')
    expect(homeFor(sampleMe(['customer', 'provider']) as never)).toBe('/provider')
    expect(homeFor(sampleMe(['customer']) as never)).toBe('/join')
  })
})
