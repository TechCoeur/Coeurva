import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AppShell } from '../components/layout/AppShell'
import { PeriodPicker } from '../components/reports/PeriodPicker'
import { RecordPaymentModal } from '../components/payments/RecordPaymentModal'
import { apiClient } from '../services/apiClient'
import { usePermissions } from '../hooks/usePermissions'
import { useToast } from '../contexts/ToastContext'
import { formatCurrency } from '../utils/currency'
import { downloadBlob } from '../utils/download'
import { periodFromParams, periodLabel, periodToParams, previousPeriod, type Period } from '../utils/reportPeriod'

// ── API types (amounts are decimal pesos / invoice-currency units) ───────────

interface PaymentRow {
  id: string
  paidAt: string
  amount: number
  currency: string
  phpAmount: number
  method: string | null
  methodLabel: string
  paymentType: 'online' | 'offline'
  referenceNumber: string | null
  invoiceId: string | null
  invoiceNumber: string | null
  clientName: string | null
  recordedByName: string | null
}
interface PaymentPage { items: PaymentRow[]; total: number; page: number; pageSize: number }
interface Summary {
  total: number
  previousTotal: number
  deltaPct: number | null
  count: number
  byMethod: { method: string; amount: number; count: number; sharePct: number }[]
  byCurrency: { currency: string; foreignAmount: number; phpAmount: number; rate: number; rateDate: string | null }[]
  fxReceivedPhp: number
  awaitingPayment: number
}

const METHOD_FILTERS = ['Cash', 'Cheque', 'Bank transfer', 'GCash', 'Maya', 'Card', 'Other']
const PAGE_SIZE = 25

/** Backend amounts are decimal units; the currency helpers work in centavos. */
const money = (units: number, currency: string) => formatCurrency(Math.round(units * 100), currency)

type SortKey = 'paidAt' | 'amount' | 'invoice' | 'client'

