import { useCallback, useEffect, useState } from 'react'
import { Navigate, useNavigate } from 'react-router-dom'
import { supabase } from '../../lib/supabase'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import techcoeurMark from '../../assets/TechCoeur.png'

/**
 * Second step of Support Portal sign-in (TOTP authenticator app).
 *
 *   - Agent has a verified factor  → "verify" mode: ask for the 6-digit code.
 *   - Agent has no verified factor → "enroll" mode: show QR + secret, then confirm with a code.
 *
 * Verifying upgrades the session to aal2. The API rejects every /api/admin call until that
 * happens, so this page is the only way into the portal.
 */

type Mode = 'loading' | 'enroll' | 'verify'

interface Enrollment {
  factorId: string
  qrCode: string
  secret: string
}

export function AdminMfaPage() {
  const navigate = useNavigate()
  const { session, isAdmin, mfaVerified, loading: authLoading, signOut, refresh } = useAdminAuth()

  const [mode, setMode] = useState<Mode>('loading')
  const [factorId, setFactorId] = useState<string | null>(null)
  const [enrollment, setEnrollment] = useState<Enrollment | null>(null)
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const prepare = useCallback(async () => {
    setError(null)
    const { data: factors, error: listError } = await supabase.auth.mfa.listFactors()
    if (listError) {
      setError(listError.message)
      return
    }

    const verified = factors.totp[0] // listFactors().totp only contains verified factors
    if (verified) {
      setFactorId(verified.id)
      setMode('verify')
      return
    }

    // Abandoned, never-verified enrolments would block a fresh one with the same name.
    const { data: all } = await supabase.auth.getUser()
    const stale = all.user?.factors?.filter(f => f.factor_type === 'totp' && f.status !== 'verified') ?? []
    await Promise.all(stale.map(f => supabase.auth.mfa.unenroll({ factorId: f.id })))

    const { data, error: enrollError } = await supabase.auth.mfa.enroll({
      factorType: 'totp',
      friendlyName: 'Authenticator app',
      issuer: 'Coeurva Support Portal',
    })
    if (enrollError || !data) {
      setError(enrollError?.message ?? 'Could not start authenticator setup')
      return
    }
    setEnrollment({ factorId: data.id, qrCode: data.totp.qr_code, secret: data.totp.secret })
    setFactorId(data.id)
    setMode('enroll')
  }, [])

  useEffect(() => {
    if (authLoading || !session || !isAdmin || mfaVerified) return
    void prepare()
  }, [authLoading, session, isAdmin, mfaVerified, prepare])

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!factorId) return
    setError(null)
    setBusy(true)
    try {
      const { error: verifyError } = await supabase.auth.mfa.challengeAndVerify({
        factorId,
        code: code.trim(),
      })
      if (verifyError) {
        setError('That code is not valid. Check your authenticator app and try again.')
        setCode('')
        return
      }
      await refresh()
      navigate('/admin/dashboard', { replace: true })
    } finally {
      setBusy(false)
    }
  }

  const handleCancel = async () => {
    await signOut()
    navigate('/admin/login', { replace: true })
  }

  if (authLoading) {
    return (
      <div className="admin-loading">
        <div className="admin-spinner" />
      </div>
    )
  }
  if (!session || !isAdmin) return <Navigate to="/admin/login" replace />
  if (mfaVerified) return <Navigate to="/admin/dashboard" replace />

  return (
    <div className="admin-login-wrap">
      <div className="admin-login-brand">
        <div className="admin-login-lockup">
          <div className="admin-login-lockup-brand">
            <img src={techcoeurMark} alt="TechCoeur" />
            <span>TechCoeur</span>
          </div>
        </div>
        <p className="admin-login-brand-sub">Support Portal</p>
      </div>

      <div className="auth-card" style={{ maxWidth: 420 }}>
        <div className="auth-card-title">
          {mode === 'enroll' ? 'Set up two-step verification' : 'Two-step verification'}
        </div>
        <p className="auth-card-sub" style={{ marginBottom: 0 }}>
          {mode === 'enroll'
            ? 'Support Portal accounts must use an authenticator app (Google Authenticator, 1Password, Authy…).'
            : 'Enter the 6-digit code from your authenticator app.'}
        </p>

        {mode === 'loading' && !error && (
          <div style={{ marginTop: 24, display: 'flex', justifyContent: 'center' }}>
            <div className="admin-spinner" />
          </div>
        )}

        {mode === 'enroll' && enrollment && (
          <ol className="admin-mfa-steps">
            <li>
              Scan this QR code with your authenticator app.
              <img
                className="admin-mfa-qr"
                src={enrollment.qrCode}
                alt="QR code to add the Support Portal to your authenticator app"
                width={176}
                height={176}
              />
              <details className="admin-mfa-secret">
                <summary>Can’t scan? Enter the key manually</summary>
                <code>{enrollment.secret}</code>
              </details>
            </li>
            <li>Enter the 6-digit code the app shows to finish.</li>
          </ol>
        )}

        {(mode === 'verify' || mode === 'enroll') && (
          <form onSubmit={handleSubmit} style={{ marginTop: 20 }}>
            <div className="form-group">
              <label className="form-label" htmlFor="admin-mfa-code">Authentication code</label>
              <input
                id="admin-mfa-code"
                className="form-input admin-mfa-code"
                inputMode="numeric"
                autoComplete="one-time-code"
                pattern="[0-9]{6}"
                maxLength={6}
                required
                autoFocus
                value={code}
                onChange={e => setCode(e.target.value.replace(/\D/g, ''))}
                placeholder="123456"
              />
            </div>

            {error && <div className="auth-error" role="alert">{error}</div>}

            <button type="submit" disabled={busy || code.length !== 6} className="admin-submit">
              {busy ? 'Verifying…' : mode === 'enroll' ? 'Activate and sign in' : 'Verify'}
            </button>
          </form>
        )}

        {mode === 'loading' && error && (
          <>
            <div className="auth-error" role="alert" style={{ marginTop: 20 }}>{error}</div>
            <button type="button" className="admin-submit" onClick={() => void prepare()}>Try again</button>
          </>
        )}

        <div className="auth-footer-link">
          <button type="button" className="admin-link-button" onClick={handleCancel}>
            Cancel and sign out
          </button>
        </div>
      </div>

      <p className="admin-login-footer">TechCoeur internal use only</p>
    </div>
  )
}
