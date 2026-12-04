import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { downloadInvoicePdf } from '../../services/invoicePdf'
import { usePermissions } from '../../hooks/usePermissions'
import { RecordPaymentSlideOver } from '../../components/invoices/RecordPaymentSlideOver'
import { PAYABLE_STATUSES, copyPaymentLink, paymentLinkFor, sharePaymentLink } from '../../utils/paymentLink'

interface PaymentHistoryItem {
  id: string
  paidAt: string
  paymentType: 'online' | 'offline'
  method: string | null
  amount: number
  referenceNumber: string | null
  recordedByName: string | null
  runningBalance: number
}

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
  amountPaid?: number
  outstandingBalance?: number
}

export function InvoiceDetail() {
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const [downloading, setDownloading] = useState(false)
  const [copied, setCopied] = useState(false)
  const [recordOpen, setRecordOpen] = useState(false)
  const { can } = usePermissions()

  const { data: invoice, isLoading } = useQuery({
    queryKey: ['invoice', id],
    queryFn: async () => {
      const res = await apiClient.get<InvoiceDetailResponse>(`/invoices/${id}`)
      return res.data
    },
    enabled: !!id,
  })

  const { data: payments } = useQuery({
    queryKey: ['invoice-payments', id],
    queryFn: async () => {
      const res = await apiClient.get<PaymentHistoryItem[]>(`/invoices/${id}/payments`)
      return res.data
    },
    enabled: !!id,
  })

  const flashCopied = () => {
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const handleCopy = async () => {
    if (!invoice) return
    await copyPaymentLink(invoice.id)
    flashCopied()
  }

  const handleShare = async () => {
    if (!invoice) return
    if ((await sharePaymentLink(invoice.id, `Invoice ${invoice.invoiceNumber}`)) === 'copied') flashCopied()
  }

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

      {(PAYABLE_STATUSES as readonly string[]).includes(invoice.status) && (
        <div className="card" style={{ marginBottom: 16 }}>
          <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 4 }}>Payment link</div>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
            <code style={{ flex: 1, minWidth: 0, overflowWrap: 'anywhere' }}>{paymentLinkFor(invoice.id)}</code>
            <button type="button" className="btn btn-secondary btn-sm" onClick={handleCopy}>
              {copied ? 'Copied!' : 'Copy Link'}
            </button>
            <button type="button" className="btn btn-secondary btn-sm" onClick={handleShare}>Share</button>
            {can('record:payment') && (
              <button type="button" className="btn btn-primary btn-sm" onClick={() => setRecordOpen(true)}>
                Record payment
              </button>
            )}
          </div>
          {invoice.outstandingBalance != null && invoice.amountPaid != null && invoice.amountPaid > 0 && (
            <div style={{ marginTop: 8, fontSize: 13 }}>
              Outstanding balance: <strong>{invoice.currency} {invoice.outstandingBalance.toFixed(2)}</strong>
            </div>
          )}
        </div>
      )}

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

      <div className="card" style={{ padding: 0, overflow: 'hidden', marginTop: 16 }}>
        <div style={{ padding: '12px 16px', fontWeight: 600 }}>Payment history</div>
        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Date</th>
                <th>Method</th>
                <th className="col-right">Amount</th>
                <th>Reference</th>
                <th>Recorded by</th>
                <th className="col-right">Running balance</th>
              </tr>
            </thead>
            <tbody>
              {(payments ?? []).length === 0 && (
                <tr><td colSpan={6}>No payments recorded yet.</td></tr>
              )}
              {(payments ?? []).map((p) => (
                <tr key={p.id}>
                  <td>{new Date(p.paidAt).toLocaleDateString()}</td>
                  <td>{(p.method ?? p.paymentType).replace('_', ' ')} ({p.paymentType})</td>
                  <td className="col-right">{invoice.currency} {p.amount.toFixed(2)}</td>
                  <td>{p.referenceNumber ?? '—'}</td>
                  <td>{p.paymentType === 'online' ? 'PayMongo' : (p.recordedByName ?? '—')}</td>
                  <td className="col-right">{invoice.currency} {p.runningBalance.toFixed(2)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {recordOpen && (
        <RecordPaymentSlideOver
          invoiceId={invoice.id}
          invoiceNumber={invoice.invoiceNumber}
          currency={invoice.currency}
          outstandingBalance={invoice.outstandingBalance ?? invoice.amount}
          onClose={() => setRecordOpen(false)}
        />
      )}

      <div style={{ marginTop: 16 }}>
        <Link to="/invoices" className="btn btn-ghost btn-sm">← Back to invoices</Link>
      </div>
    </AppShell>
  )
}