export function PaymentsPage() {
  const { can } = usePermissions()
  const toast = useToast()
  const [params, setParams] = useSearchParams()

  const period = useMemo(() => periodFromParams(params), [params])
  const method = params.get('method') ?? ''
  const type = params.get('type') ?? ''
  const q = params.get('q') ?? ''
  const page = Math.max(1, Number(params.get('page') ?? 1) || 1)
  const sort = (params.get('sort') as SortKey | null) ?? 'paidAt'
  const dir = params.get('dir') === 'asc' ? 'asc' : 'desc'

  const [search, setSearch] = useState(q)
  const [summary, setSummary] = useState<Summary | null>(null)
  const [list, setList] = useState<PaymentPage | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [retryKey, setRetryKey] = useState(0)
  const [recordOpen, setRecordOpen] = useState(false)
  const [voiding, setVoiding] = useState<PaymentRow | null>(null)
  const [busy, setBusy] = useState(false)

  const label = periodLabel(period)

  const update = useCallback((changes: Record<string, string | null>, resetPage = true) => {
    setParams(prev => {
      const next = new URLSearchParams(prev)
      for (const [k, v] of Object.entries(changes)) {
        if (v === null || v === '') next.delete(k)
        else next.set(k, v)
      }
      if (resetPage) next.delete('page')
      return next
    })
  }, [setParams])

  const onPeriod = (p: Period) => {
    const next = periodToParams(p)
    setParams(prev => {
      const out = new URLSearchParams(prev)
      out.delete('preset'); out.delete('page')
      for (const [k, v] of Object.entries(next)) out.set(k, v)
      return out
    })
  }

  // debounce the free-text search into the URL
  useEffect(() => {
    if (search === q) return
    const t = setTimeout(() => update({ q: search }), 300)
    return () => clearTimeout(t)
  }, [search, q, update])

  const filters = useMemo(() => ({
    from: period.from.toISOString(),
    to: period.to.toISOString(),
    ...(method ? { method } : {}),
    ...(type ? { type } : {}),
    ...(q ? { search: q } : {}),
  }), [period, method, type, q])

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)
    setList(null)
    const prev = previousPeriod(period)
    Promise.all([
      apiClient.get<Summary>('/payments/summary', {
        params: {
          from: filters.from, to: filters.to,
          ...(prev ? { compareFrom: prev.from.toISOString(), compareTo: prev.to.toISOString() } : {}),
        },
      }),
      apiClient.get<PaymentPage>('/payments', { params: { ...filters, page, pageSize: PAGE_SIZE, sort, dir } }),
    ])
      .then(([s, l]) => { if (!cancelled) { setSummary(s.data); setList(l.data) } })
      .catch(() => { if (!cancelled) setError('Failed to load payments. Please try again.') })
      .finally(() => { if (!cancelled) setLoading(false) })
    return () => { cancelled = true }
  }, [filters, period, page, sort, dir, retryKey])

  const refetch = () => setRetryKey(k => k + 1)

  const toggleSort = (key: SortKey) =>
    update({ sort: key, dir: sort === key && dir === 'desc' ? 'asc' : 'desc' }, false)

  async function handleExport() {
    try {
      const res = await apiClient.get('/payments/export', { params: filters, responseType: 'blob' })
      downloadBlob(res.data as Blob, `payments-${filters.from.slice(0, 10)}.csv`)
    } catch {
      toast.error('Export failed. Please try again.')
    }
  }

  async function confirmVoid() {
    if (!voiding) return
    setBusy(true)
    try {
      await apiClient.delete(`/payments/${voiding.id}`)
      toast.success('Payment voided.')
      setVoiding(null)
      refetch()
    } catch {
      toast.error('Could not void the payment.')
    } finally {
      setBusy(false)
    }
  }

  const totalPages = list ? Math.max(1, Math.ceil(list.total / list.pageSize)) : 1
  const isEmpty = !loading && !error && !!list && list.total === 0 && !method && !type && !q
  const th = (key: SortKey, text: string, right = false) => (
    <th scope="col" className={right ? 'col-right' : undefined} aria-sort={sort === key ? (dir === 'asc' ? 'ascending' : 'descending') : 'none'}>
      <button className="btn btn-ghost btn-sm" onClick={() => toggleSort(key)} style={{ padding: 0 }}>
        {text}{sort === key ? (dir === 'asc' ? ' ↑' : ' ↓') : ''}
      </button>
    </th>
  )

  return (
    <AppShell title="Payments" subtitle={`${label} · received payments`}>

      <div className="page-header">
        <div>
          <div className="page-title">Payments</div>
          <div className="page-subtitle">All payment transactions · {label}</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn btn-ghost btn-sm" onClick={handleExport} disabled={loading || !list}>Export CSV</button>
          <PeriodPicker period={period} onChange={onPeriod} />
          {can('record:payment') && (
            <button className="btn btn-primary btn-sm" onClick={() => setRecordOpen(true)}>Record payment</button>
          )}
        </div>
      </div>

      {error && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>{error}</span>
          <button className="btn btn-ghost btn-sm" onClick={refetch}>Retry</button>
        </div>
      )}

      <div className="metrics-grid cols-3">
        <div className="metric-card">
          <div className="metric-label">Received this period</div>
          <div className="metric-value">{summary ? money(summary.total, 'PHP') : '…'}</div>
          <div className={`metric-change ${summary?.deltaPct == null ? 'flat' : summary.deltaPct >= 0 ? 'up' : 'down'}`}>
            {summary?.deltaPct == null ? '—' : `${summary.deltaPct >= 0 ? '↑' : '↓'} ${Math.abs(summary.deltaPct).toFixed(1)}% vs previous period`}
          </div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Awaiting payment</div>
          <div className="metric-value">{summary ? money(summary.awaitingPayment, 'PHP') : '…'}</div>
          <div className="metric-change flat"><Link to="/reports/ar-aging">View AR aging →</Link></div>
        </div>
        <div className="metric-card">
          <div className="metric-label">FX received (PHP equiv.)</div>
          <div className="metric-value">{summary ? money(summary.fxReceivedPhp, 'PHP') : '…'}</div>
          <div className="metric-change flat" style={{ color: 'var(--premium-fg)' }}>
            {summary && summary.byCurrency.length > 0 ? summary.byCurrency.map(c => c.currency).join(' + ') : 'No foreign payments'}
          </div>
        </div>
      </div>

      <div className="grid-2" style={{ marginBottom: 14 }}>
        <div className="card">
          <div className="card-header"><span className="card-title">Payment methods — {label}</span></div>
          {summary && summary.byMethod.length === 0 && <div style={{ color: 'var(--muted)', fontSize: 13 }}>No payments in this period</div>}
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8 }}>
            {summary?.byMethod.map(m => (
              <div key={m.method} className="payment-method-card" style={{ background: 'var(--info-bg)' }}>
                <div>
                  <div className="payment-method-name">{m.method}</div>
                  <div className="payment-method-amount">{money(m.amount, 'PHP')} · {m.sharePct.toFixed(0)}%</div>
                </div>
              </div>
            ))}
          </div>
        </div>

        <div className="card">
          <div className="card-header"><span className="card-title">FX payments summary</span></div>
          {summary && summary.byCurrency.length === 0 ? (
            <div style={{ color: 'var(--muted)', fontSize: 13 }}>No foreign-currency payments in this period</div>
          ) : (
            <table className="data-table">
              <thead><tr><th scope="col">Currency</th><th scope="col" className="col-right">Amount</th><th scope="col" className="col-right">PHP equiv.</th><th scope="col" className="col-right">Rate</th></tr></thead>
              <tbody>
                {summary?.byCurrency.map(c => (
                  <tr key={c.currency}>
                    <td>{c.currency}</td>
                    <td className="col-right">{money(c.foreignAmount, c.currency)}</td>
                    <td className="col-right">{money(c.phpAmount, 'PHP')}</td>
                    <td className="col-right">
                      {c.rate.toFixed(4)}
                      {c.rateDate && <span className="amount-secondary">as of {new Date(c.rateDate).toLocaleDateString()}</span>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </div>

      <div className="card">
        <div className="card-header" style={{ gap: 8, flexWrap: 'wrap' }}>
          <span className="card-title">Transaction history</span>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <input className="input" placeholder="Invoice no. or client" aria-label="Search payments" value={search} onChange={e => setSearch(e.target.value)} />
            <select className="input" aria-label="Filter by method" value={method} onChange={e => update({ method: e.target.value })}>
              <option value="">All methods</option>
              {METHOD_FILTERS.map(m => <option key={m} value={m}>{m}</option>)}
            </select>
            <select className="input" aria-label="Filter by type" value={type} onChange={e => update({ type: e.target.value })}>
              <option value="">Online &amp; offline</option>
              <option value="online">Online</option>
              <option value="offline">Offline</option>
            </select>
          </div>
        </div>

        {loading && (
          <div aria-busy="true" aria-label="Loading payments" style={{ display: 'grid', gap: 10, padding: '8px 0' }}>
            {[90, 70, 80, 60].map((w, i) => <div key={i} style={{ height: 14, width: `${w}%`, borderRadius: 4, background: '#e5e7eb' }} />)}
          </div>
        )}

        {isEmpty && (
          <div style={{ padding: '24px 0', textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
            No payments in this period
            {can('record:payment') && (
              <div style={{ marginTop: 10 }}>
                <button className="btn btn-primary btn-sm" onClick={() => setRecordOpen(true)}>Record payment</button>
              </div>
            )}
          </div>
        )}

        {!loading && list && !isEmpty && (
          <div className="table-scroll">
            <table className="data-table">
              <caption style={{ position: 'absolute', left: -9999 }}>Payments received in {label}</caption>
              <thead>
                <tr>
                  {th('paidAt', 'Date')}
                  {th('invoice', 'Invoice')}
                  {th('client', 'Client')}
                  <th scope="col">Method</th>
                  <th scope="col">Reference</th>
                  <th scope="col">Type</th>
                  {th('amount', 'Amount', true)}
                  <th scope="col">Recorded by</th>
                  {can('void:payment') && <th scope="col"><span style={{ position: 'absolute', left: -9999 }}>Actions</span></th>}
                </tr>
              </thead>
              <tbody>
                {list.items.length === 0 && <tr><td colSpan={9}>No payments match these filters.</td></tr>}
                {list.items.map(p => (
                  <tr key={p.id}>
                    <td>{new Date(p.paidAt).toLocaleDateString()}</td>
                    <td>{p.invoiceId && p.invoiceNumber ? <Link className="link" to={`/invoices/${p.invoiceId}`}>{p.invoiceNumber}</Link> : '—'}</td>
                    <td>{p.clientName || '—'}</td>
                    <td>{p.methodLabel}</td>
                    <td>{p.referenceNumber ?? '—'}</td>
                    <td>{p.paymentType === 'online' ? 'Online' : 'Offline'}</td>
                    <td className="col-right">
                      <span className="amount-primary">{money(p.amount, p.currency)}</span>
                      {p.currency !== 'PHP' && <span className="amount-secondary">≈ {money(p.phpAmount, 'PHP')} · {p.currency}</span>}
                    </td>
                    <td>{p.paymentType === 'online' ? 'Gateway' : (p.recordedByName ?? '—')}</td>
                    {can('void:payment') && (
                      <td><button className="btn btn-ghost btn-sm" aria-label={`Void payment ${p.referenceNumber ?? p.id}`} onClick={() => setVoiding(p)}>Void</button></td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        {list && !isEmpty && (
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: 12, fontSize: 12 }}>
            <span>{list.total} payment{list.total === 1 ? '' : 's'}</span>
            <span style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <button className="btn btn-ghost btn-sm" disabled={page <= 1} onClick={() => update({ page: String(page - 1) }, false)}>Previous</button>
              <span>Page {page} of {totalPages}</span>
              <button className="btn btn-ghost btn-sm" disabled={page >= totalPages} onClick={() => update({ page: String(page + 1) }, false)}>Next</button>
            </span>
          </div>
        )}
      </div>

      {recordOpen && <RecordPaymentModal onClose={() => setRecordOpen(false)} onRecorded={refetch} />}

      {voiding && (
        <div role="alertdialog" aria-modal="true" aria-label="Confirm void payment"
          style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.35)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 60 }}>
          <div className="card" style={{ maxWidth: 420 }}>
            <div className="card-title" style={{ marginBottom: 8 }}>Void this payment?</div>
            <p style={{ fontSize: 13, color: 'var(--muted)' }}>
              {money(voiding.amount, voiding.currency)} {voiding.invoiceNumber ? `on ${voiding.invoiceNumber}` : ''} will be reversed in the ledger and the
              invoice balance restored. This is recorded in the audit log.
            </p>
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', marginTop: 16 }}>
              <button className="btn btn-secondary btn-sm" onClick={() => setVoiding(null)} disabled={busy}>Cancel</button>
              <button className="btn btn-primary btn-sm" onClick={confirmVoid} disabled={busy}>{busy ? 'Voiding…' : 'Void payment'}</button>
            </div>
          </div>
        </div>
      )}

    </AppShell>
  )
}
