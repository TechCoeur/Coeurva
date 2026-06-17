import { useEffect, useRef } from 'react'
import { useNavigate } from 'react-router-dom'
import { supabase } from '../lib/supabase'

const apiUrl = import.meta.env.VITE_API_URL as string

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
          headers: {
            'Authorization': `Bearer ${data.session.access_token}`,
            'Content-Type': 'application/json',
          },
        })

        if (!res.ok) throw new Error(`ensure-tenant failed: ${res.status}`)

        const { onboardingCompleted } = await res.json() as { isNew: boolean; tenantId: string; onboardingCompleted: boolean }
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
    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh' }}>
      <p style={{ color: '#5f6368' }}>Completing sign-in…</p>
    </div>
  )
}
