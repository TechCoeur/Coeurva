import { useCallback, useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'
import { usePermissions } from '../../hooks/usePermissions'
import { money } from '../../utils/money'
import { BillStatusBadge } from './billStatus'

interface Detail {
  bill: { id: string; vendorName: string; billNumber: string; billDate: string; dueDate: string; currency: string; totalAmount: number; amountPaid: number; outstanding: number; status: string; isOverdue: boolean }
  fxRate: number; notes: string | null; approvedAt: string | null; voidedAt: string | null; voidReason: string | null
  lines: { description: string; accountCode: string; amount: number }[]
  payments: { id: string; amount: number; paidAt: string; method: string; reference: string | null; isVoided: boolean }[]
}

const errorOf = (err: unknown, fallback: string) => (err as { response?: { data?: { error?: string } } }).response?.data?.error ?? fallback

export function BillDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const toast = useToast()
  const { can } = usePermissions()
  const [d, setD] = useState<Detail | null>(null)
  const [loadError, setLoadError] = useState(false)
  const [busy, setBusy] = useState(false)
  const [paying, setPaying] = useState(false)
  const [amount, setAmount] = useState('')
  const [paidAt, setPaidAt] = useState(new Date().toISOString().slice(0, 10))
  const [reference, setReference] = useState('')
  const [idemKey, setIdemKey] = useState('')
  const [payError, setPayError] = useState<string | null>(null)

  const load = useCallback(() => {
    setLoadError(false)
    apiClient.get<Detail>(`/api/bills/${id}`).then(r => setD(r.data)).catch(() => setLoadError(true))
  }, [id])
  useEffect(() => { load() }, [load])

  async function act(fn: () => Promise<unknown>, ok: string) {
    setBusy(true)
    try { await fn(); toast.success(ok); load() }
    catch (err) { toast.error(errorOf(err, 'Something went wrong. Please try again.')) }
    finally { setBusy(false) }
  }

  function openPay() {
    if (!d) return
    setAmount(String(d.bill.outstanding)); setReference(''); setPayError(null)
    setIdemKey(crypto.randomUUID()) // one key per dialog: a double-click or retry cannot record twice
    setPaying(true)
  }

  async function submitPay() {
    if (!d) return
    const n = Number(amount)
    if (!(n > 0)) return setPayError('Enter an amount above zero.')
    if (n > d.bill.outstanding) return setPayError('Payment exceeds the outstanding balance.')
    setBusy(true)
    try {
      await apiClient.post(`/api/bills/${id}/payments`, { amount: n, paidAt, method: 'bank_transfer', reference: reference || null }, { headers: { 'Idempotency-Key': idemKey } })
      toast.success('Payment recorded.'); setPaying(false); load()
    } catch (err) { setPayError(errorOf(err, 'Could not record the payment.')) }
    finally { setBusy(false) }
  }

  if (loadError) return <AppShell title="Bill" subtitle=""><div className="alert alert-danger" role="alert">Could not load this bill. <button className="btn btn-ghost btn-sm" onClick={load}>Retry</button></div></AppShell>
  if (!d) return <AppShell title="Bill" subtitle=""><div aria-busy="true">Loading…</div></AppShell>

  const { bill } = d
  const canPay = can('manage:bills') && (bill.status === 'open' || bill.status === 'partially_paid')

  return (
    <AppShell title={`Bill ${bill.billNumber}`} subtitle={bill.vendorName}>
      <div className="page-header">
        <div>
          <div className="page-title">Bill {bill.billNumber} <BillStatusBadge status={bill.status} overdue={bill.isOverdue} /></div>
          <div className="page-subtitle">{bill.vendorName} · due {bill.dueDate.slice(0, 10)}</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          {bill.status === 'draft' && can('create:bill') && <Link className="btn btn-ghost" to={`/bills/${bill.id}/edit`}>Edit</Link>}
          {bill.status === 'draft' && can('manage:bills') && <button className="btn btn-primary" disabled={busy} onClick={() => act(() => apiClient.post(`/api/bills/${id}/approve`), 'Bill approved and posted.')}>Approve</button>}
          {canPay && <button className="btn btn-primary" disabled={busy} onClick={openPay}>Record payment</button>}
          {bill.status !== 'void' && can('manage:bills') && (
            <button className="btn btn-ghost" disabled={busy} onClick={() => { if (window.confirm('Void this bill? Its ledger entry will be reversed.')) void act(() => apiClient.post(`/api/bills/${id}/void`, {}), 'Bill voided.') }}>Void</button>
          )}
        </div>
      </div>

      {bill.status === 'draft' && <div className="alert alert-info" style={{ marginBottom: 12 }}>This is a draft. It does not affect your books until an Accountant or Owner approves it.</div>}
      {bill.status === 'void' && <div className="alert alert-warning" style={{ marginBottom: 12 }}>Voided{d.voidReason ? `: ${d.voidReason}` : ''}. Its postings were reversed.</div>}

      <div className="card" style={{ marginBottom: 12 }}>
        <table className="data-table">
          <thead><tr><th>Description</th><th>Account</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
          <tbody>{d.lines.map((l, i) => <tr key={i}><td>{l.description}</td><td>{l.accountCode}</td><td style={{ textAlign: 'right' }}>{money(l.amount, bill.currency)}</td></tr>)}</tbody>
          <tfoot>
            <tr><td colSpan={2}>Total</td><td style={{ textAlign: 'right' }}>{money(bill.totalAmount, bill.currency)}</td></tr>
            <tr><td colSpan={2}>Paid</td><td style={{ textAlign: 'right' }}>{money(bill.amountPaid, bill.currency)}</td></tr>
            <tr><td colSpan={2}><strong>Outstanding</strong></td><td style={{ textAlign: 'right' }}><strong>{money(bill.outstanding, bill.currency)}</strong></td></tr>
          </tfoot>
        </table>
        {bill.currency !== 'PHP' && <div style={{ fontSize: 12, color: 'var(--muted)' }}>Booked at {d.fxRate} PHP per {bill.currency}.</div>}
      </div>

      <div className="card">
        <div className="card-title">Payments</div>
        {d.payments.length === 0 && <div style={{ color: 'var(--muted)', fontSize: 13 }}>No payments yet.</div>}
        {d.payments.map(p => (
          <div key={p.id} style={{ display: 'flex', gap: 12, alignItems: 'center', padding: '4px 0', textDecoration: p.isVoided ? 'line-through' : undefined }}>
            <span>{p.paidAt.slice(0, 10)}</span><span>{money(p.amount, bill.currency)}</span><span style={{ color: 'var(--muted)' }}>{p.reference}</span>
            {!p.isVoided && can('manage:bills') && bill.status !== 'void' && (
              <button className="btn btn-ghost btn-sm" disabled={busy} onClick={() => act(() => apiClient.post(`/api/bills/${id}/payments/${p.id}/void`), 'Payment voided.')}>Void payment</button>
            )}
            {p.isVoided && <span className="badge badge-muted">Voided</span>}
          </div>
        ))}
      </div>

      {paying && (
        <div role="dialog" aria-modal="true" aria-label="Record payment" className="card" style={{ position: 'fixed', inset: '20% auto auto 50%', transform: 'translateX(-50%)', zIndex: 50, width: 360, boxShadow: '0 8px 32px rgba(0,0,0,.2)' }}>
          <div className="card-title">Record payment</div>
          {payError && <div className="alert alert-danger" role="alert">{payError}</div>}
          <label>Amount<input className="form-input" aria-label="Payment amount" inputMode="decimal" value={amount} onChange={e => setAmount(e.target.value)} /></label>
          <label>Date<input className="form-input" type="date" aria-label="Payment date" value={paidAt} onChange={e => setPaidAt(e.target.value)} /></label>
          <label>Reference<input className="form-input" aria-label="Payment reference" value={reference} onChange={e => setReference(e.target.value)} /></label>
          <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
            <button className="btn btn-primary" disabled={busy} onClick={submitPay}>Pay</button>
            <button className="btn btn-ghost" onClick={() => setPaying(false)}>Cancel</button>
          </div>
        </div>
      )}
      <div style={{ marginTop: 12 }}><button className="btn btn-ghost btn-sm" onClick={() => nav('/bills')}>← Back to bills</button></div>
    </AppShell>
  )
}
