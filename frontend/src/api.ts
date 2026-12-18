export interface UserProfile {
  id: string
  email: string
  displayName: string | null
  isMarketDataAdmin: boolean
}

export interface AuthResponse {
  accessToken: string
  accessTokenExpiresAt: string
  user: UserProfile
}

export interface MarketDataOverview {
  tableCount: number
  totalRows: number
  tickCount: number
  candleCount: number
  providerCount: number
  instrumentCount: number
  logCount: number
  ticksLastHour: number
  enabledProviderCount: number
  runningProviderCount: number
}

export interface MarketInstrument {
  id: string
  provider: string
  canonicalSymbol: string
  providerSymbol: string
  providerInstrumentId: string
  isEnabled: boolean
}

export interface MarketDataProvider {
  id: string
  provider: string
  transport: string
  isEnabled: boolean
  status: string
  hasCredentials: boolean
  lastConnectedAt: string | null
  lastTickAt: string | null
  lastError: string | null
  instruments: MarketInstrument[]
}

export interface MarketDataLog {
  id: number
  occurredAt: string
  provider: string | null
  level: string
  event: string
  message: string
}

export interface NewsOverview {
  tableCount: number
  totalRows: number
  articleCount: number
  analysisCount: number
  providerCount: number
  logCount: number
  articlesLastHour: number
  enabledProviderCount: number
  runningProviderCount: number
}

export interface NewsProvider {
  id: string
  provider: string
  sourceUrl: string
  integrationType: string
  pollIntervalSeconds: number
  isEnabled: boolean
  status: string
  lastRunAt: string | null
  lastSuccessfulRunAt: string | null
  lastArticleAt: string | null
  lastError: string | null
}

export interface NewsArticle {
  id: number
  provider: string
  externalId: string | null
  title: string
  summary: string | null
  url: string
  publishedAt: string | null
  fetchedAt: string
}

export interface NewsServiceLog {
  id: number
  occurredAt: string
  provider: string | null
  level: string
  event: string
  message: string
}

interface CsrfTokenResponse {
  token: string
}

interface AccountErrorResponse {
  code?: string
  errors?: string[]
  message?: string
}

export class ApiError extends Error {
  public readonly status: number

  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

const defaultApiBaseUrl = 'https://localhost:5001'
const apiBaseUrl = (import.meta.env.VITE_API_BASE_URL ?? defaultApiBaseUrl).replace(/\/$/, '')
let accessToken: string | null = null
let csrfToken: string | null = null
let refreshInFlight: Promise<AuthResponse | null> | null = null

export function setAccessToken(token: string | null) {
  accessToken = token
}

async function ensureCsrfToken(): Promise<string> {
  if (csrfToken) {
    return csrfToken
  }

  const response = await fetch(`${apiBaseUrl}/api/auth/csrf`, { credentials: 'include' })
  if (!response.ok) {
    throw new ApiError('Could not start a secure session. Please try again.', response.status)
  }

  const result = (await response.json()) as CsrfTokenResponse
  csrfToken = result.token
  return csrfToken
}

async function readError(response: Response): Promise<ApiError> {
  let message = 'The request could not be completed. Please try again.'
  try {
    const body = (await response.json()) as AccountErrorResponse
    if (body.errors?.length) {
      message = body.errors.join(' ')
    } else if (body.message) {
      message = body.message
    } else if (body.code === 'invalid_credentials') {
      message = 'The email or password is incorrect.'
    } else if (body.code === 'invalid_refresh_token') {
      message = 'Your session has expired. Please sign in again.'
    }
  } catch {
    // Keep a useful generic message when the server does not return JSON.
  }
  return new ApiError(message, response.status)
}

async function csrfRequest(path: string, body?: unknown): Promise<AuthResponse> {
  const token = await ensureCsrfToken()
  const response = await fetch(`${apiBaseUrl}/api/auth/${path}`, {
    method: 'POST',
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
      'X-CSRF-TOKEN': token,
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  })

  if (!response.ok) {
    throw await readError(response)
  }

  const result = (await response.json()) as AuthResponse
  setAccessToken(result.accessToken)
  return result
}

export function register(email: string, password: string, displayName: string) {
  return csrfRequest('register', { email, password, displayName })
}

export function login(email: string, password: string) {
  return csrfRequest('login', { email, password })
}

export function refreshSession(): Promise<AuthResponse | null> {
  if (!refreshInFlight) {
    refreshInFlight = csrfRequest('refresh')
      .catch((error: unknown) => {
        if (error instanceof ApiError && error.status === 401) {
          setAccessToken(null)
          return null
        }
        throw error
      })
      .finally(() => {
        refreshInFlight = null
      })
  }
  return refreshInFlight
}

export async function logout(): Promise<void> {
  const token = await ensureCsrfToken()
  const response = await fetch(`${apiBaseUrl}/api/auth/logout`, {
    method: 'POST',
    credentials: 'include',
    headers: { 'X-CSRF-TOKEN': token },
  })
  setAccessToken(null)
  if (!response.ok) {
    throw await readError(response)
  }
}

export async function getProfile(retriedAfterRefresh = false): Promise<UserProfile> {
  const response = await authorizedRequest('/api/auth/profile', {}, retriedAfterRefresh)
  if (!response.ok) {
    throw await readError(response)
  }

  return (await response.json()) as UserProfile
}

export async function getMarketDataOverview() {
  return readJson<MarketDataOverview>(await authorizedRequest('/api/market-data/overview'))
}

export async function getMarketDataProviders() {
  return readJson<MarketDataProvider[]>(await authorizedRequest('/api/market-data/providers'))
}

export async function getMarketDataLogs() {
  return readJson<MarketDataLog[]>(await authorizedRequest('/api/market-data/logs?limit=100'))
}

export async function saveMarketDataProvider(
  provider: string,
  transport: string,
  isEnabled: boolean,
  credentials: Record<string, string>,
) {
  return readJson<MarketDataProvider>(await authorizedRequest(
    `/api/market-data/providers/${encodeURIComponent(provider)}`,
    {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ transport, isEnabled, credentials }),
    },
  ))
}

