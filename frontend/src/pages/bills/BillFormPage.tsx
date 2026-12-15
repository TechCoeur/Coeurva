import { useEffect, useMemo, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'
import { money } from '../../utils/money'

interface Vendor { id: string; name: string; paymentTermsDays: number }
interface Account { id: string; accountCode: string; accountName: string; accountType: string; isActive: boolean }
interface Line { description: string; accountCode: string; amount: string }

const emptyLine = (): Line => ({ description: '', accountCode: '', amount: '' })
const today = () => new Date().toISOString().slice(0, 10)
const addDays = (iso: string, days: number) => { const d = new Date(`${iso}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + days); return d.toISOString().slice(0, 10) }

/** Create / edit a DRAFT bill. Approving it (Accountant or Owner) posts it to the ledger. */
export function BillFormPage() {
  const { id } = useParams()
  const nav = useNavigate()
  const toast = useToast()
  const [vendors, setVendors] = useState<Vendor[]>([])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [vendorId, setVendorId] = useState('')
  const [billNumber, setBillNumber] = useState('')
  const [billDate, setBillDate] = useState(today())
  const [dueDate, setDueDate] = useState(addDays(today(), 30))
  const [dueTouched, setDueTouched] = useState(false)
  const [currency, setCurrency] = useState('PHP')
  const [fxRate, setFxRate] = useState('')
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<Line[]>([emptyLine()])
  const [errors, setErrors] = useState<string[]>([])
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    apiClient.get<Vendor[]>('/api/vendors').then(r => setVendors(r.data)).catch(() => toast.error('Could not load vendors.'))
    apiClient.get<Account[]>('/chart-of-accounts').then(r => setAccounts(r.data.filter(a => a.isActive && ['expense', 'asset'].includes(a.accountType)))).catch(() => toast.error('Could not load accounts.'))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (!id) return
    apiClient.get(`/api/bills/${id}`).then(r => {
      const { bill, lines: ls, fxRate: fx, notes: n } = r.data
      setVendorId(bill.vendorId); setBillNumber(bill.billNumber); setBillDate(bill.billDate.slice(0, 10)); setDueDate(bill.dueDate.slice(0, 10)); setDueTouched(true)
      setCurrency(bill.currency); setFxRate(bill.currency === 'PHP' ? '' : String(fx)); setNotes(n ?? '')
      setLines(ls.map((l: { description: string; accountCode: string; amount: number }) => ({ description: l.description, accountCode: l.accountCode, amount: String(l.amount) })))
    }).catch(() => toast.error('Could not load the bill.'))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id])

  const total = useMemo(() => lines.reduce((s, l) => s + (Number(l.amount) || 0), 0), [lines])
  const setLine = (i: number, patch: Partial<Line>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...patch } : l)))

  function onVendor(v: string) {
    setVendorId(v)
    const terms = vendors.find(x => x.id === v)?.paymentTermsDays
    if (terms !== undefined && !dueTouched) setDueDate(addDays(billDate, terms))
  }

  function validate(): string[] {
    const e: string[] = []
    if (!vendorId) e.push('Choose a vendor.')
    if (!billNumber.trim()) e.push('Bill number is required.')
    if (dueDate < billDate) e.push('Due date cannot be before the bill date.')
    if (currency.length !== 3) e.push('Currency must be a 3-letter code.')
    if (currency !== 'PHP' && !(Number(fxRate) > 0)) e.push('Enter the exchange rate to PHP.')
    if (lines.some(l => !l.description.trim() || !l.accountCode || !(Number(l.amount) > 0))) e.push('Every line needs a description, an account and an amount above zero.')
    return e
  }

  async function save() {
    const e = validate()
    setErrors(e)
    if (e.length) return
    setSaving(true)
    const body = {
      vendorId, billNumber: billNumber.trim(), billDate, dueDate, currency: currency.toUpperCase(),
      fxRate: currency === 'PHP' ? 1 : Number(fxRate), notes: notes || null,
      lines: lines.map(l => ({ description: l.description.trim(), accountCode: l.accountCode, amount: Number(l.amount) })),
    }
    try {
      if (id) { await apiClient.put(`/api/bills/${id}`, body); toast.success('Bill saved.'); nav(`/bills/${id}`) }
      else { const r = await apiClient.post<{ id: string }>('/api/bills', body); toast.success('Draft bill saved.'); nav(`/bills/${r.data.id}`) }
    } catch (err) {
      const msg = (err as { response?: { data?: { error?: string } } }).response?.data?.error
      setErrors([msg ?? 'Could not save the bill. Please try again.'])
    } finally { setSaving(false) }
  }

  return (
    <AppShell title={id ? 'Edit bill' : 'New bill'} subtitle="Vendor bill">
      <div className="page-header"><div className="page-title">{id ? 'Edit draft bill' : 'New bill'}</div></div>
      <div className="card" style={{ display: 'grid', gap: 12 }}>
        {errors.length > 0 && <div className="alert alert-danger" role="alert">{errors.map(m => <div key={m}>{m}</div>)}</div>}
        <label>Vendor
          <select className="form-input" aria-label="Vendor" value={vendorId} onChange={e => onVendor(e.target.value)}>
            <option value="">Select a vendor…</option>
            {vendors.map(v => <option key={v.id} value={v.id}>{v.name}</option>)}
          </select>
        </label>
        <label>Bill number
          <input className="form-input" aria-label="Bill number" value={billNumber} onChange={e => setBillNumber(e.target.value)} />
        </label>
        <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap' }}>
          <label>Bill date<input className="form-input" type="date" aria-label="Bill date" value={billDate} onChange={e => setBillDate(e.target.value)} /></label>
          <label>Due date<input className="form-input" type="date" aria-label="Due date" value={dueDate} onChange={e => { setDueDate(e.target.value); setDueTouched(true) }} /></label>
          <label>Currency<input className="form-input" aria-label="Currency" maxLength={3} value={currency} onChange={e => setCurrency(e.target.value.toUpperCase())} /></label>
          {currency !== 'PHP' && <label>Rate to PHP<input className="form-input" aria-label="Exchange rate" inputMode="decimal" value={fxRate} onChange={e => setFxRate(e.target.value)} /></label>}
        </div>

        <div>
          <div style={{ fontWeight: 600, marginBottom: 6 }}>Line items</div>
          {lines.map((l, i) => (
            <div key={i} style={{ display: 'flex', gap: 8, marginBottom: 6, flexWrap: 'wrap' }}>
              <input className="form-input" style={{ flex: 2, minWidth: 160 }} aria-label={`Description ${i + 1}`} placeholder="Description" value={l.description} onChange={e => setLine(i, { description: e.target.value })} />
              <select className="form-input" style={{ flex: 2, minWidth: 160 }} aria-label={`Account ${i + 1}`} value={l.accountCode} onChange={e => setLine(i, { accountCode: e.target.value })}>
                <option value="">Account…</option>
                {accounts.map(a => <option key={a.id} value={a.accountCode}>{a.accountCode} · {a.accountName}</option>)}
              </select>
              <input className="form-input" style={{ flex: 1, minWidth: 100 }} aria-label={`Amount ${i + 1}`} inputMode="decimal" placeholder="0.00" value={l.amount} onChange={e => setLine(i, { amount: e.target.value })} />
              <button type="button" className="btn btn-ghost btn-sm" aria-label={`Remove line ${i + 1}`} disabled={lines.length === 1} onClick={() => setLines(ls => ls.filter((_, j) => j !== i))}>✕</button>
            </div>
          ))}
          <button type="button" className="btn btn-ghost btn-sm" onClick={() => setLines(ls => [...ls, emptyLine()])}>+ Add line</button>
          <div style={{ textAlign: 'right', fontWeight: 600 }} data-testid="bill-total">Total: {money(total, currency || 'PHP')}</div>
        </div>

        <label>Notes<textarea className="form-input" aria-label="Notes" rows={2} value={notes} onChange={e => setNotes(e.target.value)} /></label>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn btn-primary" disabled={saving} onClick={save}>{saving ? 'Saving…' : 'Save draft'}</button>
          <button className="btn btn-ghost" onClick={() => nav(-1)}>Cancel</button>
        </div>
      </div>
    </AppShell>
  )
}
