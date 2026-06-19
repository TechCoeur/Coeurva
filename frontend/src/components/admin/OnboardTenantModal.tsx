import { useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface Props {
  onClose: () => void
  onSuccess: () => void
}

interface FormState {
  firstName: string
  lastName: string
  email: string
  phone: string
  businessName: string
}

export function OnboardTenantModal({ onClose, onSuccess }: Props) {
  const { session } = useAdminAuth()
  const [form, setForm] = useState<FormState>({
    firstName: '',
    lastName: '',
    email: '',
    phone: '',
    businessName: '',
  })
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState(false)

  const set = (field: keyof FormState) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm(prev => ({ ...prev, [field]: e.target.value }))

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)

    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/onboard`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${session?.access_token}`,
        },
        body: JSON.stringify({
          firstName:    form.firstName.trim(),
          lastName:     form.lastName.trim(),
          email:        form.email.trim(),
          phone:        form.phone.trim() || null,
          businessName: form.businessName.trim(),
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
      <div
        className="admin-modal"
        onClick={e => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
        aria-labelledby="onboard-modal-title"
      >
        <div className="admin-modal-header">
          <h2 id="onboard-modal-title" className="admin-modal-title">Onboard New Tenant</h2>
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
            <p className="admin-modal-success-title">Tenant onboarded!</p>
            <p className="admin-modal-success-sub">
              A welcome email with account setup instructions has been sent to <strong>{form.email}</strong>.
            </p>
            <button className="admin-modal-btn admin-modal-btn--primary" onClick={onClose}>
              Done
            </button>
          </div>
        ) : (
          <form onSubmit={handleSubmit} noValidate>
            <p className="admin-modal-desc">
              Register a new tenant on their behalf. They'll receive a welcome email with steps to set their password and complete onboarding.
            </p>

            <div className="admin-modal-row">
              <div className="admin-modal-field">
                <label className="admin-modal-label" htmlFor="onboard-firstName">First name <span aria-hidden="true">*</span></label>
                <input
                  id="onboard-firstName"
                  className="admin-modal-input"
                  type="text"
                  value={form.firstName}
                  onChange={set('firstName')}
                  required
                  autoFocus
                  placeholder="e.g. Maria"
                />
              </div>
              <div className="admin-modal-field">
                <label className="admin-modal-label" htmlFor="onboard-lastName">Last name <span aria-hidden="true">*</span></label>
                <input
                  id="onboard-lastName"
                  className="admin-modal-input"
                  type="text"
                  value={form.lastName}
                  onChange={set('lastName')}
                  required
                  placeholder="e.g. Santos"
                />
              </div>
            </div>

            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="onboard-email">Email address <span aria-hidden="true">*</span></label>
              <input
                id="onboard-email"
                className="admin-modal-input"
                type="email"
                value={form.email}
                onChange={set('email')}
                required
                placeholder="e.g. maria@business.com"
              />
            </div>

            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="onboard-phone">Contact number</label>
              <input
                id="onboard-phone"
                className="admin-modal-input"
                type="tel"
                value={form.phone}
                onChange={set('phone')}
                placeholder="e.g. +63 917 123 4567"
              />
            </div>

            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="onboard-businessName">Business name <span aria-hidden="true">*</span></label>
              <input
                id="onboard-businessName"
                className="admin-modal-input"
                type="text"
                value={form.businessName}
                onChange={set('businessName')}
                required
                placeholder="e.g. Santos Bakery"
              />
            </div>

            {error && (
              <p className="admin-modal-error" role="alert">{error}</p>
            )}

            <div className="admin-modal-actions">
              <button
                type="button"
                className="admin-modal-btn admin-modal-btn--ghost"
                onClick={onClose}
                disabled={submitting}
              >
                Cancel
              </button>
              <button
                type="submit"
                className="admin-modal-btn admin-modal-btn--primary"
                disabled={submitting || !form.firstName.trim() || !form.lastName.trim() || !form.email.trim() || !form.businessName.trim()}
              >
                {submitting ? 'Submitting…' : 'Submit'}
              </button>
            </div>
          </form>
        )}
      </div>
    </div>
  )
}
