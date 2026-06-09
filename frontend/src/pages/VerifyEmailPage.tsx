import { Link } from 'react-router-dom'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'

export function VerifyEmailPage() {
  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <AuthMobileHeader />
        <div className="auth-card">
          {/* Envelope icon */}
          <div style={{ display: 'flex', justifyContent: 'center', marginBottom: 20 }}>
            <div style={{
              width: 56, height: 56, borderRadius: '50%',
              background: 'var(--info-bg)', display: 'flex',
              alignItems: 'center', justifyContent: 'center',
            }}>
              <svg width="26" height="26" viewBox="0 0 24 24" fill="none"
                stroke="var(--info-fg)" strokeWidth="1.8"
                strokeLinecap="round" strokeLinejoin="round">
                <rect x="2" y="4" width="20" height="16" rx="2"/>
                <path d="m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7"/>
              </svg>
            </div>
          </div>

          <div className="auth-card-title">Check your inbox</div>
          <div className="auth-card-sub" style={{ textAlign: 'center', marginBottom: 24 }}>
            We've sent a verification link to your email address.
            Click the link to activate your Coeurva account.
          </div>

          <div style={{
            background: 'var(--info-bg)', border: '1px solid var(--info-bd)',
            borderRadius: 8, padding: '12px 16px',
            fontSize: 12, color: 'var(--info-fg)', marginBottom: 24, lineHeight: 1.6,
          }}>
            Didn't receive it? Check your spam folder, or{' '}
            <Link to="/register" style={{ color: 'var(--navy)', fontWeight: 600, textDecoration: 'none' }}>
              try registering again
            </Link>{' '}
            with a different email address.
          </div>

          <div className="auth-footer-link">
            Already verified? <Link to="/login">Sign in</Link>
          </div>
        </div>
      </div>
    </div>
  )
}
