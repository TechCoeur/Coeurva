import { useEffect, useState } from 'react'
import { useParams } from 'react-router-dom'
import axios from 'axios'
import { formatCurrency } from '../utils/currency'

const PAYMONGO_SUPPORTED_CURRENCIES = ['PHP']

interface PublicInvoice {
  id: string
  invoiceNumber: string
  status: string
  currency: string
  amount: number
  dueDate: string | null
  businessName: string | null
  businessEmail: string | null
  fxRateUsed: number | null
  fxRateSource: string | null
  phpEquivalentTotal: number | null
}

export function PayInvoicePage() {
  const { id } = useParams<{ id: string }>()
  const [invoice, setInvoice] = useState<PublicInvoice | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!id) return

    axios.patch(`${import.meta.env.VITE_API_URL}/invoices/${id}/viewed`).catch(() => {
      // Best-effort — a failed view ping shouldn't block the client from seeing the invoice.
    })

    axios
      .get<PublicInvoice>(`${import.meta.env.VITE_API_URL}/invoices/${id}/public`)
      .then(res => setInvoice(res.data))
      .catch(() => setError('This invoice could not be found.'))
  }, [id])

  if (error) {
    return (
      <div className="pay-invoice-page">
        <p>{error}</p>
      </div>
    )
  }

  if (!invoice) {
    return (
      <div className="pay-invoice-page">
        <p>Loading invoice…</p>
      </div>
    )
  }

  const canPayOnline = PAYMONGO_SUPPORTED_CURRENCIES.includes(invoice.currency)

  return (
    <div className="pay-invoice-page">
      <div className="card" style={{ maxWidth: 480, margin: '40px auto' }}>
        <div className="page-title">Invoice {invoice.invoiceNumber}</div>
        {invoice.businessName && <div className="page-subtitle">{invoice.businessName}</div>}

        <div style={{ marginTop: 24, textAlign: 'right' }}>
          <div style={{ fontSize: 12, color: 'var(--muted)' }}>Amount due</div>
          <div className="mono" style={{ fontSize: 24, fontWeight: 600 }}>
            {formatCurrency(Math.round(invoice.amount * 100), invoice.currency)}
          </div>

          {invoice.currency !== 'PHP' && invoice.fxRateUsed && (
            <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 4 }}>
              ≈ {formatCurrency(
                invoice.phpEquivalentTotal ?? Math.round(invoice.amount * invoice.fxRateUsed * 100),
                'PHP',
              )}{' '}
              (@ {invoice.fxRateUsed.toFixed(4)}/{invoice.currency} — {invoice.fxRateUsed && invoice.fxRateSource ? invoice.fxRateSource : 'manual'} rate)
            </div>
          )}
        </div>

        {invoice.dueDate && (
          <div style={{ marginTop: 12, fontSize: 13, color: 'var(--muted)' }}>
            Due {new Date(invoice.dueDate).toLocaleDateString()}
          </div>
        )}

        <div style={{ marginTop: 24 }}>
          {canPayOnline ? (
            <button type="button" className="btn btn-primary" style={{ width: '100%' }}>
              Pay now
            </button>
          ) : (
            <div className="card" style={{ borderColor: 'var(--border, #ddd)' }}>
              Please arrange payment manually.
              {invoice.businessEmail && (
                <>
                  {' '}Contact <a href={`mailto:${invoice.businessEmail}`}>{invoice.businessEmail}</a>.
                </>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  )
}
