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

    supabase.auth.getSession().then(async ({ data, error }) => {
      if (error || !data.session) {
        navigate('/login?error=auth_failed', { replace: true })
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

        const { isNew } = await res.json() as { isNew: boolean; tenantId: string }
        navigate(isNew ? '/onboarding' : '/dashboard', { replace: true })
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
