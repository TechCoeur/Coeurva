import { useState } from 'react'
import { apiClient } from '../../services/apiClient'

interface Props {
  invoiceId: string
  invoiceNumber: string
  clientEmail: string
  /** True when the invoice was already sent: a deliberate resend bypasses the duplicate-email guard (CRVA-91). */
  resend?: boolean
  onClose: () => void
  onSent: () => void
}

export function SendInvoiceModal({ invoiceId, invoiceNumber, clientEmail, resend = false, onClose, onSent }: Props) {
  const [message, setMessage] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      await apiClient.post(`/invoices/${invoiceId}/send`, {
        message: message.trim() || null,
        resend,
      })
      onSent()
      onClose()
    } catch (err: unknown) {
      const data = (err as { response?: { data?: { error?: string } } })?.response?.data
      setError(data?.error ?? 'Failed to send invoice. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="modal-overlay" onClick={() => !submitting && onClose()}>
      <div className="modal" onClick={e => e.stopPropagation()} style={{ maxWidth: 440 }}>
        <div className="modal-header">
          <div className="modal-title">Send invoice {invoiceNumber}</div>
          <button className="modal-close" disabled={submitting} onClick={onClose}>×</button>
        </div>

        <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <div className="form-group">
            <label className="form-label">Recipient</label>
            <input type="email" className="form-input" value={clientEmail} disabled />
          </div>

          <div className="form-group">
            <label className="form-label">Message to client (optional)</label>
            <textarea
              className="form-input"
              rows={4}
              value={message}
              onChange={e => setMessage(e.target.value)}
              placeholder="Add a personal note to include in the email…"
            />
          </div>

          {error && <div className="form-error">{error}</div>}

          <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
            <button type="button" className="btn btn-ghost btn-sm" disabled={submitting} onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary btn-sm" disabled={submitting}>
              {submitting ? 'Sending…' : 'Send invoice'}
            </button>
          </div>
        </form>
      </div>
    </div>
  )
}
