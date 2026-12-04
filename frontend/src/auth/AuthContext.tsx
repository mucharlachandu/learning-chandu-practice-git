import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { api, ApiError, refreshCsrf } from '../api/client'
import type { Me } from '../api/types'

interface AuthState {
  me: Me | null
  loading: boolean
  isStaff: boolean
  isAdmin: boolean
  isCustomer: boolean
  login(email: string, password: string): Promise<void>
  register(data: { email: string; password: string; firstName: string; lastName: string }): Promise<boolean>
  logout(): Promise<void>
  reload(): Promise<void>
}

const AuthContext = createContext<AuthState | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [me, setMe] = useState<Me | null>(null)
  const [loading, setLoading] = useState(true)

  const reload = useCallback(async () => {
    try {
      setMe(await api.get<Me>('/api/auth/me'))
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) setMe(null)
      else throw e
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => { void reload() }, [reload])

  const value = useMemo<AuthState>(() => ({
    me,
    loading,
    isStaff: !!me?.roles.some(r => r === 'Employee' || r === 'Admin'),
    isAdmin: !!me?.roles.includes('Admin'),
    isCustomer: !!me?.roles.includes('Customer'),
    async login(email, password) {
      await api.post('/api/auth/login', { email, password })
      await refreshCsrf()
      await reload()
    },
    async register(data) {
      const result = await api.post<{ userId?: string }>('/api/auth/register', data)
      await refreshCsrf()
      await reload()
      return !!result?.userId
    },
    async logout() {
      try { await api.post('/api/auth/logout') } finally {
        await refreshCsrf()
        setMe(null)
      }
    },
    reload,
  }), [me, loading, reload])

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth(): AuthState {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider')
  return ctx
}
