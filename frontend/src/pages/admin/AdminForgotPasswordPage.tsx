import { useState } from 'react'
import { Link } from 'react-router-dom'
import { supabase } from '../../lib/supabase'
import techcoeurMark from '../../assets/TechCoeur.png'

export function AdminForgotPasswordPage() {
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setLoading(true)
    try {
      const { error: resetError } = await supabase.auth.resetPasswordForEmail(email, {
        redirectTo: window.location.origin + '/reset-password',
      })
      if (resetError) {
        // Only surface genuine service errors, not "email not found"
        const msg = resetError.message.toLowerCase()
        if (!msg.includes('not found') && !msg.includes('no user')) {
          setError(resetError.message)
          return
        }
      }
      // Always show success to avoid email enumeration
      setSent(true)
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="admin-login-wrap">
      <div className="admin-login-brand">
        <div className="admin-login-lockup">
          <div className="admin-login-lockup-brand">
            <img src={techcoeurMark} alt="TechCoeur" />
            <span><span style={{ color: '#7B1A1A' }}>Tech</span><span style={{ color: '#C0392B' }}>Coeur</span></span>
          </div>
          <span className="admin-login-lockup-x">×</span>
          <div className="admin-login-lockup-brand admin-login-lockup-brand--coeurva">
            <img src="/logo-mark.svg" alt="Coeurva" />
            <span>Coeurva</span>
          </div>
        </div>
        <p className="admin-login-brand-sub">Support Portal</p>
      </div>

      <div className="auth-card" style={{ maxWidth: 400 }}>
        {sent ? (
          <>
            <div className="auth-card-title">Check your inbox</div>
            <div className="auth-card-sub" style={{ marginTop: 12 }}>
              If an account exists for that email, we've sent a password reset link. It expires in 30 minutes.
            </div>
            <div className="auth-footer-link" style={{ marginTop: 24 }}>
              <Link to="/admin/login">Back to sign in</Link>
            </div>
          </>
        ) : (
          <>
            <div className="auth-card-title">Reset your password</div>
            <form onSubmit={handleSubmit} style={{ marginTop: '24px' }}>
              <div className="form-group">
                <label className="form-label" htmlFor="admin-reset-email">Email</label>
                <input
                  id="admin-reset-email"
                  type="email"
                  required
                  autoFocus
                  value={email}
                  onChange={e => setEmail(e.target.value)}
                  className="form-input"
                  placeholder="agent@techcoeur.com"
                />
              </div>

              {error && <div className="auth-error" role="alert">{error}</div>}

              <button type="submit" disabled={loading} className="admin-submit">
                {loading ? 'Sending…' : 'Send reset link'}
              </button>

              <div className="auth-footer-link">
                <Link to="/admin/login">← Back to sign in</Link>
              </div>
            </form>
          </>
        )}
      </div>

      <p className="admin-login-footer">TechCoeur internal use only</p>
    </div>
  )
}
