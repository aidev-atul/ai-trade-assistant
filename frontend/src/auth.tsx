import { useEffect, useMemo, useState, type ReactNode } from 'react'
import {
  login as loginRequest,
  logout as logoutRequest,
  refreshSession,
  register as registerRequest,
  type UserProfile,
} from './api'
import { AuthContext, type AuthContextValue } from './auth-context'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserProfile | null>(null)
  const [isLoading, setIsLoading] = useState(true)
  const [initializationError, setInitializationError] = useState('')

  useEffect(() => {
    let active = true
    refreshSession()
      .then((session) => {
        if (active) {
          setUser(session?.user ?? null)
        }
      })
      .catch(() => {
        if (active) {
          setUser(null)
          setInitializationError('Your session could not be checked. Confirm the API is available, then sign in.')
        }
      })
      .finally(() => {
        if (active) {
          setIsLoading(false)
        }
      })
    return () => {
      active = false
    }
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({
      user,
      isLoading,
      initializationError,
      async signIn(email, password) {
        const session = await loginRequest(email, password)
        setUser(session.user)
        setInitializationError('')
      },
      async signUp(email, password, displayName) {
        const session = await registerRequest(email, password, displayName)
        setUser(session.user)
        setInitializationError('')
      },
      async signOut() {
        await logoutRequest()
        setUser(null)
      },
    }),
    [initializationError, isLoading, user],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
