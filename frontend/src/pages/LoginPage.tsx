import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { GoogleSignInButton } from '../components/auth/GoogleSignInButton'
import { supabase } from '../lib/supabase'

export function LoginPage() {
  const navigate = useNavigate()
  const [checking, setChecking] = useState(true)

  // Redirect already-authenticated users away from the login page
  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      if (data.session) navigate('/dashboard', { replace: true })
      else setChecking(false)
    })
  }, [navigate])

  if (checking) return null

  return (
    <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', minHeight: '100vh', gap: '24px' }}>
      <h1 style={{ fontSize: '28px', fontWeight: 700, margin: 0 }}>Welcome to Coeurva</h1>
      <p style={{ color: '#5f6368', margin: 0 }}>Sign in to manage your business finances</p>
      <GoogleSignInButton />
    </div>
  )
}
