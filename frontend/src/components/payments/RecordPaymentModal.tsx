import { useEffect, useMemo, useState } from 'react'
import { apiClient } from '../../services/apiClient'
import { PAYABLE_STATUSES } from '../../utils/paymentLink'
import { RecordPaymentSlideOver } from '../invoices/RecordPaymentSlideOver'

interface InvoiceRow {
  id: string
  invoiceNumber: string
  status: string
  currency: string
  amount: number
  outstandingBalance: number
}

interface Props {
  onClose: () => void
  onRecorded: () => void
}

/**
 * "Record payment" from the Payments page: pick a payable invoice (searchable), then reuse the same
 * validated form (and idempotency handling) the invoice detail page uses.
 */
export function RecordPaymentModal({ onClose, onRecorded }: Props) {
  const [invoices, setInvoices] = useState<InvoiceRow[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<InvoiceRow | null>(null)

  useEffect(() => {
    let cancelled = false
    apiClient
      .get<InvoiceRow[]>('/invoices')
      .then(res => { if (!cancelled) setInvoices(res.data) })
      .catch(() => { if (!cancelled) setError('Could not load invoices. Please try again.') })
    return () => { cancelled = true }
  }, [])

  const payable = useMemo(() => {
    const term = search.trim().toLowerCase()
    return (invoices ?? [])
      .filter(i => (PAYABLE_STATUSES as readonly string[]).includes(i.status) && i.outstandingBalance > 0)
      .filter(i => !term || i.invoiceNumber.toLowerCase().includes(term))
  }, [invoices, search])

  if (selected) {
    return (
      <RecordPaymentSlideOver
        invoiceId={selected.id}
        invoiceNumber={selected.invoiceNumber}
        currency={selected.currency}
        outstandingBalance={selected.outstandingBalance}
        onClose={onClose}
        onRecorded={onRecorded}
      />
    )
  }

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label="Choose an invoice to record a payment"
      style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.35)', display: 'flex', justifyContent: 'flex-end', zIndex: 50 }}
      onClick={onClose}
    >
      <div className="card" style={{ width: 400, maxWidth: '100%', height: '100%', borderRadius: 0, overflowY: 'auto' }} onClick={e => e.stopPropagation()}>
        <div className="page-title">Record payment</div>
        <div className="page-subtitle">Choose the invoice this payment is for</div>

        <input
          className="input"
          style={{ marginTop: 16 }}
          placeholder="Search by invoice number"
          aria-label="Search invoices"
          value={search}
          onChange={e => setSearch(e.target.value)}
        />

        {error && <div role="alert" className="form-error" style={{ marginTop: 12 }}>{error}</div>}
        {!error && invoices === null && <div style={{ marginTop: 16, color: 'var(--muted)' }}>Loading invoices…</div>}
        {invoices !== null && payable.length === 0 && (
          <div style={{ marginTop: 16, color: 'var(--muted)', fontSize: 13 }}>No unpaid invoices match.</div>
        )}

        <ul style={{ listStyle: 'none', padding: 0, margin: '12px 0 0', display: 'grid', gap: 6 }}>
          {payable.map(i => (
            <li key={i.id}>
              <button
                className="btn btn-ghost btn-sm"
                style={{ width: '100%', justifyContent: 'space-between' }}
                onClick={() => setSelected(i)}
              >
                <span>{i.invoiceNumber}</span>
                <span style={{ color: 'var(--muted)' }}>{i.currency} {i.outstandingBalance.toFixed(2)} due</span>
              </button>
            </li>
          ))}
        </ul>

        <div style={{ marginTop: 20, textAlign: 'right' }}>
          <button className="btn btn-secondary btn-sm" onClick={onClose}>Cancel</button>
        </div>
      </div>
    </div>
  )
}
