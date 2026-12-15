import { useState } from 'react'
import { apiClient } from '../../services/apiClient'
import { idempotencyHeaders, useIdempotencyKey } from '../../hooks/useIdempotencyKey'

interface Props {
  invoiceId: string
  invoiceNumber: string
  onClose: () => void
  onCreated: () => void
}

const FREQUENCIES = [
  { value: 'weekly', label: 'Weekly' },
  { value: 'monthly', label: 'Monthly' },
  { value: 'quarterly', label: 'Quarterly' },
  { value: 'annually', label: 'Annually' },
]

export function SetRecurringModal({ invoiceId, invoiceNumber, onClose, onCreated }: Props) {
  const [frequency, setFrequency] = useState('monthly')
  const [startDate, setStartDate] = useState(() => new Date().toISOString().slice(0, 10))
  const [submitting, setSubmitting] = useState(false)
  const idempotency = useIdempotencyKey()
  const [error, setError] = useState<string | null>(null)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      const payload = { templateInvoiceId: invoiceId, frequency, nextRunDate: startDate }
      await apiClient.post('/api/recurring', payload, idempotencyHeaders(idempotency.keyFor(payload)))
      idempotency.reset()
      onCreated()
      onClose()
    } catch (err: unknown) {
      const data = (err as { response?: { data?: { error?: string } } })?.response?.data
      setError(data?.error ?? 'Failed to set up recurring invoice. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="modal-overlay" onClick={() => !submitting && onClose()}>
      <div className="modal" onClick={e => e.stopPropagation()} style={{ maxWidth: 440 }}>
        <div className="modal-header">
          <div className="modal-title">Set invoice {invoiceNumber} as recurring</div>
          <button className="modal-close" disabled={submitting} onClick={onClose}>×</button>
        </div>

        <form onSubmit={handleSubmit} style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <div className="form-group">
            <label className="form-label">Frequency</label>
            <select
              className="form-input"
              value={frequency}
              onChange={e => setFrequency(e.target.value)}
            >
              {FREQUENCIES.map(f => (
                <option key={f.value} value={f.value}>{f.label}</option>
              ))}
            </select>
          </div>

          <div className="form-group">
            <label className="form-label">Start date</label>
            <input
              type="date"
              className="form-input"
              value={startDate}
              onChange={e => setStartDate(e.target.value)}
              required
            />
          </div>

          {error && <div className="form-error">{error}</div>}

          <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
            <button type="button" className="btn btn-ghost btn-sm" disabled={submitting} onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary btn-sm" disabled={submitting}>
              {submitting ? 'Saving…' : 'Set as recurring'}
            </button>
          </div>
        </form>
      </div>
    </div>
  )
}
