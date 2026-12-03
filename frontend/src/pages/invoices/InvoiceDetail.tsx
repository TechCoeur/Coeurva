import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { downloadInvoicePdf } from '../../services/invoicePdf'

interface InvoiceDetailResponse {
  id: string
  invoiceNumber: string
  clientId: string
  clientName: string | null
  status: string
  currency: string
  subtotal: number
  taxRate: number
  taxAmount: number
  discountAmount: number
  amount: number
  issuedDate: string
  dueDate: string | null
  notes: string | null
  lines: { id: string; description: string; quantity: number; unitPrice: number; amount: number }[]
  createdAt: string
  updatedAt: string
  fxRateUsed?: number | null
  fxRateSource?: string | null
  fxRateLive?: number | null
  phpEquivalentTotal?: number | null
}

export function InvoiceDetail() {
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const [downloading, setDownloading] = useState(false)

  const { data: invoice, isLoading } = useQuery({
    queryKey: ['invoice', id],
    queryFn: async () => {
      const res = await apiClient.get<InvoiceDetailResponse>(`/invoices/${id}`)
      return res.data
    },
    enabled: !!id,
  })

  const handleDownload = async () => {
    if (!invoice) return
    setDownloading(true)
    try {
      await downloadInvoicePdf(invoice.id, invoice.invoiceNumber)
    } finally {
      setDownloading(false)
    }
  }

  if (isLoading || !invoice) {
    return (
      <AppShell title="Invoices" subtitle="Invoice detail">
        <div className="card">Loading…</div>
      </AppShell>
    )
  }

  return (
    <AppShell title="Invoices" subtitle={invoice.invoiceNumber}>
      <div className="page-header">
        <div>
          <div className="page-title">{invoice.invoiceNumber}</div>
          <div className="page-subtitle">{invoice.clientName ?? '—'}</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn btn-secondary btn-sm" onClick={() => navigate('/invoices')}>
            Back
          </button>
          <button type="button" className="btn btn-primary btn-sm" onClick={handleDownload} disabled={downloading}>
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4" /><polyline points="7 10 12 15 17 10" /><line x1="12" y1="15" x2="12" y2="3" />
            </svg>
            {downloading ? 'Downloading…' : 'Download PDF'}
          </button>
        </div>
      </div>

      <div className="card" style={{ marginBottom: 16 }}>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: 16 }}>
          <div>
            <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Status</div>
            <div>{invoice.status}</div>
          </div>
          <div>
            <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Issue date</div>
            <div>{new Date(invoice.issuedDate).toLocaleDateString()}</div>
          </div>
          <div>
            <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Due date</div>
            <div>{invoice.dueDate ? new Date(invoice.dueDate).toLocaleDateString() : '—'}</div>
          </div>
          <div>
            <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Total</div>
            <div className="amount-primary">{invoice.currency} {invoice.amount.toFixed(2)}</div>
            {invoice.currency !== 'PHP' && invoice.fxRateUsed != null && (
              <div style={{ fontSize: 11, color: 'var(--muted)', marginTop: 2 }}>
                {invoice.phpEquivalentTotal != null && `₱${(invoice.phpEquivalentTotal / 100).toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} · `}
                ₱{invoice.fxRateUsed.toFixed(2)}/{invoice.currency}{' '}
                {invoice.fxRateSource === 'manual'
                  ? '(Custom Rate)'
                  : `(Live Rate on ${new Date(invoice.issuedDate).toLocaleDateString()})`}
              </div>
            )}
          </div>
        </div>
      </div>

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Description</th>
                <th className="col-right">Qty</th>
                <th className="col-right">Unit Price</th>
                <th className="col-right">Amount</th>
              </tr>
            </thead>
            <tbody>
              {invoice.lines.map((line) => (
                <tr key={line.id}>
                  <td>{line.description}</td>
                  <td className="col-right">{line.quantity}</td>
                  <td className="col-right">{invoice.currency} {line.unitPrice.toFixed(2)}</td>
                  <td className="col-right">{invoice.currency} {line.amount.toFixed(2)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div style={{ marginTop: 16 }}>
        <Link to="/invoices" className="btn btn-ghost btn-sm">← Back to invoices</Link>
      </div>
    </AppShell>
  )
}
