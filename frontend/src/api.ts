export interface UserProfile {
  id: string
  email: string
  displayName: string | null
}

export interface AuthResponse {
  accessToken: string
  accessTokenExpiresAt: string
  user: UserProfile
}

interface CsrfTokenResponse {
  token: string
}

interface AccountErrorResponse {
  code?: string
  errors?: string[]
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
  const response = await fetch(`${apiBaseUrl}/api/auth/profile`, {
    headers: { Authorization: `Bearer ${accessToken}` },
  })

  if (response.status === 401) {
    if (retriedAfterRefresh) {
      throw await readError(response)
    }
    const refreshed = await refreshSession()
    if (!refreshed) {
      throw new ApiError('Your session has expired. Please sign in again.', 401)
    }
    return getProfile(true)
  }
  if (!response.ok) {
    throw await readError(response)
  }

  return (await response.json()) as UserProfile
}
