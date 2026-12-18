import { beforeEach, describe, expect, it, vi } from 'vitest'

describe('authentication API client', () => {
  beforeEach(() => {
    vi.resetModules()
  })

  it('fetches a CSRF token and sends it with credentialed sign-in', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(new Response(JSON.stringify({ token: 'csrf-token' }), { status: 200 }))
      .mockResolvedValueOnce(new Response(JSON.stringify({
        accessToken: 'access-token',
        accessTokenExpiresAt: '2026-12-13T21:00:00Z',
        user: { id: 'user-id', email: 'trader@example.test', displayName: null, isMarketDataAdmin: false },
      }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)

    const { login } = await import('./api')
    await login('trader@example.test', 'MarketPass!2026')

    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(fetchMock.mock.calls[0][0]).toBe('https://localhost:5001/api/auth/csrf')
    expect(fetchMock.mock.calls[1][0]).toBe('https://localhost:5001/api/auth/login')
    expect(fetchMock.mock.calls[0][1]).toEqual({ credentials: 'include' })
    expect(fetchMock.mock.calls[1][1]).toMatchObject({
      method: 'POST',
      credentials: 'include',
      headers: {
        'Content-Type': 'application/json',
        'X-CSRF-TOKEN': 'csrf-token',
      },
    })
    expect(localStorage.length).toBe(0)
  })
})
