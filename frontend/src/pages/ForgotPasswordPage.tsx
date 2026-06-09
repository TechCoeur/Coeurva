import { useState } from 'react'
import { Link } from 'react-router-dom'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'

export function ForgotPasswordPage() {
  const [sent, setSent] = useState(false)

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
                <Link to="/login">Back to sign in</Link>
              </div>
            </div>
          ) : (
            <>
              <div className="auth-card-title">Reset your password</div>
              <div className="auth-card-sub">Enter the email address on your account and we'll send you a reset link.</div>

              <div className="form-group">
                <label className="form-label" htmlFor="email">Email address</label>
                <input id="email" className="form-input" type="email" placeholder="you@company.com" autoComplete="email" />
              </div>

              <button className="auth-submit" onClick={() => setSent(true)}>Send reset link</button>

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
