import { useEffect, useRef } from 'react'
import { useNavigate } from 'react-router-dom'
import { supabase } from '../lib/supabase'

const apiUrl = import.meta.env.VITE_API_URL as string

// Abort a hung ensure-tenant call so the user isn't stuck on the spinner.
// On timeout the existing catch falls back to /onboarding.
const ENSURE_TENANT_TIMEOUT_MS = 15_000

export function AuthCallbackPage() {
  const navigate = useNavigate()
  const handled = useRef(false)

  useEffect(() => {
    if (handled.current) return
    handled.current = true

    // Supabase puts OAuth errors in the URL hash or query string before our
    // JS runs. Capture them so we can show a specific message on the login page.
    const urlParams = new URLSearchParams(
      window.location.hash.startsWith('#')
        ? window.location.hash.slice(1)
        : window.location.search
    )
    const oauthError = urlParams.get('error')
    const oauthErrorDesc = urlParams.get('error_description') ?? ''

    if (oauthError) {
      const isEmailConflict =
        oauthErrorDesc.toLowerCase().includes('already registered') ||
        oauthErrorDesc.toLowerCase().includes('already exists') ||
        oauthErrorDesc.toLowerCase().includes('email') ||
        oauthError === 'access_denied'
      const code = isEmailConflict ? 'email_conflict' : 'auth_failed'
      navigate(`/login?error=${code}`, { replace: true })
      return
    }

    supabase.auth.getSession().then(async ({ data, error }) => {
      if (error || !data.session) {
        const isEmailConflict =
          error?.message?.toLowerCase().includes('already registered') ||
          error?.message?.toLowerCase().includes('already exists') ||
          error?.message?.toLowerCase().includes('email')
        const code = isEmailConflict ? 'email_conflict' : 'auth_failed'
        navigate(`/login?error=${code}`, { replace: true })
        return
      }

      try {
        const res = await fetch(`${apiUrl}/api/auth/ensure-tenant`, {
          method: 'POST',
          signal: AbortSignal.timeout(ENSURE_TENANT_TIMEOUT_MS),
          headers: {
            'Authorization': `Bearer ${data.session.access_token}`,
            'Content-Type': 'application/json',
          },
        })

        if (!res.ok) throw new Error(`ensure-tenant failed: ${res.status}`)

        const { onboardingCompleted, tenantId, slug } = await res.json() as {
          isNew: boolean; tenantId: string; onboardingCompleted: boolean; slug: string
        }

        // Persist slug so useTenant can resolve the tenant on any page after OAuth.
        const existing = JSON.parse(localStorage.getItem('coeurva_tenant') ?? '{}')
        localStorage.setItem('coeurva_tenant', JSON.stringify({
          ...existing,
          id: tenantId,
          slug,
        }))

        navigate(onboardingCompleted ? '/dashboard' : '/onboarding', { replace: true })
      } catch {
        // Fall back to onboarding on API error — safer than dashboard because
        // an existing user re-running onboarding just re-patches their tenant,
        // while a new user sent to dashboard has a broken, tenantless workspace.
        navigate('/onboarding', { replace: true })
      }
    })
  }, [navigate])

  return (
    <div style={{
      width: '100%',
      minHeight: '100vh',
      background: '#F7F4F2',
      display: 'flex',
      flexDirection: 'column',
      alignItems: 'center',
      justifyContent: 'center',
      gap: 20,
    }}>
      <svg width="40" height="40" viewBox="0 0 40 40" fill="none" aria-hidden="true">
        <circle cx="20" cy="20" r="17" stroke="#E0DAD8" strokeWidth="3" />
        <circle cx="20" cy="20" r="17" stroke="#14408C" strokeWidth="3"
          strokeLinecap="round"
          strokeDasharray="26 80"
          style={{ transformOrigin: '50% 50%', animation: 'spin 0.9s linear infinite' }} />
      </svg>
      <div style={{ textAlign: 'center' }}>
        <p style={{ fontSize: 15, fontWeight: 600, color: '#1C1C2A', margin: 0 }}>Completing sign-in…</p>
        <p style={{ fontSize: 12, color: '#8A8480', margin: '4px 0 0' }}>This will only take a moment.</p>
      </div>
      <style>{`@keyframes spin { to { transform: rotate(360deg); } }`}</style>
    </div>
  )
}
