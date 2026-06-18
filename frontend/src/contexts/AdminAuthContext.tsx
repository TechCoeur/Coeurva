import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useState,
  type ReactNode,
} from 'react'

function useAdminBranding() {
  useEffect(() => {
    const prevTitle = document.title
    const faviconEl = document.querySelector<HTMLLinkElement>('link[rel~="icon"]')
    const prevFavicon = faviconEl?.href ?? null

    document.title = 'TechCoeur × Coeurva'
    if (faviconEl) faviconEl.href = '/favicon-techcoeur.png'

    return () => {
      document.title = prevTitle
      if (faviconEl && prevFavicon) faviconEl.href = prevFavicon
    }
  }, [])
}
import { supabase } from '../lib/supabase'
import type { Session } from '@supabase/supabase-js'

interface AdminAuthState {
  session: Session | null
  agentName: string | null
  agentEmail: string | null
  isAdmin: boolean
  loading: boolean
}

interface AdminAuthContextValue extends AdminAuthState {
  signOut: () => Promise<void>
}

const AdminAuthContext = createContext<AdminAuthContextValue | null>(null)

function hasAdminClaim(session: Session): boolean {
  try {
    // Supabase stores custom claims in app_metadata, accessible via JWT payload
    const payload = JSON.parse(atob(session.access_token.split('.')[1]))
    return payload?.app_metadata?.techcoeur_admin === true
  } catch {
    return false
  }
}

export function AdminAuthProvider({ children }: { children: ReactNode }) {
  useAdminBranding()

  const [state, setState] = useState<AdminAuthState>({
    session: null,
    agentName: null,
    agentEmail: null,
    isAdmin: false,
    loading: true,
  })

  const resolve = useCallback(async (session: Session | null) => {
    if (!session) {
      setState({ session: null, agentName: null, agentEmail: null, isAdmin: false, loading: false })
      return
    }
    const isAdmin = hasAdminClaim(session)
    setState({
      session,
      agentName: session.user.user_metadata?.full_name ?? session.user.email ?? null,
      agentEmail: session.user.email ?? null,
      isAdmin,
      loading: false,
    })
  }, [])

  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => resolve(data.session))

    const { data: { subscription } } = supabase.auth.onAuthStateChange((_event, session) => {
      resolve(session)
    })
    return () => subscription.unsubscribe()
  }, [resolve])

  const signOut = useCallback(async () => {
    await supabase.auth.signOut()
  }, [])

  return (
    <AdminAuthContext.Provider value={{ ...state, signOut }}>
      {children}
    </AdminAuthContext.Provider>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAdminAuth() {
  const ctx = useContext(AdminAuthContext)
  if (!ctx) throw new Error('useAdminAuth must be used within AdminAuthProvider')
  return ctx
}
