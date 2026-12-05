import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { supabase } from '../../lib/supabase'
import techcoeurMark from '../../assets/TechCoeur.png'

function hasAdminClaim(accessToken: string): boolean {
  try {
    const payload = JSON.parse(atob(accessToken.split('.')[1]))
    return payload?.app_metadata?.techcoeur_admin === true
  } catch {
    return false
  }
}

export function AdminLoginPage() {
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setLoading(true)

    try {
      const { data, error: signInError } = await supabase.auth.signInWithPassword({ email, password })

      if (signInError || !data.session) {
        setError(signInError?.message ?? 'Sign in failed')
        return
      }

      if (!hasAdminClaim(data.session.access_token)) {
        await supabase.auth.signOut()
        setError('Access denied — not authorised for Support Portal')
        return
      }

      navigate('/admin/dashboard', { replace: true })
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
        <div className="auth-card-title">Sign in to Support Portal</div>

        <form onSubmit={handleSubmit} style={{ marginTop: '24px' }}>
          <div className="form-group">
            <label className="form-label" htmlFor="admin-email">Email</label>
            <input
              id="admin-email"
              type="email"
              required
              autoFocus
              value={email}
              onChange={e => setEmail(e.target.value)}
              className="form-input"
              placeholder="agent@techcoeur.com"
            />
          </div>

          <div className="form-group">
            <label className="form-label" htmlFor="admin-password">Password</label>
            <input
              id="admin-password"
              type="password"
              required
              value={password}
              onChange={e => setPassword(e.target.value)}
              className="form-input"
            />
          </div>

          {error && <div className="auth-error">{error}</div>}

          <button type="submit" disabled={loading} className="admin-submit">
            {loading ? 'Signing in…' : 'Sign in'}
          </button>

          <div className="auth-footer-link">
            <Link to="/forgot-password?portal=admin">Forgot password?</Link>
          </div>
        </form>
      </div>

      <p className="admin-login-footer">TechCoeur internal use only</p>
    </div>
  )
}
