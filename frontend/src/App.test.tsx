import '@testing-library/jest-dom/vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  getNewsArticles,
  getNewsLogs,
  getNewsOverview,
  getNewsProviders,
  refreshSession,
} from './api'
import App from './App'

vi.mock('./api', () => ({
  ApiError: class ApiError extends Error {
    status = 401
  },
  getNewsArticles: vi.fn(),
  getNewsLogs: vi.fn(),
  getNewsOverview: vi.fn(),
  getNewsProviders: vi.fn(),
  getProfile: vi.fn(),
  login: vi.fn(),
  logout: vi.fn(),
  refreshSession: vi.fn(),
  register: vi.fn(),
}))

describe('authenticated routes', () => {
  afterEach(() => cleanup())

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

  it('shows news source configuration to configured admins', async () => {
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
    vi.mocked(getNewsOverview).mockResolvedValue({
      tableCount: 4,
      totalRows: 0,
      articleCount: 0,
      analysisCount: 0,
      providerCount: 0,
      logCount: 0,
      articlesLastHour: 0,
      enabledProviderCount: 0,
      runningProviderCount: 0,
    })
    vi.mocked(getNewsProviders).mockResolvedValue([])
    vi.mocked(getNewsArticles).mockResolvedValue([])
    vi.mocked(getNewsLogs).mockResolvedValue([])

    render(
      <MemoryRouter initialEntries={['/news']}>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('heading', { name: 'News ingestion', level: 1 })).toBeInTheDocument()
    expect(screen.getByLabelText('Provider page/API URL')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Run now' })).toBeInTheDocument()
  })
})
