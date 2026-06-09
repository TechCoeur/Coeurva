import { useState } from 'react'
import { Link } from 'react-router-dom'
import { AuthBrand } from '../components/auth/AuthBrand'

function getStrength(val: string): { width: string; color: string; label: string } {
  if (!val) return { width: '0%', color: 'var(--border)', label: 'Enter a password' }
  let score = 0
  if (val.length >= 8) score++
  if (/[A-Z]/.test(val)) score++
  if (/[0-9]/.test(val)) score++
  if (/[^A-Za-z0-9]/.test(val)) score++
  const levels = [
    { width: '0%', color: 'var(--border)', label: 'Enter a password' },
    { width: '25%', color: 'var(--danger-fg)', label: 'Weak' },
    { width: '50%', color: 'var(--warning-fg)', label: 'Fair' },
    { width: '75%', color: 'var(--navy)', label: 'Good' },
    { width: '100%', color: 'var(--green)', label: 'Strong' },
  ]
  return levels[Math.max(1, score)]
}

export function RegisterPage() {
  const [showPwd, setShowPwd] = useState(false)
  const [pwd, setPwd] = useState('')
  const strength = getStrength(pwd)

  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <div className="auth-card">
          <div className="auth-card-title">Create your account</div>
          <div className="auth-card-sub">Start your free Coeurva account — no credit card required</div>

          <button className="google-btn">
            <svg width="18" height="18" viewBox="0 0 24 24">
              <path fill="#4285F4" d="M22.56 12.25c0-.78-.07-1.53-.2-2.25H12v4.26h5.92c-.26 1.37-1.04 2.53-2.21 3.31v2.77h3.57c2.08-1.92 3.28-4.74 3.28-8.09z"/>
              <path fill="#34A853" d="M12 23c2.97 0 5.46-.98 7.28-2.66l-3.57-2.77c-.98.66-2.23 1.06-3.71 1.06-2.86 0-5.29-1.93-6.16-4.53H2.18v2.84C3.99 20.53 7.7 23 12 23z"/>
              <path fill="#FBBC05" d="M5.84 14.09c-.22-.66-.35-1.36-.35-2.09s.13-1.43.35-2.09V7.07H2.18C1.43 8.55 1 10.22 1 12s.43 3.45 1.18 4.93l2.85-2.22.81-.62z"/>
              <path fill="#EA4335" d="M12 5.38c1.62 0 3.06.56 4.21 1.64l3.15-3.15C17.45 2.09 14.97 1 12 1 7.7 1 3.99 3.47 2.18 7.07l3.66 2.84c.87-2.6 3.3-4.53 6.16-4.53z"/>
            </svg>
            Continue with Google
          </button>

          <div className="auth-divider">or register with email</div>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginBottom: 14 }}>
            <div>
              <label className="form-label" htmlFor="fname">First name</label>
              <input id="fname" className="form-input" type="text" placeholder="Jeanne" />
            </div>
            <div>
              <label className="form-label" htmlFor="lname">Last name</label>
              <input id="lname" className="form-input" type="text" placeholder="T." />
            </div>
          </div>

          <div className="form-group">
            <label className="form-label" htmlFor="business">Business name</label>
            <input id="business" className="form-input" type="text" placeholder="TechCoeur" />
          </div>

          <div className="form-group">
            <label className="form-label" htmlFor="remail">Work email</label>
            <input id="remail" className="form-input" type="email" placeholder="you@company.com" />
          </div>

          <div className="form-group">
            <label className="form-label" htmlFor="rpwd">Password</label>
            <div className="form-input-wrap">
              <input
                id="rpwd"
                className="form-input"
                type={showPwd ? 'text' : 'password'}
                placeholder="At least 8 characters"
                value={pwd}
                onChange={e => setPwd(e.target.value)}
              />
              <button className="form-input-icon" onClick={() => setShowPwd(p => !p)}>
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                  <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>
                </svg>
              </button>
            </div>
            <div style={{ height: 3, borderRadius: 2, marginTop: 6, background: 'var(--border)', overflow: 'hidden' }}>
              <div style={{ height: '100%', borderRadius: 2, transition: 'width 0.3s, background 0.3s', width: strength.width, background: strength.color }} />
            </div>
            <div className="form-hint" style={{ color: strength.color }}>{strength.label}</div>
          </div>

          <label style={{ display: 'flex', alignItems: 'flex-start', gap: 8, fontSize: 12, color: 'var(--muted)', marginBottom: 4, cursor: 'pointer', lineHeight: 1.5 }}>
            <input type="checkbox" style={{ accentColor: 'var(--navy)', marginTop: 2 }} />
            I agree to Coeurva's <a href="#" style={{ color: 'var(--navy)' }}>Terms of Service</a> and <a href="#" style={{ color: 'var(--navy)' }}>Privacy Policy</a>
          </label>

          <button className="auth-submit">Create free account</button>

          <div className="auth-footer-link">
            Already have an account? <Link to="/login">Sign in</Link>
          </div>
        </div>
      </div>
    </div>
  )
}
