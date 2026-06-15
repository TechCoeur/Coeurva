import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useState,
  type ReactNode,
} from 'react'
import { supabase } from '../lib/supabase'

export type TenantRole = 'owner' | 'accountant' | 'staff' | 'viewer'

interface AuthState {
  userId: string | null
  email: string | null
  tenantId: string | null
  role: TenantRole | null
  loading: boolean
}

interface AuthContextValue extends AuthState {
  refresh: (tenantSlug?: string) => Promise<void>
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({
    userId: null,
    email: null,
    tenantId: null,
    role: null,
    loading: true,
  })

  const refresh = useCallback(async (tenantSlug?: string) => {
    const { data: { session } } = await supabase.auth.getSession()
    if (!session) {
      setState({ userId: null, email: null, tenantId: null, role: null, loading: false })
      return
    }

    const slug = tenantSlug ?? localStorage.getItem('coeurva_tenant')
      ? (JSON.parse(localStorage.getItem('coeurva_tenant')!) as { slug: string }).slug
      : undefined

    const headers: Record<string, string> = {
      Authorization: `Bearer ${session.access_token}`,
    }
    if (slug) headers['X-Tenant-Slug'] = slug

    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/auth/me`, { headers })
      if (!res.ok) throw new Error('me failed')
      const data = await res.json()
      setState({
        userId: data.userId ?? null,
        email: data.email ?? null,
        tenantId: data.tenantId ?? null,
        role: (data.role as TenantRole) ?? null,
        loading: false,
      })
    } catch {
      setState({ userId: null, email: null, tenantId: null, role: null, loading: false })
    }
  }, [])

  useEffect(() => {
    refresh()

    const { data: { subscription } } = supabase.auth.onAuthStateChange(() => {
      refresh()
    })
    return () => subscription.unsubscribe()
  }, [refresh])

  return (
    <AuthContext.Provider value={{ ...state, refresh }}>
      {children}
    </AuthContext.Provider>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used within AuthProvider')
  return ctx
}
