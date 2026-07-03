import { useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import { useToast } from '../../contexts/ToastContext'

interface Props {
  userId: string
  fullName: string
  email: string
  onClose: () => void
  onSuccess: () => void
}

export function SuspendPortalUserModal({ userId, fullName, email, onClose, onSuccess }: Props) {
  const { session } = useAdminAuth()
  const toast = useToast()
  const [reason, setReason] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users/${userId}/suspend`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${session?.access_token}` },
        body: JSON.stringify({ reason: reason.trim() }),
      })
      if (!res.ok) {
        const data = await res.json().catch(() => ({}))
        setError(data.error ?? 'Something went wrong. Please try again.')
        return
      }
      toast.success(`${fullName} has been suspended`)
      onSuccess()
      onClose()
      return
    } catch {
      setError('Network error. Please check your connection and try again.')
    }
    setSubmitting(false)
  }

  return (
    <div className="admin-modal-overlay" onClick={onClose}>
      <div className="admin-modal" onClick={e => e.stopPropagation()} role="dialog" aria-modal="true" aria-labelledby="suspend-agent-title">
        <div className="admin-modal-header">
          <h2 id="suspend-agent-title" className="admin-modal-title">Suspend Agent</h2>
          <button className="admin-modal-close" onClick={onClose} aria-label="Close">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>
            </svg>
          </button>
        </div>

        <form onSubmit={handleSubmit} noValidate>
          <p className="admin-modal-desc">
            {fullName} <span style={{ color: '#94a3b8' }}>({email})</span>
          </p>

          <div className="admin-modal-field">
            <label className="admin-modal-label" htmlFor="sa-reason">Reason <span>*</span></label>
            <textarea
              id="sa-reason"
              className="admin-modal-input"
              rows={3}
              value={reason}
              onChange={e => setReason(e.target.value)}
              required
              autoFocus
              placeholder="Why is this agent being suspended?"
            />
          </div>

          <p className="admin-modal-warning" role="alert">
            This will immediately invalidate {fullName}'s active sessions.
          </p>
          <p className="admin-modal-warning" role="alert">
            This action will be logged against your admin account.
          </p>

          {error && <p className="admin-modal-error" role="alert">{error}</p>}

          <div className="admin-modal-actions">
            <button type="button" className="admin-modal-btn admin-modal-btn--ghost" onClick={onClose} disabled={submitting}>Cancel</button>
            <button
              type="submit"
              className="admin-modal-btn admin-modal-btn--primary"
              disabled={submitting || !reason.trim()}
            >
              {submitting ? 'Suspending…' : 'Suspend'}
            </button>
          </div>
        </form>
      </div>
    </div>
  )
}
