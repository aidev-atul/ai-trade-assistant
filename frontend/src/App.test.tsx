import '@testing-library/jest-dom/vitest'
import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { refreshSession } from './api'
import App from './App'

vi.mock('./api', () => ({
  ApiError: class ApiError extends Error {
    status = 401
  },
  getProfile: vi.fn(),
  login: vi.fn(),
  logout: vi.fn(),
  refreshSession: vi.fn(),
  register: vi.fn(),
}))

describe('authenticated routes', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    vi.mocked(refreshSession).mockResolvedValue(null)
  })

  it('redirects guests to sign in', async () => {
    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('heading', { name: 'Sign in to your workspace' })).toBeInTheDocument()
    expect(screen.getByText(/Version 0\.0\.0/)).toBeInTheDocument()
  })

  it('shows the dashboard for an authenticated account', async () => {
    vi.mocked(refreshSession).mockResolvedValue({
      accessToken: 'access-token',
      accessTokenExpiresAt: '2026-12-13T21:00:00Z',
      user: { id: 'user-id', email: 'trader@example.test', displayName: null, isMarketDataAdmin: false },
    })

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('heading', { name: /Good to have you here/ })).toBeInTheDocument()
  })

  it('shows market-data administration only to configured admins', async () => {
    vi.mocked(refreshSession).mockResolvedValue({
      accessToken: 'access-token',
      accessTokenExpiresAt: '2026-12-13T21:00:00Z',
      user: {
        id: 'admin-id',
        email: 'admin@example.test',
        displayName: null,
        isMarketDataAdmin: true,
      },
    })

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('link', { name: 'Market data' })).toBeInTheDocument()
  })
})
