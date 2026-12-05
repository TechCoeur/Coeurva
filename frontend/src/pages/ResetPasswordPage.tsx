import { useState, useEffect } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { z } from 'zod'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'
import { supabase } from '../lib/supabase'

const schema = z.object({
  password: z
    .string()
    .min(8, 'Password must be at least 8 characters')
    .regex(/[0-9]/, 'Password must contain a number')
    .regex(/[^a-zA-Z0-9]/, 'Password must contain a special character'),
  confirm: z.string(),
}).refine(d => d.password === d.confirm, {
  message: 'Passwords do not match',
  path: ['confirm'],
})

export function ResetPasswordPage() {
  const navigate = useNavigate()
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [showPwd, setShowPwd] = useState(false)
  const [showConfirm, setShowConfirm] = useState(false)
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [serverError, setServerError] = useState('')
  const [expired, setExpired] = useState(false)
  const [loading, setLoading] = useState(false)
  const [hasSession, setHasSession] = useState(false)

  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      setHasSession(!!data.session)
    })
  }, [])

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()
    setErrors({})
    setServerError('')

    const result = schema.safeParse({ password, confirm })
    if (!result.success) {
      const fieldErrors: Record<string, string> = {}
      for (const issue of result.error.issues) {
        const key = issue.path[0] as string
        if (!fieldErrors[key]) fieldErrors[key] = issue.message
      }
      setErrors(fieldErrors)
      return
    }

    setLoading(true)
    const { error } = await supabase.auth.updateUser({ password })
    setLoading(false)

    if (error) {
      if (error.message.toLowerCase().includes('expired') || error.message.toLowerCase().includes('invalid')) {
        setExpired(true)
      } else {
        setServerError(error.message)
      }
      return
    }

    const { data: { session } } = await supabase.auth.getSession()
    const isAdmin = (() => {
      try {
        return JSON.parse(atob(session?.access_token.split('.')[1] ?? ''))?.app_metadata?.techcoeur_admin === true
      } catch {
        return false
      }
    })()
    await supabase.auth.signOut({ scope: 'others' })
    navigate(isAdmin ? '/admin/login' : '/login?message=password-updated', { replace: true })
  }

  if (expired) {
    return (
      <div className="auth-split">
        <AuthBrand />
        <div className="auth-form-panel">
          <AuthMobileHeader />
          <div className="auth-card">
            <div className="auth-card-title">Link expired</div>
            <div className="auth-card-sub" style={{ marginBottom: 24 }}>
              This reset link has expired or has already been used.
            </div>
            <Link to="/forgot-password" className="auth-submit" style={{ display: 'block', textAlign: 'center', textDecoration: 'none' }}>
              Request a new link
            </Link>
            <div className="auth-footer-link">
              <Link to="/login">← Back to sign in</Link>
            </div>
          </div>
        </div>
      </div>
    )
  }

  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <AuthMobileHeader />
        <div className="auth-card">
          <form onSubmit={handleSubmit}>
            <div className="auth-card-title">Set new password</div>
            <div className="auth-card-sub">Choose a strong password for your Coeurva account.</div>

            {!hasSession && (
              <div className="auth-error" role="alert">
                No active session — please use the link from your email.{' '}
                <Link to="/forgot-password">Request a new one</Link>
              </div>
            )}

            {serverError && (
              <div className="auth-error" role="alert">{serverError}</div>
            )}

            <div className="form-group">
              <label className="form-label" htmlFor="newpwd">New password</label>
              <div className="form-input-wrap">
                <input
                  id="newpwd"
                  className={`form-input${errors.password ? ' input-error' : ''}`}
                  type={showPwd ? 'text' : 'password'}
                  placeholder="At least 8 characters"
                  autoComplete="new-password"
                  value={password}
                  onChange={e => setPassword(e.target.value)}
                />
                <button type="button" className="form-input-icon" onClick={() => setShowPwd(p => !p)}>
                  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>
                  </svg>
                </button>
              </div>
              {errors.password && <div className="form-error">{errors.password}</div>}
            </div>

            <div className="form-group">
              <label className="form-label" htmlFor="confirmpwd">Confirm password</label>
              <div className="form-input-wrap">
                <input
                  id="confirmpwd"
                  className={`form-input${errors.confirm ? ' input-error' : ''}`}
                  type={showConfirm ? 'text' : 'password'}
                  placeholder="Repeat your password"
                  autoComplete="new-password"
                  value={confirm}
                  onChange={e => setConfirm(e.target.value)}
                />
                <button type="button" className="form-input-icon" onClick={() => setShowConfirm(p => !p)}>
                  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>
                  </svg>
                </button>
              </div>
              {errors.confirm && <div className="form-error">{errors.confirm}</div>}
            </div>

            <button className="auth-submit" type="submit" disabled={loading || !hasSession}>
              {loading ? 'Updating…' : 'Update password'}
            </button>

            <div className="auth-footer-link">
              <Link to="/login">← Back to sign in</Link>
            </div>
          </form>
        </div>
      </div>
    </div>
  )
}
