import { createContext } from 'react'
import type { UserProfile } from './api'

export interface AuthContextValue {
  user: UserProfile | null
  isLoading: boolean
  initializationError: string
  signIn: (email: string, password: string) => Promise<void>
  signUp: (email: string, password: string, displayName: string) => Promise<void>
  signOut: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)
