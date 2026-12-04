import { useCallback, useEffect, useState } from 'react'
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import axios from 'axios'
import { formatCurrency } from '../../utils/currency'
import { createPaymentMethod } from '../../services/payMongoClient'

const PAYMONGO_SUPPORTED_CURRENCIES = ['PHP']
const FAILURE_MESSAGE = 'Payment was not completed. Please try again.'

type Method = 'gcash' | 'maya' | 'card' | 'bank_transfer'
const METHOD_LABELS: Record<Method, string> = {
  gcash: 'GCash',
  maya: 'Maya',
  card: 'Credit/Debit Card',
  bank_transfer: 'Bank Transfer',
}
const BANKS = [
  { code: 'bpi', label: 'BPI' },
  { code: 'ubp', label: 'UnionBank' },
]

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
}

const api = (path: string) => `${import.meta.env.VITE_API_URL}/api/pay/${path}`

export function PayInvoice() {
  const params = useParams<{ invoiceId?: string; id?: string }>()
  const invoiceId = params.invoiceId ?? params.id
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const returnedIntentId = searchParams.get('payment_intent_id')

  const [invoice, setInvoice] = useState<PaySummary | null>(null)
  const [notFound, setNotFound] = useState(false)
  const [method, setMethod] = useState<Method>('gcash')
  const [bank, setBank] = useState(BANKS[0].code)
  const [card, setCard] = useState({ number: '', expMonth: '', expYear: '', cvc: '' })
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

  // Returning from the GCash/Maya/bank redirect: confirm the outcome with the API.
  useEffect(() => {
    if (!invoiceId || !returnedIntentId) return
    let cancelled = false

    ;(async () => {
      try {
        const { data } = await axios.get<{ status: string }>(api(`${invoiceId}/intent/${returnedIntentId}`))
        if (cancelled) return
        if (data.status === 'succeeded') {
          navigate(`/pay/${invoiceId}/success`, { replace: true })
        } else if (data.status === 'awaiting_payment_method') {
          setError(FAILURE_MESSAGE)
        } else {
          // processing — the webhook marks the invoice paid within seconds; poll the summary briefly.
          for (let i = 0; i < 5 && !cancelled; i++) {
            await new Promise(r => setTimeout(r, 1000))
            const fresh = await load()
            if (fresh?.status === 'paid') return
          }
        }
      } catch {
        if (!cancelled) setError(FAILURE_MESSAGE)
      }
    })()

    return () => {
      cancelled = true
    }
  }, [invoiceId, returnedIntentId, navigate, load])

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

  const canPayOnline = PAYMONGO_SUPPORTED_CURRENCIES.includes(invoice.currency)
  const due = invoice.outstandingBalance > 0 ? invoice.outstandingBalance : invoice.amount
  const dueDisplay = formatCurrency(Math.round(due * 100), invoice.currency)

  const handlePay = async () => {
    if (!invoiceId) return
    setError(null)
    setPaying(true)
    try {
      const { data: intent } = await axios.post<{ clientKey: string; intentId: string }>(api(`${invoiceId}/intent`))

      const methodId =
        method === 'card'
          ? await createPaymentMethod('card', {
              number: card.number,
              expMonth: Number(card.expMonth),
              expYear: Number(card.expYear),
              cvc: card.cvc,
            })
          : method === 'bank_transfer'
            ? await createPaymentMethod('dob', { bankCode: bank })
            : await createPaymentMethod(method === 'maya' ? 'paymaya' : 'gcash')

      const { data: attached } = await axios.post<{ status: string; nextAction: string | null }>(api(`${invoiceId}/attach`), {
        intentId: intent.intentId,
        paymentMethodId: methodId,
        clientKey: intent.clientKey,
        returnUrl: `${window.location.origin}/pay/${invoiceId}?payment_intent_id=${intent.intentId}`,
      })

      if (attached.nextAction) {
        window.location.href = attached.nextAction
      } else if (attached.status === 'succeeded') {
        navigate(`/pay/${invoiceId}/success`)
      } else if (attached.status === 'processing') {
        await load()
      } else {
        setError(FAILURE_MESSAGE)
      }
    } catch {
      setError(FAILURE_MESSAGE)
    } finally {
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
              <div role="tablist" style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginBottom: 16 }}>
                {(Object.keys(METHOD_LABELS) as Method[]).map(m => (
                  <button
                    key={m}
                    type="button"
                    role="tab"
                    aria-selected={method === m}
                    className={`btn btn-sm ${method === m ? 'btn-primary' : 'btn-secondary'}`}
                    onClick={() => setMethod(m)}
                  >
                    {METHOD_LABELS[m]}
                  </button>
                ))}
              </div>

              {method === 'card' && (
                <div style={{ display: 'grid', gap: 8, marginBottom: 16 }}>
                  <input className="input" placeholder="Card number" inputMode="numeric" autoComplete="cc-number"
                    value={card.number} onChange={e => setCard({ ...card, number: e.target.value })} />
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: 8 }}>
                    <input className="input" placeholder="MM" autoComplete="cc-exp-month"
                      value={card.expMonth} onChange={e => setCard({ ...card, expMonth: e.target.value })} />
                    <input className="input" placeholder="YYYY" autoComplete="cc-exp-year"
                      value={card.expYear} onChange={e => setCard({ ...card, expYear: e.target.value })} />
                    <input className="input" placeholder="CVC" autoComplete="cc-csc"
                      value={card.cvc} onChange={e => setCard({ ...card, cvc: e.target.value })} />
                  </div>
                </div>
              )}

              {method === 'bank_transfer' && (
                <select className="input" style={{ marginBottom: 16 }} value={bank} onChange={e => setBank(e.target.value)} aria-label="Bank">
                  {BANKS.map(b => <option key={b.code} value={b.code}>{b.label}</option>)}
                </select>
              )}

              {error && <p role="alert" style={{ color: '#b42318', marginBottom: 12 }}>{error}</p>}

              <button type="button" className="btn btn-primary" style={{ width: '100%' }} onClick={handlePay} disabled={paying}>
                <span>{paying ? 'Processing…' : 'Pay now'}</span>{' '}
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
