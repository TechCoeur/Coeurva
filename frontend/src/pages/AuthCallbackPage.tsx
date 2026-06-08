import { useEffect, useRef } from 'react'
import { useNavigate } from 'react-router-dom'
import { supabase } from '../lib/supabase'

export function AuthCallbackPage() {
  const navigate = useNavigate()
  const handled = useRef(false)

  useEffect(() => {
    if (handled.current) return
    handled.current = true

    supabase.auth.getSession().then(({ data, error }) => {
      if (error || !data.session) {
        navigate('/login?error=auth_failed', { replace: true })
        return
      }

      // Session is set — Supabase auto-creates the user on first OAuth login
      // and links to an existing account if the email matches
      navigate('/dashboard', { replace: true })
    })
  }, [navigate])

  return (
    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh' }}>
      <p style={{ color: '#5f6368' }}>Completing sign-in…</p>
    </div>
  )
}
