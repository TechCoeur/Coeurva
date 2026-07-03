import { useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import { useToast } from '../../contexts/ToastContext'

interface Props {
  userId: string
  fullName: string
  onClose: () => void
  onSuccess: () => void
}

export function ReinstatePortalUserModal({ userId, fullName, onClose, onSuccess }: Props) {
  const { session } = useAdminAuth()
  const toast = useToast()
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const handleConfirm = async () => {
    setError(null)
    setSubmitting(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users/${userId}/reinstate`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${session?.access_token}` },
      })
      if (!res.ok) {
        const data = await res.json().catch(() => ({}))
        setError(data.error ?? 'Something went wrong. Please try again.')
        return
      }
      toast.success(`${fullName} has been reinstated`)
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
      <div className="admin-modal" onClick={e => e.stopPropagation()} role="dialog" aria-modal="true" aria-labelledby="reinstate-agent-title">
        <div className="admin-modal-header">
          <h2 id="reinstate-agent-title" className="admin-modal-title">Reinstate Agent</h2>
          <button className="admin-modal-close" onClick={onClose} aria-label="Close">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>
            </svg>
          </button>
        </div>

        <p className="admin-modal-desc">Reinstate access for {fullName}?</p>

        {error && <p className="admin-modal-error" role="alert">{error}</p>}

        <div className="admin-modal-actions">
          <button type="button" className="admin-modal-btn admin-modal-btn--ghost" onClick={onClose} disabled={submitting}>Cancel</button>
          <button
            type="button"
            className="admin-modal-btn admin-modal-btn--primary"
            onClick={handleConfirm}
            disabled={submitting}
          >
            {submitting ? 'Reinstating…' : 'Confirm'}
          </button>
        </div>
      </div>
    </div>
  )
}
