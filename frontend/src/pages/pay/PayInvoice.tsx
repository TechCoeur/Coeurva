import { useCallback, useEffect, useState } from 'react'
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import axios from 'axios'
import { formatCurrency } from '../../utils/currency'

const FAILURE_MESSAGE = 'Payment was not completed. Please try again.'

interface PaySummary {
  id: string
  invoiceNumber: string
  status: string
  currency: string
  amount: number
  outstandingBalance: number
  dueDate: string | null
  businessName: string | null
  logoUrl: string | null
  clientName: string | null
  businessEmail: string | null
  fxRateUsed: number | null
  fxRateSource: string | null
  phpEquivalentTotal: number | null
  daysPastDue: number | null
  gateways: { key: string; displayName: string }[]
}

const api = (path: string) => `${import.meta.env.VITE_API_URL}/api/pay/${path}`

export function PayInvoice() {
  const params = useParams<{ invoiceId?: string; id?: string }>()
  const invoiceId = params.invoiceId ?? params.id
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()

  const [invoice, setInvoice] = useState<PaySummary | null>(null)
  const [notFound, setNotFound] = useState(false)
  const [gateway, setGateway] = useState<string | null>(null)
  const [paying, setPaying] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(async () => {
    if (!invoiceId) return null
    const res = await axios.get<PaySummary>(api(invoiceId))
    setInvoice(res.data)
    return res.data
  }, [invoiceId])

  useEffect(() => {
    if (!invoiceId) return
    axios.patch(`${import.meta.env.VITE_API_URL}/invoices/${invoiceId}/viewed`).catch(() => {
      // Best-effort — a failed view ping shouldn't block the client from seeing the invoice.
    })
    load().catch(() => setNotFound(true))
  }, [invoiceId, load])

  // Returning from the gateway's hosted checkout: ask the API to confirm with the gateway
  // (it flips the invoice to Paid itself — no waiting on, or trusting, a webhook).
  useEffect(() => {
    const returned =
      searchParams.get('payment') === 'returned' || searchParams.get('status') !== null || searchParams.get('reference') !== null
    if (!invoiceId) return

    if (searchParams.get('payment') === 'cancelled') {
      setError(FAILURE_MESSAGE)
      return
    }
    if (!returned) return
    let cancelled = false

    ;(async () => {
      try {
        for (let i = 0; i < 5 && !cancelled; i++) {
          const { data } = await axios.get<{ status: string }>(api(`${invoiceId}/status`))
          if (cancelled) return
          if (data.status === 'paid') {
            navigate(`/pay/${invoiceId}/success`, { replace: true })
            return
          }
          await new Promise(r => setTimeout(r, 1000))
        }
        if (!cancelled) setError(FAILURE_MESSAGE)
      } catch {
        if (!cancelled) setError(FAILURE_MESSAGE)
      }
    })()

    return () => {
      cancelled = true
    }
  }, [invoiceId, searchParams, navigate])

  if (notFound) return <Navigate to="/404" replace />

  if (!invoice) {
    return (
      <div className="pay-invoice-page">
        <p>Loading invoice…</p>
      </div>
    )
  }

  const header = (
    <>
      {invoice.logoUrl && (
        <img src={invoice.logoUrl} alt={invoice.businessName ?? 'Business logo'} style={{ maxHeight: 48, marginBottom: 12 }} />
      )}
      <div className="page-title">Invoice {invoice.invoiceNumber}</div>
      {invoice.businessName && <div className="page-subtitle">{invoice.businessName}</div>}
      {invoice.clientName && <div style={{ fontSize: 13, color: 'var(--muted)' }}>Billed to {invoice.clientName}</div>}
    </>
  )

  if (invoice.status === 'paid') {
    return (
      <div className="pay-invoice-page">
        <div className="card" style={{ maxWidth: 480, margin: '40px auto' }}>
          {header}
          <p style={{ marginTop: 24 }}>This invoice has already been paid. Thank you!</p>
          <div className="mono" style={{ marginTop: 8 }}>{formatCurrency(Math.round(invoice.amount * 100), invoice.currency)}</div>
        </div>
      </div>
    )
  }

  if (invoice.status === 'cancelled') {
    return (
      <div className="pay-invoice-page">
        <div className="card" style={{ maxWidth: 480, margin: '40px auto' }}>
          {header}
          <p style={{ marginTop: 24 }}>This invoice is no longer active.</p>
        </div>
      </div>
    )
  }

  const gateways = invoice.gateways ?? []
  const canPayOnline = gateways.length > 0
  const selectedGateway = gateway ?? gateways[0]?.key
  const due = invoice.outstandingBalance > 0 ? invoice.outstandingBalance : invoice.amount
  const dueDisplay = formatCurrency(Math.round(due * 100), invoice.currency)

  const handlePay = async () => {
    if (!invoiceId) return
    setError(null)
    setPaying(true)
    try {
      const { data } = await axios.post<{ checkoutUrl: string }>(api(`${invoiceId}/checkout`), { provider: selectedGateway })
      window.location.href = data.checkoutUrl
    } catch {
      setError(FAILURE_MESSAGE)
      setPaying(false)
    }
  }

  return (
    <div className="pay-invoice-page">
      <div className="card" style={{ maxWidth: 480, margin: '40px auto' }}>
        {header}

        {invoice.status === 'overdue' && invoice.daysPastDue != null && (
          <div role="alert" style={{ marginTop: 16, padding: 8, background: '#fde8e8', color: '#b42318', borderRadius: 6, fontWeight: 600 }}>
            OVERDUE — {invoice.daysPastDue} {invoice.daysPastDue === 1 ? 'day' : 'days'} past due
          </div>
        )}

        <div style={{ marginTop: 24, textAlign: 'right' }}>
          <div style={{ fontSize: 12, color: 'var(--muted)' }}>Amount due</div>
          <div className="mono" style={{ fontSize: 24, fontWeight: 600 }}>{dueDisplay}</div>

          {invoice.currency !== 'PHP' && invoice.fxRateUsed && (
            <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 4 }}>
              ≈ {formatCurrency(
                invoice.phpEquivalentTotal ?? Math.round(invoice.amount * invoice.fxRateUsed * 100),
                'PHP',
              )}{' '}
              (@ {invoice.fxRateUsed.toFixed(4)}/{invoice.currency} — {invoice.fxRateSource ? invoice.fxRateSource : 'manual'} rate)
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
            <>
              {gateways.length > 1 && (
                <div role="tablist" style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginBottom: 16 }}>
                  {gateways.map(g => (
                    <button
                      key={g.key}
                      type="button"
                      role="tab"
                      aria-selected={selectedGateway === g.key}
                      className={`btn btn-sm ${selectedGateway === g.key ? 'btn-primary' : 'btn-secondary'}`}
                      onClick={() => setGateway(g.key)}
                    >
                      {g.displayName}
                    </button>
                  ))}
                </div>
              )}

              <p style={{ fontSize: 12, color: 'var(--muted)', marginBottom: 12 }}>
                You'll choose GCash, Maya, card, bank transfer or another available method on the secure checkout page.
              </p>

              {error && <p role="alert" style={{ color: '#b42318', marginBottom: 12 }}>{error}</p>}

              <button type="button" className="btn btn-primary" style={{ width: '100%' }} onClick={handlePay} disabled={paying}>
                <span>{paying ? 'Redirecting…' : 'Pay now'}</span>{' '}
                <span className="mono">{dueDisplay}</span>
              </button>
            </>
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
