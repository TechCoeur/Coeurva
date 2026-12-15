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
import { ADMIN_IDLE_TIMEOUT_MINUTES, hasAdminClaim, hasVerifiedMfa } from '../lib/adminSession'
import type { Session } from '@supabase/supabase-js'

interface AdminAuthState {
  session: Session | null
  agentName: string | null
  agentEmail: string | null
  isAdmin: boolean
  /** True once the session has passed the second factor (aal2). */
  mfaVerified: boolean
  loading: boolean
}

interface AdminAuthContextValue extends AdminAuthState {
  signOut: () => Promise<void>
  /** Re-read the session, e.g. after the MFA step upgraded the token. */
  refresh: () => Promise<void>
}

const AdminAuthContext = createContext<AdminAuthContextValue | null>(null)

export function AdminAuthProvider({ children }: { children: ReactNode }) {
  useAdminBranding()

  const [state, setState] = useState<AdminAuthState>({
    session: null,
    agentName: null,
    agentEmail: null,
    isAdmin: false,
    mfaVerified: false,
    loading: true,
  })

  const resolve = useCallback(async (session: Session | null) => {
    if (!session) {
      setState({ session: null, agentName: null, agentEmail: null, isAdmin: false, mfaVerified: false, loading: false })
      return
    }
    const isAdmin = hasAdminClaim(session.access_token)
    setState({
      session,
      agentName: session.user.user_metadata?.full_name ?? session.user.email ?? null,
      agentEmail: session.user.email ?? null,
      isAdmin,
      mfaVerified: isAdmin && hasVerifiedMfa(session.access_token),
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

  const refresh = useCallback(async () => {
    const { data } = await supabase.auth.refreshSession()
    await resolve(data.session)
  }, [resolve])

  // Idle timeout: sign out an unattended portal session (it exposes cross-tenant data).
  const signedIn = state.session !== null
  useEffect(() => {
    if (!signedIn) return
    const limitMs = ADMIN_IDLE_TIMEOUT_MINUTES * 60 * 1000
    let timer = setTimeout(() => void signOut(), limitMs)
    const reset = () => {
      clearTimeout(timer)
      timer = setTimeout(() => void signOut(), limitMs)
    }
    const events = ['mousemove', 'keydown', 'click', 'scroll', 'touchstart'] as const
    events.forEach(e => document.addEventListener(e, reset, { passive: true }))
    return () => {
      clearTimeout(timer)
      events.forEach(e => document.removeEventListener(e, reset))
    }
  }, [signedIn, signOut])

  return (
    <AdminAuthContext.Provider value={{ ...state, signOut, refresh }}>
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
