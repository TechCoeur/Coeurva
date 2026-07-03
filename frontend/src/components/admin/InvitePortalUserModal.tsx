import { useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface Props {
  onClose: () => void
  onSuccess: () => void
}

interface FormState {
  fullName: string
  email: string
  portalRole: 'admin' | 'support_agent'
}

export function InvitePortalUserModal({ onClose, onSuccess }: Props) {
  const { session } = useAdminAuth()
  const [form, setForm] = useState<FormState>({ fullName: '', email: '', portalRole: 'support_agent' })
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState(false)

  const set = (field: keyof FormState) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) =>
    setForm(prev => ({ ...prev, [field]: e.target.value }))

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${session?.access_token}` },
        body: JSON.stringify({
          fullName: form.fullName.trim(),
          email: form.email.trim(),
          portalRole: form.portalRole,
        }),
      })
      if (!res.ok) {
        const data = await res.json().catch(() => ({}))
        setError(data.error ?? 'Something went wrong. Please try again.')
        return
      }
      setDone(true)
      onSuccess()
    } catch {
      setError('Network error. Please check your connection and try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="admin-modal-overlay" onClick={onClose}>
      <div className="admin-modal" onClick={e => e.stopPropagation()} role="dialog" aria-modal="true" aria-labelledby="invite-agent-title">
        <div className="admin-modal-header">
          <h2 id="invite-agent-title" className="admin-modal-title">Invite Agent</h2>
          <button className="admin-modal-close" onClick={onClose} aria-label="Close">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>
            </svg>
          </button>
        </div>

        {done ? (
          <div className="admin-modal-success">
            <div className="admin-modal-success-icon">
              <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
                <polyline points="20 6 9 17 4 12"/>
              </svg>
            </div>
            <p className="admin-modal-success-title">Invite sent!</p>
            <p className="admin-modal-success-sub">
              An email invite has been sent to <strong>{form.email}</strong>.
            </p>
            <button className="admin-modal-btn admin-modal-btn--primary" onClick={onClose}>Done</button>
          </div>
        ) : (
          <form onSubmit={handleSubmit} noValidate>
            <p className="admin-modal-desc">
              Invite a TechCoeur staff member to this Support Portal. They'll receive an email to set their password.
            </p>

            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="ia-fullName">Full name <span>*</span></label>
              <input id="ia-fullName" className="admin-modal-input" type="text" value={form.fullName} onChange={set('fullName')} required autoFocus placeholder="e.g. Maria Santos" />
            </div>

            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="ia-email">Email address <span>*</span></label>
              <input id="ia-email" className="admin-modal-input" type="email" value={form.email} onChange={set('email')} required placeholder="e.g. maria@techcoeur.com" />
            </div>

            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="ia-role">Role <span>*</span></label>
              <select id="ia-role" className="admin-modal-input admin-modal-select" value={form.portalRole} onChange={set('portalRole')} required>
                <option value="support_agent">Support Agent</option>
                <option value="admin">Admin</option>
              </select>
            </div>

            {error && <p className="admin-modal-error" role="alert">{error}</p>}

            <div className="admin-modal-actions">
              <button type="button" className="admin-modal-btn admin-modal-btn--ghost" onClick={onClose} disabled={submitting}>Cancel</button>
              <button
                type="submit"
                className="admin-modal-btn admin-modal-btn--primary"
                disabled={submitting || !form.fullName.trim() || !form.email.trim()}
              >
                {submitting ? 'Sending…' : 'Send Invite'}
              </button>
            </div>
          </form>
        )}
      </div>
    </div>
  )
}
