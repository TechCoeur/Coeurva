import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'
import { supabase } from '../lib/supabase'

export function ForgotPasswordPage() {
  const [params] = useSearchParams()
  const signInPath = params.get('portal') === 'admin' ? '/admin/login' : '/login'
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setError('')
    setLoading(true)
    try {
      const { error } = await supabase.auth.resetPasswordForEmail(email, {
        redirectTo: window.location.origin + '/reset-password',
      })
      if (error) throw error
    } catch (err: unknown) {
      // Only surface genuine network/service errors, not "email not found"
      const msg = err instanceof Error ? err.message : String(err)
      if (!msg.toLowerCase().includes('not found') && !msg.toLowerCase().includes('no user')) {
        setError(msg)
        setLoading(false)
        return
      }
    }
    // Always show success to avoid email enumeration
    setSent(true)
    setLoading(false)
  }

  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <AuthMobileHeader />
        <div className="auth-card">
          {sent ? (
            <div className="success-state">
              <div className="success-icon">
                <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="var(--success-fg)" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                  <polyline points="20 6 9 17 4 12"/>
                </svg>
              </div>
              <div className="success-title">Check your inbox</div>
              <div className="success-sub">
                We've sent a password reset link to your email.<br/>
                The link expires in 30 minutes.
              </div>
              <div className="auth-footer-link" style={{ marginTop: 24 }}>
                <Link to={signInPath}>Back to sign in</Link>
              </div>
            </div>
          ) : (
            <form onSubmit={handleSubmit}>
              <div className="auth-card-title">Reset your password</div>
              <div className="auth-card-sub">Enter the email address on your account and we'll send you a reset link.</div>

              {error && (
                <div className="auth-error" role="alert">{error}</div>
              )}

              <div className="form-group">
                <label className="form-label" htmlFor="email">Email address</label>
                <input
                  id="email"
                  className="form-input"
                  type="email"
                  placeholder="you@company.com"
                  autoComplete="email"
                  required
                  value={email}
                  onChange={e => setEmail(e.target.value)}
                />
              </div>

              <button className="auth-submit" type="submit" disabled={loading}>
                {loading ? 'Sending…' : 'Send reset link'}
              </button>

              <div className="auth-footer-link">
                <Link to={signInPath}>← Back to sign in</Link>
              </div>
            </form>
          )}
        </div>
      </div>
    </div>
  )
}
