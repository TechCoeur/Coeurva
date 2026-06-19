import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'

type Phase = 'loading' | 'confirm' | 'done' | 'error'

const PLAN_LABELS: Record<string, string> = {
  free: 'Free', starter: 'Starter', pro: 'Pro', business: 'Business', enterprise: 'Enterprise',
}

export function OnboardCancelPage() {
  const [params] = useSearchParams()
  const token    = params.get('token') ?? ''

  const [phase,        setPhase]        = useState<Phase>('loading')
  const [businessName, setBusinessName] = useState('')
  const [planTier,     setPlanTier]     = useState('free')
  const [errorMsg,     setErrorMsg]     = useState('')
  const [submitting,   setSubmitting]   = useState(false)

  useEffect(() => {
    if (!token) { setPhase('error'); setErrorMsg('No token provided.'); return }
    fetch(`${import.meta.env.VITE_API_URL}/api/onboard/validate?token=${token}`)
      .then(r => r.json().then(d => ({ ok: r.ok, d })))
      .then(({ ok, d }) => {
        if (!ok) { setPhase('error'); setErrorMsg(d.error ?? 'Invalid link.'); return }
        if (d.action !== 'cancel') { setPhase('error'); setErrorMsg('This link is not valid for cancellation.'); return }
        setBusinessName(d.businessName)
        setPlanTier(d.planTier ?? 'free')
        setPhase('confirm')
      })
      .catch(() => { setPhase('error'); setErrorMsg('Could not load your account details.') })
  }, [token])

  const handleCancel = async () => {
    setSubmitting(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/onboard/cancel?token=${token}`, { method: 'POST' })
      if (!res.ok) {
        const d = await res.json().catch(() => ({}))
        setPhase('error')
        setErrorMsg(d.error ?? 'Failed to cancel. Please contact support.')
        return
      }
      setPhase('done')
    } catch {
      setPhase('error')
      setErrorMsg('Network error. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="onboard-page">
      <div className="onboard-card">
        <div className="onboard-brand">Coeurva</div>

        {phase === 'loading' && (
          <div className="onboard-loading">
            <div className="onboard-spinner" />
            <p>Loading your account details…</p>
          </div>
        )}

        {phase === 'confirm' && (
          <>
            <div className="onboard-icon onboard-icon--warn">
              <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                <path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/>
                <line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>
              </svg>
            </div>
            <h1 className="onboard-heading">Cancel your registration?</h1>
            <p className="onboard-sub">
              You're about to cancel your Coeurva account registration for <strong>{businessName}</strong>.
              This will permanently delete all your account information and cannot be undone.
            </p>

            <div className="onboard-summary">
              <div className="onboard-summary-row"><span>Business</span><strong>{businessName}</strong></div>
              <div className="onboard-summary-row"><span>Plan</span><span className="onboard-plan-badge">{PLAN_LABELS[planTier] ?? planTier}</span></div>
            </div>

            <div className="onboard-actions">
              <a href="/" className="onboard-btn onboard-btn--ghost">Go Back</a>
              <button className="onboard-btn onboard-btn--danger" onClick={handleCancel} disabled={submitting}>
                {submitting ? 'Cancelling…' : 'Yes, Cancel My Registration'}
              </button>
            </div>
          </>
        )}

        {phase === 'done' && (
          <>
            <div className="onboard-icon onboard-icon--neutral">
              <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                <polyline points="20 6 9 17 4 12"/>
              </svg>
            </div>
            <h1 className="onboard-heading">Registration cancelled</h1>
            <p className="onboard-sub">
              Your registration for <strong>{businessName}</strong> has been cancelled and all associated data has been removed.
              If this was a mistake, please contact our support team at{' '}
              <a href="mailto:support@coeurva.com">support@coeurva.com</a>.
            </p>
          </>
        )}

        {phase === 'error' && (
          <>
            <div className="onboard-icon onboard-icon--error">
              <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                <circle cx="12" cy="12" r="10"/><line x1="15" y1="9" x2="9" y2="15"/><line x1="9" y1="9" x2="15" y2="15"/>
              </svg>
            </div>
            <h1 className="onboard-heading">Something went wrong</h1>
            <p className="onboard-sub">{errorMsg}</p>
            <p className="onboard-sub" style={{ marginTop: 8 }}>
              If you need help, please contact <a href="mailto:support@coeurva.com">support@coeurva.com</a>.
            </p>
          </>
        )}
      </div>
    </div>
  )
}
