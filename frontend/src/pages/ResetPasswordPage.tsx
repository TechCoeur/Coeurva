import { useState } from 'react'
import { Link } from 'react-router-dom'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'

export function ResetPasswordPage() {
  const [showPwd, setShowPwd] = useState(false)
  const [showConfirm, setShowConfirm] = useState(false)
  const [done, setDone] = useState(false)

  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <AuthMobileHeader />
        <div className="auth-card">
          {done ? (
            <div className="success-state">
              <div className="success-icon">
                <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="var(--success-fg)" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                  <polyline points="20 6 9 17 4 12"/>
                </svg>
              </div>
              <div className="success-title">Password updated</div>
              <div className="success-sub">Your password has been changed successfully. You can now sign in with your new password.</div>
              <div style={{ marginTop: 24 }}>
                <Link to="/login" className="btn btn-primary" style={{ display: 'inline-flex' }}>Sign in</Link>
              </div>
            </div>
          ) : (
            <>
              <div className="auth-card-title">Set new password</div>
              <div className="auth-card-sub">Choose a strong password for your Coeurva account.</div>

              <div className="form-group">
                <label className="form-label" htmlFor="newpwd">New password</label>
                <div className="form-input-wrap">
                  <input id="newpwd" className="form-input" type={showPwd ? 'text' : 'password'} placeholder="At least 8 characters" />
                  <button className="form-input-icon" onClick={() => setShowPwd(p => !p)}>
                    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                      <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>
                    </svg>
                  </button>
                </div>
              </div>

              <div className="form-group">
                <label className="form-label" htmlFor="confirmpwd">Confirm password</label>
                <div className="form-input-wrap">
                  <input id="confirmpwd" className="form-input" type={showConfirm ? 'text' : 'password'} placeholder="Repeat your password" />
                  <button className="form-input-icon" onClick={() => setShowConfirm(p => !p)}>
                    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                      <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>
                    </svg>
                  </button>
                </div>
              </div>

              <button className="auth-submit" onClick={() => setDone(true)}>Update password</button>

              <div className="auth-footer-link">
                <Link to="/login">← Back to sign in</Link>
              </div>
            </>
          )}
        </div>
      </div>
    </div>
  )
}
