import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'

type Phase = 'loading' | 'form' | 'done' | 'error'

const PLAN_LABELS: Record<string, string> = {
  free: 'Free', starter: 'Starter', pro: 'Pro', business: 'Business', enterprise: 'Enterprise',
}

export function OnboardWrongInfoPage() {
  const [params] = useSearchParams()
  const token    = params.get('token') ?? ''

  const [phase,        setPhase]        = useState<Phase>('loading')
  const [businessName, setBusinessName] = useState('')
  const [email,        setEmail]        = useState('')
  const [phone,        setPhone]        = useState<string | null>(null)
  const [planTier,     setPlanTier]     = useState('free')
  const [requestedEmail, setRequestedEmail] = useState('')
  const [message,      setMessage]      = useState('')
  const [errorMsg,     setErrorMsg]     = useState('')
  const [submitting,   setSubmitting]   = useState(false)

  useEffect(() => {
    if (!token) { setPhase('error'); setErrorMsg('No token provided.'); return }
    fetch(`${import.meta.env.VITE_API_URL}/api/onboard/validate?token=${token}`)
      .then(r => r.json().then(d => ({ ok: r.ok, d })))
      .then(({ ok, d }) => {
        if (!ok) { setPhase('error'); setErrorMsg(d.error ?? 'Invalid link.'); return }
        if (d.action !== 'wrong_info') { setPhase('error'); setErrorMsg('This link is not valid for reporting wrong information.'); return }
        setBusinessName(d.businessName)
        setEmail(d.email)
        setPhone(d.phone ?? null)
        setPlanTier(d.planTier ?? 'free')
        setPhase('form')
      })
      .catch(() => { setPhase('error'); setErrorMsg('Could not load your account details.') })
  }, [token])

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setSubmitting(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/onboard/wrong-info`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          token,
          message: message.trim() || null,
          requestedEmail: requestedEmail.trim() || null,
        }),
      })
      if (!res.ok) {
        const d = await res.json().catch(() => ({}))
        setErrorMsg(d.error ?? 'Failed to submit. Please try again.')
        return
      }
      setPhase('done')
    } catch {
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

        {phase === 'form' && (
          <form onSubmit={handleSubmit} noValidate>
            <div className="onboard-icon onboard-icon--info">
              <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                <circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>
              </svg>
            </div>
            <h1 className="onboard-heading">Wrong information entered?</h1>
            <p className="onboard-sub">
              We'll notify the support engineer who registered your account. They'll review the details and send you an updated welcome email.
            </p>

            <div className="onboard-summary">
              <div className="onboard-summary-row"><span>Business</span><strong>{businessName}</strong></div>
              <div className="onboard-summary-row"><span>Email</span><span>{email}</span></div>
              {phone && <div className="onboard-summary-row"><span>Phone</span><span>{phone}</span></div>}
              <div className="onboard-summary-row"><span>Plan</span><span className="onboard-plan-badge">{PLAN_LABELS[planTier] ?? planTier}</span></div>
            </div>

            <div className="onboard-field">
              <label className="onboard-label" htmlFor="wi-email">
                Preferred email address <span style={{ color: '#9ca3af', fontWeight: 400 }}>(optional)</span>
              </label>
              <input
                id="wi-email"
                type="email"
                className="onboard-input"
                value={requestedEmail}
                onChange={e => setRequestedEmail(e.target.value)}
                placeholder={email}
              />
              <p style={{ margin: '4px 0 0', fontSize: 12, color: '#6B7280' }}>
                Leave blank to keep your current email. Fill this in if you'd like to use a different email to log in to Coeurva.
              </p>
            </div>

            <div className="onboard-field">
              <label className="onboard-label" htmlFor="wi-message">
                What's incorrect? <span style={{ color: '#9ca3af', fontWeight: 400 }}>(optional)</span>
              </label>
              <textarea
                id="wi-message"
                className="onboard-textarea"
                value={message}
                onChange={e => setMessage(e.target.value)}
                placeholder="e.g. My business name is spelled incorrectly, or the wrong plan was assigned…"
                rows={4}
              />
            </div>

            {errorMsg && <p className="onboard-error" role="alert">{errorMsg}</p>}

            <div className="onboard-actions">
              <a href="/" className="onboard-btn onboard-btn--ghost">Go Back</a>
              <button type="submit" className="onboard-btn onboard-btn--primary" disabled={submitting}>
                {submitting ? 'Submitting…' : 'Submit Report'}
              </button>
            </div>
          </form>
        )}

        {phase === 'done' && (
          <>
            <div className="onboard-icon onboard-icon--success">
              <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                <polyline points="20 6 9 17 4 12"/>
              </svg>
            </div>
            <h1 className="onboard-heading">Report submitted!</h1>
            <p className="onboard-sub">
              Our support team has been notified and will review your account details. Once updated, you'll receive a new welcome email with the corrected information and next steps.
            </p>
            <p className="onboard-sub" style={{ marginTop: 8 }}>
              Questions? Reach us at <a href="mailto:support@coeurva.com">support@coeurva.com</a>.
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
              Please contact <a href="mailto:support@coeurva.com">support@coeurva.com</a>.
            </p>
          </>
        )}
      </div>
    </div>
  )
}