export async function saveMarketInstrument(instrument: Omit<MarketInstrument, 'id'>) {
  return readJson<MarketInstrument>(await authorizedRequest('/api/market-data/instruments', {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(instrument),
  }))
}

export async function runMarketDataProvider(provider: string) {
  await authorizedRequest(`/api/market-data/providers/${encodeURIComponent(provider)}/run`, {
    method: 'POST',
  })
}

export async function stopMarketDataProvider(provider: string) {
  await authorizedRequest(`/api/market-data/providers/${encodeURIComponent(provider)}/stop`, {
    method: 'POST',
  })
}

export async function getNewsOverview() {
  return readJson<NewsOverview>(await authorizedRequest('/api/news/admin/overview'))
}

export async function getNewsProviders() {
  return readJson<NewsProvider[]>(await authorizedRequest('/api/news/admin/providers'))
}

export async function getNewsArticles() {
  return readJson<NewsArticle[]>(await authorizedRequest('/api/news/articles?limit=100'))
}

export async function getNewsLogs() {
  return readJson<NewsServiceLog[]>(await authorizedRequest('/api/news/admin/logs?limit=100'))
}

export async function saveNewsProvider(
  provider: string,
  sourceUrl: string,
  integrationType: string,
  pollIntervalSeconds: number,
  isEnabled: boolean,
) {
  return readJson<NewsProvider>(await authorizedRequest(
    `/api/news/admin/providers/${encodeURIComponent(provider)}`,
    {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ sourceUrl, integrationType, pollIntervalSeconds, isEnabled }),
    },
  ))
}

export async function runNewsProvider(provider: string) {
  await authorizedRequest(`/api/news/admin/providers/${encodeURIComponent(provider)}/run`, {
    method: 'POST',
  })
}

export async function stopNewsProvider(provider: string) {
  await authorizedRequest(`/api/news/admin/providers/${encodeURIComponent(provider)}/stop`, {
    method: 'POST',
  })
}

async function authorizedRequest(
  path: string,
  init: RequestInit = {},
  retriedAfterRefresh = false,
): Promise<Response> {
  const headers = new Headers(init.headers)
  headers.set('Authorization', `Bearer ${accessToken}`)
  const response = await fetch(`${apiBaseUrl}${path}`, { ...init, headers })
  if (response.status !== 401) {
    if (!response.ok) {
      throw await readError(response)
    }
    return response
  }
  if (retriedAfterRefresh) {
    throw await readError(response)
  }
  const refreshed = await refreshSession()
  if (!refreshed) {
    throw new ApiError('Your session has expired. Please sign in again.', 401)
  }
  return authorizedRequest(path, init, true)
}

async function readJson<T>(response: Response): Promise<T> {
  return (await response.json()) as T
}
