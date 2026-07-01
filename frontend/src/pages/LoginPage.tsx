import { useState, useEffect } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'
import { GoogleSignInButton } from '../components/auth/GoogleSignInButton'
import { supabase } from '../lib/supabase'

const apiUrl = import.meta.env.VITE_API_URL as string

export function LoginPage() {
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const [checking, setChecking] = useState(true)
  const [showPwd, setShowPwd] = useState(false)
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [keepSignedIn, setKeepSignedIn] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const passwordUpdated = searchParams.get('message') === 'password-updated'
  const sessionExpired  = searchParams.get('reason') === 'inactivity'
  const authFailed      = searchParams.get('error') === 'auth_failed'
  const emailConflict   = searchParams.get('error') === 'email_conflict'

  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      if (data.session) navigate('/dashboard', { replace: true })
      else setChecking(false)
    })
  }, [navigate])

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      const { data, error: signInError } = await supabase.auth.signInWithPassword({ email, password })
      if (signInError || !data.session) {
        setError(signInError?.message ?? 'Invalid login credentials')
        setSubmitting(false)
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

        const { onboardingCompleted, tenantId, slug } = await res.json() as {
          isNew: boolean; tenantId: string; onboardingCompleted: boolean; slug: string
        }

        const existing = JSON.parse(localStorage.getItem('coeurva_tenant') ?? '{}')
        localStorage.setItem('coeurva_tenant', JSON.stringify({ ...existing, id: tenantId, slug }))

        navigate(onboardingCompleted ? '/dashboard' : '/onboarding', { replace: true })
      } catch {
        navigate('/onboarding', { replace: true })
      }
    } catch {
      setError('Sign in failed. Please try again.')
      setSubmitting(false)
    }
  }

  if (checking) return null

  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <AuthMobileHeader />
        <div className="auth-card">
          {emailConflict && (
            <div className="auth-warning-banner" role="alert">
              An account with this email already exists. Please sign in with your password below.
            </div>
          )}
          {authFailed && !emailConflict && (
            <div className="auth-warning-banner" role="alert">
              Google sign-in failed. Please try again or sign in with your email and password.
            </div>
          )}
          {sessionExpired && (
            <div className="auth-warning-banner" role="status">
              Your session expired due to inactivity. Please sign in again.
            </div>
          )}
          {passwordUpdated && (
            <div className="auth-success-banner" role="status">
              Password updated successfully — please sign in with your new password.
            </div>
          )}
          <div className="auth-card-title">Welcome back</div>
          <div className="auth-card-sub">Sign in to your Coeurva account</div>

          <GoogleSignInButton />

          <div className="auth-divider">or sign in with email</div>

          <form onSubmit={handleSubmit}>
            <div className="form-group">
              <label className="form-label" htmlFor="email">Email address</label>
              <input
                id="email"
                className="form-input"
                type="email"
                placeholder="you@company.com"
                autoComplete="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
              />
            </div>

            <div className="form-group">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 6 }}>
                <label className="form-label" htmlFor="password" style={{ marginBottom: 0 }}>Password</label>
                <Link to="/forgot-password" style={{ fontSize: 11, color: 'var(--navy)', textDecoration: 'none', fontWeight: 500 }}>Forgot password?</Link>
              </div>
              <div className="form-input-wrap">
                <input
                  id="password"
                  className="form-input"
                  type={showPwd ? 'text' : 'password'}
                  placeholder="Enter your password"
                  autoComplete="current-password"
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  required
                />
                <button type="button" className="form-input-icon" onClick={() => setShowPwd(p => !p)}>
                  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>
                  </svg>
                </button>
              </div>
            </div>

            <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--muted)', marginBottom: 4, cursor: 'pointer' }}>
              <input
                type="checkbox"
                style={{ accentColor: 'var(--navy)' }}
                checked={keepSignedIn}
                onChange={(e) => setKeepSignedIn(e.target.checked)}
              /> Keep me signed in
            </label>

            {error && <div className="auth-error">{error}</div>}

            <button type="submit" className="auth-submit" disabled={submitting}>
              {submitting ? 'Signing in…' : 'Sign in'}
            </button>
          </form>

          <div className="auth-footer-link">
            Don't have an account? <Link to="/register">Create one free</Link>
          </div>
        </div>
      </div>
    </div>
  )
}
